using System.Diagnostics;
using System.Text;
using Npgsql;
using Testcontainers.PostgreSql;
using Kalla.Infrastructure.Persistence;

namespace Kalla.TestKit;

/// <summary>
/// ragdb as production builds it: the real <c>deploy/postgres/init.sql</c> run by the bootstrap superuser with the role
/// passwords as secret files, then the migrations and <c>app-roles.sql</c> applied as the DDL role (data-model §1, §10).
/// A test project makes it an xUnit fixture with <c>sealed class RagDatabaseFixture : RagDatabase, IAsyncLifetime;</c>
/// (TestKit does not reference xUnit). A fixture that keeps templates hands out databases of their own on its container
/// (<see cref="RagDatabase(RagDatabase)"/>), so a test that needs a database to itself starts no container.
/// </summary>
public class RagDatabase : IAsyncDisposable
{
    public const string Migrator = "kalla_migrator";
    public const string Api = "kalla_api";
    public const string Admin = "kalla_admin";
    public const string Worker = "kalla_worker";

    private const string Password = "role-test-password";
    private const string Ragdb = "ragdb";
    private const string InitTemplate = "kalla_template_init";
    private const string MigratedTemplate = "kalla_template_migrated";
    private static readonly string[] SecretFiles = ["migrator", "api", "admin", "worker"];
    private static readonly string?[] Roles = [null, Migrator, Api, Admin, Worker];
    private readonly PostgreSqlContainer _postgres;
    private readonly bool _templates;
    private readonly bool _sharedByManyClasses;

    /// <summary>The database whose container this one shares, or null when it owns its container (and is ragdb).</summary>
    private readonly RagDatabase? _container;

    private readonly string _name = Ragdb;

    public RagDatabase()
        : this(templates: false)
    {
    }

    /// <summary>
    /// With <paramref name="templates"/>, ragdb is also copied as init.sql leaves it and after the migrations: the templates
    /// of the databases on this container (<see cref="RagDatabase(RagDatabase)"/>).
    /// </summary>
    protected RagDatabase(bool templates)
        : this(templates, sharedByManyClasses: false)
    {
    }

    /// <summary>
    /// With <paramref name="sharedByManyClasses"/> as well, the container is the one of many test classes that run in parallel,
    /// each with a database of its own (<see cref="RagDatabase(RagDatabase)"/>). The roles' connection limits and the server's
    /// <c>max_connections</c> count every database of the container, so they are lifted here: <see cref="SharedMaxConnections"/>
    /// and no role limit. A test of the limits keeps a container of its own (#1559). Without the limits, a connection a test
    /// host leaks no longer fails at the role's limit on this container: the limits themselves are tested on containers of
    /// their own (Kalla.IntegrationTests).
    /// </summary>
    protected RagDatabase(bool templates, bool sharedByManyClasses)
    {
        if (sharedByManyClasses && !templates)
        {
            throw new ArgumentException("A container shared by many classes hands out databases from its templates.", nameof(sharedByManyClasses));
        }

        var builder = TestPostgres.Builder();
        if (sharedByManyClasses)
        {
            builder = builder.WithCommand("-c", $"max_connections={SharedMaxConnections}");
        }

        foreach (var name in SecretFiles)
        {
            builder = builder.WithResourceMapping(Encoding.UTF8.GetBytes(Password + "\n"), $"/run/postgres-secrets/{name}_password");
        }

        _postgres = builder.Build();
        _templates = templates;
        _sharedByManyClasses = sharedByManyClasses;
    }

    /// <summary>The server's <c>max_connections</c> on a container shared by many classes (production: 100).</summary>
    public const int SharedMaxConnections = 500;

    /// <summary>
    /// A database of its own on <paramref name="container"/>'s container, which keeps templates: <see cref="InitializeAsync"/>
    /// copies the migrated ragdb, <see cref="StartWithoutMigrationsAsync"/> ragdb as init.sql left it, each with ragdb's
    /// database privileges and role settings; <see cref="DisposeAsync"/> drops it. The roles, their connection limits and the
    /// server settings are the container's: a test that changes those keeps a container of its own.
    /// </summary>
    public RagDatabase(RagDatabase container)
    {
        ArgumentNullException.ThrowIfNull(container);
        if (container._container is not null || !container._templates)
        {
            throw new ArgumentException("The database keeps no templates.", nameof(container));
        }

        _postgres = container._postgres;
        _container = container;
        _name = "ragdb_" + Guid.NewGuid().ToString("N");
    }

    public static string RolesSqlPath => TestPostgres.RepositoryFile(Path.Combine("deploy", "postgres", "app-roles.sql"));

    public async ValueTask InitializeAsync()
    {
        if (_container is not null)
        {
            await CreateFromAsync(MigratedTemplate);
            return;
        }

        await WithContainerLogAsync(async () =>
        {
            await StartWithoutMigrationsAsync();
            // Unpooled when ragdb is copied next: a template database has no connections.
            await using (var db = TestPostgres.Context(Connection(Migrator, pooling: !_templates)))
            {
                await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, CancellationToken.None);
            }

            if (_templates)
            {
                await ExecuteAsync(Connection(null, pooling: false), $"CREATE DATABASE {MigratedTemplate} TEMPLATE {Ragdb}");
            }
        });
    }

    /// <summary>Starts the container and runs init.sql, as before the first migration service run.</summary>
    public async Task StartWithoutMigrationsAsync()
    {
        if (_container is not null)
        {
            await CreateFromAsync(InitTemplate);
            return;
        }

        await _postgres.StartAsync();
        await WaitUntilReachableAsync();
        var initSql = await File.ReadAllTextAsync(TestPostgres.RepositoryFile(Path.Combine("deploy", "postgres", "init.sql")));
        var result = await _postgres.ExecScriptAsync("\\set ON_ERROR_STOP on\n" + initSql);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"init.sql failed ({result.ExitCode}): {result.Stderr}");
        }

        if (_sharedByManyClasses)
        {
            foreach (var role in Roles.OfType<string>())
            {
                await ExecuteAsync(Connection(null, pooling: false), $"ALTER ROLE {role} CONNECTION LIMIT -1");
            }
        }

        if (_templates)
        {
            await ExecuteAsync(Connection(null, pooling: false), $"CREATE DATABASE {InitTemplate} TEMPLATE {Ragdb}");
        }
    }

    /// <summary>Runs app-roles.sql again as the migration service does.</summary>
    public async Task ApplyRolesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = TestPostgres.Context(Connection(Migrator));
        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is null)
        {
            await _postgres.DisposeAsync();
        }
        else
        {
            // FORCE ends the connections the test's pools still hold, which count against the roles' connection limits.
            await ExecuteAsync(_container.Connection(null, pooling: false), $"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)");
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>How long a test connection's connect may take (Npgsql's <c>Timeout</c>, default 15).</summary>
    public const int ConnectTimeoutSeconds = 60;

    /// <summary>A connection string to the database as <paramref name="role"/>, or as the bootstrap superuser when null.</summary>
    public string Connection(string? role, bool pooling = true)
    {
        // A connect may wait a minute, not Npgsql's 15 s: a container that has just started beside other test processes'
        // containers can take longer to accept one (#1456), and one fixture's failed connect fails every test that shares it.
        var builder = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
        {
            Database = _name, Pooling = pooling, Timeout = ConnectTimeoutSeconds,
        };
        if (role is not null)
        {
            builder.Username = role;
            builder.Password = Password;
        }

        return builder.ConnectionString;
    }

    /// <summary>
    /// Creates this database from <paramref name="template"/> with ragdb's database privileges and role settings, which a copy
    /// does not take. ragdb's idle pooled connections are closed first: the roles' connection limits count every database.
    /// </summary>
    private async Task CreateFromAsync(string template)
    {
        var container = _container!;
        foreach (var role in Roles)
        {
            await using var idle = new NpgsqlConnection(container.Connection(role));
            NpgsqlConnection.ClearPool(idle);
        }

        var superuser = container.Connection(null, pooling: false);
        await ExecuteAsync(superuser, $"CREATE DATABASE \"{_name}\" TEMPLATE {template} OWNER {Migrator}");
        await ExecuteAsync(superuser, $$"""
            DO $$
            DECLARE
                ragdb_oid oid := (SELECT oid FROM pg_database WHERE datname = '{{Ragdb}}');
                r record;
            BEGIN
                EXECUTE format('REVOKE ALL ON DATABASE %I FROM PUBLIC', '{{_name}}');
                FOR r IN SELECT a.privilege_type, g.rolname
                         FROM pg_database d CROSS JOIN LATERAL aclexplode(d.datacl) a JOIN pg_roles g ON g.oid = a.grantee
                         WHERE d.oid = ragdb_oid AND a.grantee <> d.datdba
                LOOP
                    EXECUTE format('GRANT %s ON DATABASE %I TO %I', r.privilege_type, '{{_name}}', r.rolname);
                END LOOP;
                FOR r IN SELECT g.rolname, split_part(c, '=', 1) AS setting, substr(c, strpos(c, '=') + 1) AS value
                         FROM pg_db_role_setting s LEFT JOIN pg_roles g ON g.oid = s.setrole CROSS JOIN LATERAL unnest(s.setconfig) c
                         WHERE s.setdatabase = ragdb_oid
                LOOP
                    EXECUTE CASE WHEN r.rolname IS NULL
                        THEN format('ALTER DATABASE %I SET %s = %L', '{{_name}}', r.setting, r.value)
                        ELSE format('ALTER ROLE %I IN DATABASE %I SET %s = %L', r.rolname, '{{_name}}', r.setting, r.value)
                    END;
                END LOOP;
            END $$
            """);
    }

    /// <summary>
    /// How long a failed connect to a started container is tried again. The last attempt may run one connect timeout past it,
    /// so a start that never connects fails after at most about twice <see cref="ConnectTimeoutSeconds"/>.
    /// </summary>
    private static readonly TimeSpan ReachableWithin = TimeSpan.FromSeconds(ConnectTimeoutSeconds);

    /// <summary>
    /// Returns once the server accepts a connection from this process through the container's mapped port. Testcontainers'
    /// readiness check runs <c>pg_isready</c> inside the container, so it doesn't prove that the port is reachable from the
    /// host, and a refused connect fails at once instead of waiting for the connect timeout (#1524, #1559). It connects to
    /// the <c>postgres</c> database, which exists before init.sql creates ragdb, and waits only on a connect that didn't
    /// reach the server or a server still starting (57P03); any other answer from the server is an error at once. Each
    /// attempt keeps the full connect timeout: a refused connect returns at once anyway, and under load a connect that
    /// reaches the server can take longer than 15 s (#1456).
    /// </summary>
    private async Task WaitUntilReachableAsync()
    {
        var waited = Stopwatch.StartNew(); // monotonic: the wall clock can step (#1552)
        var connection = new NpgsqlConnectionStringBuilder(Connection(null, pooling: false)) { Database = "postgres" }.ConnectionString;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var probe = new NpgsqlConnection(connection);
                await probe.OpenAsync();
                return;
            }
            catch (NpgsqlException e) when (e is not PostgresException { SqlState: not PostgresErrorCodes.CannotConnectNow } && waited.Elapsed < ReachableWithin)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(250 * attempt, 2000)));
            }
        }
    }

    /// <summary>
    /// Runs the container's start, init.sql and the migrations; when they fail, the error carries the container's log, so a
    /// failure under load names its cause (the server stopped, restarted or never listened) without a second run.
    /// </summary>
    private async Task WithContainerLogAsync(Func<Task> start)
    {
        try
        {
            await start();
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            string log;
            try
            {
                var (stdout, stderr) = await _postgres.GetLogsAsync(timestampsEnabled: true);
                // Each line starts with Docker's timestamp: sorted, stdout (initdb) and stderr (the server's log) interleave.
                log = string.Join('\n', (stdout + "\n" + stderr).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Order(StringComparer.Ordinal).TakeLast(40));
            }
            catch (Exception logError) when (logError is not OutOfMemoryException)
            {
                log = $"(the container's log could not be read: {logError.GetType().Name}: {logError.Message})";
            }

            throw new InvalidOperationException($"The test database failed to start, run init.sql or migrate ({e.GetType().Name}: {e.Message}). The container's log:\n{log}", e);
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
