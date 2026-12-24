using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Jobs;

namespace Kalla.Worker.Evaluation;

/// <summary>A collection's closed sources whose content is out of the answers (<see cref="SourceApprovalTerms.WithheldFrom"/>), as the evaluation leaves it out.</summary>
internal static class WithheldSources
{
    private const string ClosedSql = """
        SELECT "Id", "ClosedAt", "ApprovedUntil", "WithheldAt" FROM config."Sources" WHERE "CollectionId" = $1 AND "Closed" ORDER BY "Id"
        """;

    public static async Task<IReadOnlyList<Guid>> OfAsync(JobDatabase database, Guid collectionId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var withheld = new List<Guid>();
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(ClosedSql, connection) { Parameters = { Db.P(collectionId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (SourceApprovalTerms.WithheldFrom(Db.Nullable<DateTimeOffset>(reader, 1), Db.Nullable<DateTimeOffset>(reader, 2), Db.Nullable<DateTimeOffset>(reader, 3)) <= now)
            {
                withheld.Add(reader.GetGuid(0));
            }
        }

        return withheld;
    }
}
