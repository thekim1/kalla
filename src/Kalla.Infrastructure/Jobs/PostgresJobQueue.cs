using System.Data.Common;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;

namespace Kalla.Infrastructure.Jobs;

/// <summary>
/// <see cref="IJobQueue"/> over <c>content."Jobs"</c> (data-model §4.1–§4.3): dedup by the partial unique index on
/// <c>DedupKey</c>, one job per dequeue statement under <c>FOR UPDATE SKIP LOCKED</c>, leases and back-off on the
/// database clock. Statements hold a pooled connection only while they run; nothing sets session state. Every change
/// that queues a job (enqueue, a transient failure, a release) notifies <c>rag_jobs</c> at its commit.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "The IJobQueue implementation; the name is fixed by the design (data-model §4).")]
public sealed class PostgresJobQueue(JobDatabase database, JobWakeUps wakeUps) : IJobQueue
{
    private const string EnqueueSql = """
        INSERT INTO content."Jobs" ("Id", "Class", "Priority", "DepartmentId", "TeamId", "Classification", "DedupKey", "Payload",
                                    "AvailableAt", "MaxAttempts", "RunId")
        SELECT x.id, x.class, x.priority, x.department, x.team, x.classification, x.dedup, x.payload::jsonb,
               now() + x.delay, x.max_attempts, x.run
        FROM unnest($1::uuid[], $2::varchar[], $3::smallint[], $4::uuid[], $5::uuid[], $6::varchar[], $7::varchar[], $8::text[],
                    $9::interval[], $10::smallint[], $11::uuid[])
             AS x(id, class, priority, department, team, classification, dedup, payload, delay, max_attempts, run)
        ON CONFLICT ("DedupKey") WHERE "State" IN ('queued','running') DO NOTHING
        RETURNING "Id", "Class"
        """;

    // One pass over the class's queued jobs: the ready ones per department, and how long until the next one that is
    // not ready yet, on the database clock. A department with only later jobs has a null priority.
    private const string ReadyDepartmentsSql = """
        SELECT "DepartmentId",
               max("Priority") FILTER (WHERE "AvailableAt" <= now()),
               min("AvailableAt") FILTER (WHERE "AvailableAt" <= now()),
               min("AvailableAt") FILTER (WHERE "AvailableAt" > now()) - now()
        FROM content."Jobs"
        WHERE "State" = 'queued' AND "Class" = $1
        GROUP BY "DepartmentId"
        """;

    // data-model §4.2 (the raised LeaseNumber is the execution's fence, engine design §7.5), apart from the explicit column list and the platform bucket: the jobs without a department (the handbook's,
    // admin design §19.1) are leased by their own statement, so both use IX_Jobs_Ready.
    private const string DequeueSql = """
        WITH next AS (
            SELECT "Id" FROM content."Jobs"
            WHERE "State" = 'queued' AND "Class" = $1 AND "DepartmentId" = $2 AND "AvailableAt" <= now()
            ORDER BY "Priority" DESC, "AvailableAt"
            LIMIT 1
            FOR UPDATE SKIP LOCKED
        )
        UPDATE content."Jobs" j
        SET "State" = 'running', "LeaseOwner" = $3, "LeaseUntil" = now() + $4::interval, "Attempts" = j."Attempts" + 1,
            "LeaseNumber" = j."LeaseNumber" + 1
        FROM next WHERE j."Id" = next."Id"
        RETURNING j."Id", j."Class", j."Priority", j."DepartmentId", j."TeamId", j."Classification", j."DedupKey", j."Payload"::text,
                  j."Attempts", j."MaxAttempts", j."Reclaims", j."RunId", j."LastError", j."EnqueuedAt", j."LeaseUntil", j."LeaseNumber"
        """;

    private const string DequeuePlatformSql = """
        WITH next AS (
            SELECT "Id" FROM content."Jobs"
            WHERE "State" = 'queued' AND "Class" = $1 AND "DepartmentId" IS NULL AND $2::uuid IS NULL AND "AvailableAt" <= now()
            ORDER BY "Priority" DESC, "AvailableAt"
            LIMIT 1
            FOR UPDATE SKIP LOCKED
        )
        UPDATE content."Jobs" j
        SET "State" = 'running', "LeaseOwner" = $3, "LeaseUntil" = now() + $4::interval, "Attempts" = j."Attempts" + 1,
            "LeaseNumber" = j."LeaseNumber" + 1
        FROM next WHERE j."Id" = next."Id"
        RETURNING j."Id", j."Class", j."Priority", j."DepartmentId", j."TeamId", j."Classification", j."DedupKey", j."Payload"::text,
                  j."Attempts", j."MaxAttempts", j."Reclaims", j."RunId", j."LastError", j."EnqueuedAt", j."LeaseUntil", j."LeaseNumber"
        """;

    // Every statement about a leased job matches its owner and its lease number (engine design §7.5, §9.4): an execution
    // whose number is no longer the job's has lost its lease, even on the instance that holds the newer one.
    private const string HeartbeatSql = """
        UPDATE content."Jobs" j SET "LeaseUntil" = now() + l.lease
        FROM unnest($2::uuid[], $3::integer[], $4::interval[]) AS l(id, number, lease)
        WHERE j."Id" = l.id AND j."LeaseNumber" = l.number AND j."LeaseOwner" = $1 AND j."State" = 'running'
        RETURNING j."Id", j."LeaseNumber"
        """;

    private const string CompleteSql = """
        UPDATE content."Jobs" SET "State" = 'succeeded', "CompletedAt" = now(), "Result" = $4::jsonb
        WHERE "Id" = $1 AND "State" = 'running' AND "LeaseOwner" = $2 AND "LeaseNumber" = $3
        """;

    // Back-off: least(10 s · 2^Attempts, 1 h) ± 20 % (data-model §4.2); Attempts already counts the failed run.
    private const string FailSql = """
        UPDATE content."Jobs" SET
            "State" = CASE WHEN $5 THEN 'failed' WHEN "Attempts" >= "MaxAttempts" THEN 'dead' ELSE 'queued' END,
            "CompletedAt" = CASE WHEN $5 OR "Attempts" >= "MaxAttempts" THEN now() END,
            "AvailableAt" = CASE WHEN $5 OR "Attempts" >= "MaxAttempts" THEN "AvailableAt"
                                 ELSE now() + coalesce($6::interval,
                                     least(interval '10 seconds' * power(2, least("Attempts", 20)), interval '1 hour') * (0.8 + 0.4 * random()))
                            END,
            "LeaseOwner" = CASE WHEN $5 OR "Attempts" >= "MaxAttempts" THEN "LeaseOwner" END,
            "LeaseUntil" = CASE WHEN $5 OR "Attempts" >= "MaxAttempts" THEN "LeaseUntil" END,
            "LastError" = $4
        WHERE "Id" = $1 AND "State" = 'running' AND "LeaseOwner" = $2 AND "LeaseNumber" = $3
        RETURNING "State", "Class"
        """;

    private const string ReleaseSql = """
        UPDATE content."Jobs" SET
            "State" = 'queued', "Attempts" = greatest("Attempts" - 1, 0), "AvailableAt" = now() + $5::interval,
            "LeaseOwner" = NULL, "LeaseUntil" = NULL, "LastError" = $4
        WHERE "Id" = $1 AND "State" = 'running' AND "LeaseOwner" = $2 AND "LeaseNumber" = $3
        RETURNING "State", "Class"
        """;

    private const string CancelRunSql = """
        UPDATE content."Jobs" SET "State" = 'cancelled', "CompletedAt" = now(), "LastError" = $2
        WHERE "RunId" = $1 AND "State" IN ('queued','running') AND "Id" IS DISTINCT FROM $3
        """;

    public async Task<IReadOnlySet<Guid>> EnqueueAsync(IReadOnlyList<JobRequest> jobs, DbTransaction? transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        if (jobs.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var inserted = new HashSet<Guid>();
        var classes = new HashSet<string>(StringComparer.Ordinal);
        if (transaction is not null)
        {
            var callerTransaction = AsNpgsql(transaction);
            await InsertAndNotifyAsync(callerTransaction.Connection!, callerTransaction, jobs, inserted, classes, cancellationToken);
        }
        else
        {
            await using var connection = await database.OpenAsync(cancellationToken);
            await using var ownTransaction = await connection.BeginTransactionAsync(cancellationToken);
            await InsertAndNotifyAsync(connection, ownTransaction, jobs, inserted, classes, cancellationToken);
            await ownTransaction.CommitAsync(cancellationToken);
        }

        // A caller's transaction may still roll back: a wake-up then finds nothing, which costs one probe.
        foreach (var jobClass in classes)
        {
            wakeUps.Signal(jobClass);
        }

        return inserted;
    }

    public async Task<ReadyDepartments> ReadyDepartmentsAsync(string jobClass, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(ReadyDepartmentsSql, connection) { Parameters = { JobDatabase.Parameter(jobClass) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var departments = new List<ReadyDepartment>();
        TimeSpan? nextReadyIn = null;
        while (await reader.ReadAsync(cancellationToken))
        {
            if (!reader.IsDBNull(1))
            {
                departments.Add(new ReadyDepartment(reader.IsDBNull(0) ? null : reader.GetGuid(0), reader.GetInt16(1), reader.GetFieldValue<DateTimeOffset>(2)));
            }

            if (!reader.IsDBNull(3) && reader.GetFieldValue<TimeSpan>(3) is var readyIn && (nextReadyIn is null || readyIn < nextReadyIn))
            {
                nextReadyIn = readyIn;
            }
        }

        return new ReadyDepartments(departments, nextReadyIn);
    }

    public async Task<LeasedJob?> DequeueAsync(DequeueRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(request.DepartmentId is null ? DequeuePlatformSql : DequeueSql, connection)
        {
            Parameters =
            {
                JobDatabase.Parameter(request.Class),
                JobDatabase.Parameter(request.DepartmentId),
                JobDatabase.Parameter(request.Owner),
                JobDatabase.Parameter(request.Lease),
            },
        };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new LeasedJob(
            Id: reader.GetGuid(0),
            Class: reader.GetString(1),
            Priority: reader.GetInt16(2),
            DepartmentId: reader.IsDBNull(3) ? null : reader.GetGuid(3),
            TeamId: reader.IsDBNull(4) ? null : reader.GetGuid(4),
            Classification: reader.GetString(5),
            DedupKey: reader.IsDBNull(6) ? null : reader.GetString(6),
            Payload: reader.GetString(7),
            Attempts: reader.GetInt16(8),
            MaxAttempts: reader.GetInt16(9),
            Reclaims: reader.GetInt16(10),
            RunId: reader.IsDBNull(11) ? null : reader.GetGuid(11),
            LastError: reader.IsDBNull(12) ? null : reader.GetString(12),
            EnqueuedAt: reader.GetFieldValue<DateTimeOffset>(13),
            LeaseUntil: reader.GetFieldValue<DateTimeOffset>(14),
            LeaseOwner: request.Owner,
            LeaseNumber: reader.GetInt32(15));
    }

    public async Task<IReadOnlySet<JobLeaseId>> HeartbeatAsync(Guid owner, IReadOnlyList<JobLease> running, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(running);
        var held = new HashSet<JobLeaseId>();
        if (running.Count == 0)
        {
            return held;
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(HeartbeatSql, connection)
        {
            Parameters =
            {
                JobDatabase.Parameter(owner),
                JobDatabase.Parameter(running.Select(r => r.JobId).ToArray()),
                JobDatabase.Parameter(running.Select(r => r.LeaseNumber).ToArray()),
                JobDatabase.Parameter(running.Select(r => r.Lease).ToArray()),
            },
        };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            held.Add(new JobLeaseId(reader.GetGuid(0), reader.GetInt32(1)));
        }

        return held;
    }

    public async Task<bool> CompleteAsync(LeasedJob job, string? resultJson, DbTransaction? transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (transaction is not null)
        {
            var callerTransaction = AsNpgsql(transaction);
            return await ExecuteAsync(callerTransaction.Connection!, callerTransaction, CompleteSql, cancellationToken, [.. Lease(job), JobDatabase.Parameter(resultJson)]) == 1;
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        return await ExecuteAsync(connection, null, CompleteSql, cancellationToken, [.. Lease(job), JobDatabase.Parameter(resultJson)]) == 1;
    }

    public async Task<string?> FailAsync(LeasedJob job, string error, bool fatal, TimeSpan? retryAfter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var row = await FailOrReleaseAsync(FailSql, cancellationToken,
            [.. Lease(job), JobDatabase.Parameter(Truncate(error)), JobDatabase.Parameter(fatal), JobDatabase.Parameter(retryAfter)]);
        return row?.State;
    }

    public async Task<bool> ReleaseAsync(LeasedJob job, string reason, TimeSpan delay, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        return await FailOrReleaseAsync(ReleaseSql, cancellationToken, [.. Lease(job), JobDatabase.Parameter(Truncate(reason)), JobDatabase.Parameter(delay)]) is not null;
    }

    public async Task<int> CancelRunAsync(Guid runId, string reason, Guid? exceptJobId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        return await ExecuteAsync(connection, null, CancelRunSql, cancellationToken,
            JobDatabase.Parameter(runId), JobDatabase.Parameter(Truncate(reason)), JobDatabase.Parameter(exceptJobId));
    }

    private static async Task InsertAndNotifyAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, IReadOnlyList<JobRequest> jobs,
        HashSet<Guid> inserted, HashSet<string> classes, CancellationToken cancellationToken)
    {
        await using (var insert = new NpgsqlCommand(EnqueueSql, connection, transaction)
        {
            Parameters =
            {
                JobDatabase.Parameter(jobs.Select(j => j.Id).ToArray()),
                JobDatabase.Parameter(jobs.Select(j => j.Class).ToArray()),
                JobDatabase.Parameter(jobs.Select(j => j.Priority).ToArray()),
                JobDatabase.Parameter(jobs.Select(j => j.DepartmentId).ToArray()),
                JobDatabase.Parameter(jobs.Select(j => j.TeamId).ToArray()),
                JobDatabase.Parameter(jobs.Select(j => j.Classification).ToArray()),
                JobDatabase.Parameter(jobs.Select(j => j.DedupKey).ToArray()),
                JobDatabase.Parameter(jobs.Select(j => j.Payload).ToArray()),
                JobDatabase.Parameter(jobs.Select(j => j.Delay).ToArray()),
                JobDatabase.Parameter(jobs.Select(j => j.MaxAttempts ?? JobClassPolicy.For(j.Class).MaxAttempts).ToArray()),
                JobDatabase.Parameter(jobs.Select(j => j.RunId).ToArray()),
            },
        })
        {
            await using var reader = await insert.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                inserted.Add(reader.GetGuid(0));
                classes.Add(reader.GetString(1));
            }
        }

        await JobDatabase.NotifyAsync(connection, transaction, classes, cancellationToken);
    }

    /// <summary>
    /// Runs a <see cref="FailSql"/> or <see cref="ReleaseSql"/> update; a job back in the queue wakes its class here and,
    /// at the commit, in every worker: the idle lanes may sleep past its new <c>AvailableAt</c> otherwise. Null when the
    /// lease was lost.
    /// </summary>
    private async Task<(string State, string Class)?> FailOrReleaseAsync(string sql, CancellationToken cancellationToken, params NpgsqlParameter[] parameters)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        (string State, string Class)? row = null;
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            command.Parameters.AddRange(parameters);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                row = (reader.GetString(0), reader.GetString(1));
            }
        }

        var requeued = row is { State: JobStates.Queued } ? row.Value.Class : null;
        if (requeued is not null)
        {
            await JobDatabase.NotifyAsync(connection, transaction, [requeued], cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        if (requeued is not null)
        {
            wakeUps.Signal(requeued);
        }

        return row;
    }

    private static async Task<int> ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql,
        CancellationToken cancellationToken, params NpgsqlParameter[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddRange(parameters);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>The parameters <c>$1</c> to <c>$3</c> of a statement about a leased job: its id, owner and lease number.</summary>
    private static NpgsqlParameter[] Lease(LeasedJob job) =>
        [JobDatabase.Parameter(job.Id), JobDatabase.Parameter(job.LeaseOwner), JobDatabase.Parameter(job.LeaseNumber)];

    private static NpgsqlTransaction AsNpgsql(DbTransaction transaction) =>
        transaction as NpgsqlTransaction ?? throw new ArgumentException("The job queue joins Npgsql transactions only.", nameof(transaction));

    /// <summary><c>LastError</c> is <c>varchar(500)</c>.</summary>
    private static string Truncate(string value) => value.Length <= 500 ? value : value[..500];
}
