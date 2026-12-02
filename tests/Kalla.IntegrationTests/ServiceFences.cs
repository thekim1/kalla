using Microsoft.EntityFrameworkCore;
using Kalla.TestKit;

namespace Kalla.IntegrationTests;

/// <summary>
/// A migration test's upgrade that crosses a migration marked <c>StopsServices</c> (data-model §10): the role is held out of the schemas,
/// then admitted with the build that contains every migration, as the service's own start does (<c>SchemaAdmissionService</c>).
/// </summary>
internal static class ServiceFences
{
    private const string ReadSettings = """SELECT count(*) FROM config."Settings" """;

    public static async Task AdmitCurrentBuildAsync(RagDatabase database, string role)
    {
        await Sql.ShouldBeDeniedAsync(database.Connection(role), ReadSettings);
        string build;
        await using (var db = TestPostgres.Context(database.Connection(RagDatabase.Migrator)))
        {
            build = db.Database.GetMigrations().Last();
        }

        await Sql.ExecuteAsync(database.Connection(role), $"SELECT public.kalla_admit('{build}')");
        await Sql.ExecuteAsync(database.Connection(role), ReadSettings);
    }
}
