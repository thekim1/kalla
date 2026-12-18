using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using Kalla.TestKit;

[assembly: AssemblyFixture(typeof(Kalla.AdminApi.Tests.AdminKeycloak))]

namespace Kalla.AdminApi.Tests;

/// <summary>
/// The test process's one Keycloak (#1559), started by the first class that asks for it, so a shard without Keycloak
/// tests starts none. It holds the bundled realm <c>fors</c> (<c>dev/keycloak/fors-realm.json</c>, imported at start with
/// the secrets below) for <see cref="KeycloakFixture"/>, and the bootstrap service account <c>fors-realm-import</c> on a
/// network of its own (alias <c>keycloak</c>) for keycloak-config-cli: each <see cref="RealmImport"/> imports into a
/// realm of its own. Imports run one at a time (<see cref="ImportAsync{T}"/>): Keycloak's dev mode keeps its data in one
/// H2 file, and parallel realm imports would wait on its locks.
/// </summary>
public sealed class AdminKeycloak : IAsyncLifetime
{
    public const int Port = 8080;

    /// <summary>The bootstrap service account keycloak-config-cli signs in as (the gateway's import job's client).</summary>
    public const string ImportClientId = "fors-realm-import";

    private readonly SemaphoreSlim _start = new(1, 1);
    private readonly SemaphoreSlim _imports = new(1, 1);
    private INetwork? _network;
    private IContainer? _keycloak;
    private Exception? _failed;

    public string AdminPassword { get; } = TestSecrets.RandomHex(16);
    public string ImportSecret { get; } = TestSecrets.RandomHex();

    /// <summary>The secrets of realm <c>fors</c>'s clients and its dev users' password.</summary>
    public string OidcClientSecret { get; } = TestSecrets.RandomHex();
    public string UserPassword { get; } = TestSecrets.RandomHex(16);
    public string ApiClientSecret { get; } = TestSecrets.RandomHex();
    public string OwuiClientSecret { get; } = TestSecrets.RandomHex();

    /// <summary>The network keycloak-config-cli joins to reach Keycloak as <c>http://keycloak:8080</c>.</summary>
    public INetwork Network => _network ?? throw new InvalidOperationException("Keycloak is not started: call StartedAsync first.");

    public string BaseUrl
    {
        get
        {
            var keycloak = _keycloak ?? throw new InvalidOperationException("Keycloak is not started: call StartedAsync first.");
            return $"http://{keycloak.Hostname}:{keycloak.GetMappedPublicPort(Port)}";
        }
    }

    /// <summary>
    /// Starts Keycloak on the first call; later calls wait for that start. A Keycloak that does not come up fails every later
    /// caller at once with the same cause, rather than each class waiting out the five-minute start again.
    /// </summary>
    public async Task<AdminKeycloak> StartedAsync()
    {
        await _start.WaitAsync();
        try
        {
            if (_failed is not null)
            {
                throw new InvalidOperationException("The test process's Keycloak failed to start; see the first failure.", _failed);
            }

            if (_keycloak is null)
            {
                var network = new NetworkBuilder().Build();
                await network.CreateAsync();
                var keycloak = new ContainerBuilder(KeycloakFixture.Image)
                    .WithTestJvm()
                    .WithNetwork(network)
                    .WithNetworkAliases("keycloak")
                    .WithCommand("start-dev", "--import-realm")
                    .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
                    .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", AdminPassword)
                    .WithEnvironment("KC_BOOTSTRAP_ADMIN_CLIENT_ID", ImportClientId)
                    .WithEnvironment("KC_BOOTSTRAP_ADMIN_CLIENT_SECRET", ImportSecret)
                    .WithEnvironment("KALLA_OIDC_CLIENT_SECRET", OidcClientSecret)
                    .WithEnvironment("KALLA_DEV_USER_PASSWORD", UserPassword)
                    .WithEnvironment("KALLA_API_CLIENT_SECRET", ApiClientSecret)
                    .WithEnvironment("KALLA_OWUI_CLIENT_SECRET", OwuiClientSecret)
                    .WithEnvironment("KALLA_TOOLS_CLIENT_SECRET", TestSecrets.RandomHex())
                    .WithResourceMapping(new FileInfo(TestPostgres.RepositoryFile(Path.Combine("dev", "keycloak", "fors-realm.json"))), "/opt/keycloak/data/import/")
                    .WithPortBinding(Port, true)
                    .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
                        request => request.ForPort(Port).ForPath("/realms/fors/.well-known/openid-configuration"),
                        wait => wait.WithTimeout(TimeSpan.FromMinutes(5))))
                    .Build();
                try
                {
                    await ContainerLog.StartAsync(keycloak, "Keycloak");
                }
                catch (Exception e)
                {
                    _failed = e;
                    await keycloak.DisposeAsync();
                    await network.DisposeAsync();
                    throw;
                }

                (_network, _keycloak) = (network, keycloak);
            }

            return this;
        }
        finally
        {
            _start.Release();
        }
    }

    /// <summary>Runs <paramref name="import"/> while no other realm import runs on this Keycloak.</summary>
    public async Task<T> ImportAsync<T>(Func<Task<T>> import)
    {
        ArgumentNullException.ThrowIfNull(import);
        await _imports.WaitAsync();
        try
        {
            return await import();
        }
        finally
        {
            _imports.Release();
        }
    }

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (_keycloak is not null)
        {
            await _keycloak.DisposeAsync();
        }

        if (_network is not null)
        {
            await _network.DisposeAsync();
        }

        _start.Dispose();
        _imports.Dispose();
    }
}
