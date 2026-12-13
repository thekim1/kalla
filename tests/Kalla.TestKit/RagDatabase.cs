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
    {
        var builder = TestPostgres.Builder();
        foreach (var name in SecretFiles)
        {
            builder = builder.WithResourceMapping(Encoding.UTF8.GetBytes(Password + "\n"), $"/run/postgres-secrets/{name}_password");
        }

        _postgres = builder.Build();
        _templates = templates;
    }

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
        var initSql = await File.ReadAllTextAsync(TestPostgres.RepositoryFile(Path.Combine("deploy", "postgres", "init.sql")));
        var result = await _postgres.ExecScriptAsync("\\set ON_ERROR_STOP on\n" + initSql);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"init.sql failed ({result.ExitCode}): {result.Stderr}");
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

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
