namespace Kalla.Mcp.Kommun.Tariffs;

/// <summary><c>Tariffs:Directory</c>: where the tariff files are; relative paths are taken from the binary's directory.</summary>
public sealed class TariffOptions
{
    public const string SectionName = "Tariffs";

    public string Directory { get; set; } = Path.Combine("Data", "tariffs");

    public string ResolvedDirectory => Path.IsPathRooted(Directory) ? Directory : Path.Combine(AppContext.BaseDirectory, Directory);
}

/// <summary>Loads the tariffs when the host starts, so an invalid file stops it before it serves a call (tools design §8.5).</summary>
public sealed partial class TariffCatalogStartup(IServiceProvider services, ILogger<TariffCatalogStartup> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var catalog = services.GetRequiredService<TariffCatalog>();
        var feeTypes = catalog.Tariffs.Sum(t => t.FeeTypes.Count);
        LogLoaded(logger, catalog.Tariffs.Count, feeTypes);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Loaded {Files} tariff files with {FeeTypes} fee types")]
    private static partial void LogLoaded(ILogger logger, int files, int feeTypes);
}
