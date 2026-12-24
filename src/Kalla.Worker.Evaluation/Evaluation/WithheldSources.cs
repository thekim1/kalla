using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Jobs;

namespace Kalla.Worker.Evaluation;

/// <summary>A collection's closed sources whose content is out of the answers (<see cref="SourceApprovalTerms.WithheldAfter"/>), as the evaluation leaves it out.</summary>
internal static class WithheldSources
{
    private const string EndedSql = """
        SELECT "Id", "ApprovedUntil" FROM config."Sources" WHERE "CollectionId" = $1 AND "Closed" AND "ApprovedUntil" IS NOT NULL ORDER BY "Id"
        """;

    public static async Task<IReadOnlyList<Guid>> OfAsync(JobDatabase database, Guid collectionId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var withheld = new List<Guid>();
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(EndedSql, connection) { Parameters = { Db.P(collectionId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (SourceApprovalTerms.WithheldAfter(reader.GetFieldValue<DateTimeOffset>(1)) <= now)
            {
                withheld.Add(reader.GetGuid(0));
            }
        }

        return withheld;
    }
}
