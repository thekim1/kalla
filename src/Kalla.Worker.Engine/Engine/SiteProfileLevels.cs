using Npgsql;
using Kalla.Infrastructure.Jobs;
using Kalla.Worker.Connectors.Urls;

namespace Kalla.Worker.Engine;

/// <summary>
/// The site profiles of a source's hosts when the source gets another level (engine design §15). A profile belongs to a level and a host
/// and decides, besides how a page is read, which address it is known by, so without it the source's pages would be new ones and the
/// old ones removed. The first sync at the new level therefore takes a copy of the version applied at the level it leaves, for each
/// host that has none applied at the new one. The profile it is copied from stays: other sources of its level use it, and it holds
/// selectors, not content.
/// </summary>
internal static class SiteProfileLevels
{
    // The hosts of the source's claims at other levels: before the first sync at the new level they are all there are.
    private const string HostsSql = """
        SELECT DISTINCT c."Classification", f."Host" FROM content."CrawlClaims" c
          JOIN content."CrawlFrontier" f ON f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash"
         WHERE c."SourceId" = $1 AND c."Classification" IN ('public', 'internal', 'sensitive') AND c."Classification" <> $2
        """;

    private const string FromSql = """
        SELECT p."PresetId", v."Profile"::text, v."Origin", v."CreatedBy" FROM content."SiteProfiles" p
          JOIN content."SiteProfileVersions" v ON v."Id" = p."AppliedVersionId"
         WHERE p."Classification" = $1 AND p."Host" = $2
        """;

    // A row without an applied version only holds a learning off; one with a version is the level's own and stays.
    private const string ProfileSql = """
        INSERT INTO content."SiteProfiles" AS p ("Id", "Classification", "Host", "PresetId", "AppliedVersionId", "UpdatedAt") VALUES ($1, $2, $3, $4, $5, $6)
        ON CONFLICT ("Classification", "Host") DO UPDATE SET "PresetId" = EXCLUDED."PresetId", "AppliedVersionId" = EXCLUDED."AppliedVersionId", "UpdatedAt" = EXCLUDED."UpdatedAt"
         WHERE p."AppliedVersionId" IS NULL
        RETURNING "Id"
        """;

    private const string VersionSql = """
        INSERT INTO content."SiteProfileVersions" ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt", "AppliedAt", "AppliedBy")
        SELECT $1, $2, coalesce(max("Number"), 0) + 1, $3::jsonb, $4, 'applied', $5, $6, $6, 'system:worker' FROM content."SiteProfileVersions" WHERE "SiteProfileId" = $2
        """;

    /// <summary>Copies what is missing at <paramref name="level"/>; returns how many hosts got a profile.</summary>
    public static async Task<int> CarryAsync(JobDatabase database, Guid sourceId, string level, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        await using var connection = await database.OpenAsync(cancellationToken);
        var hosts = new HashSet<(string Level, string Host)>();
        await using (var command = new NpgsqlCommand(HostsSql, connection) { Parameters = { Db.P(sourceId), Db.P(level) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                hosts.Add((reader.GetString(0), SiteProfileHost.OfAuthority(reader.GetString(1))));
            }
        }

        var carried = 0;
        foreach (var (from, host) in hosts.OrderBy(h => h.Host, StringComparer.Ordinal))
        {
            (string? Preset, string Profile, string Origin, string CreatedBy)? applied = null;
            await using (var command = new NpgsqlCommand(FromSql, connection) { Parameters = { Db.P(from), Db.P(host) } })
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                if (await reader.ReadAsync(cancellationToken))
                {
                    applied = (Db.String(reader, 0), reader.GetString(1), reader.GetString(2), reader.GetString(3));
                }
            }

            if (applied is not { } version)
            {
                continue;
            }

            var (id, at) = (Guid.CreateVersion7(), now.ToUniversalTime());
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var insert = new NpgsqlCommand(ProfileSql, connection, transaction)
            {
                Parameters = { Db.P(Guid.CreateVersion7()), Db.P(level), Db.P(host), Db.P(version.Preset), Db.P(id), Db.P(at) },
            })
            {
                if (await insert.ExecuteScalarAsync(cancellationToken) is not Guid profile)
                {
                    continue;
                }

                await using var copy = new NpgsqlCommand(VersionSql, connection, transaction)
                {
                    Parameters = { Db.P(id), Db.P(profile), Db.P(version.Profile), Db.P(version.Origin), Db.P(version.CreatedBy), Db.P(at) },
                };
                await copy.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            carried++;
        }

        return carried;
    }
}
