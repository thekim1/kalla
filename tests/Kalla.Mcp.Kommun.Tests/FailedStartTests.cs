using Kalla.Mcp.Testing;
using Kalla.TestKit;
using Microsoft.Extensions.Hosting;

namespace Kalla.Mcp.Kommun.Tests;

/// <summary>
/// The cause of #1201 made certain, and <see cref="HostStarts"/>' answer to it (K-22): when the application's own start fails
/// and disposes the host before the factory reads its services, the factory's read throws <c>ObjectDisposedException</c>;
/// the helper reports the start's own exception instead.
/// </summary>
public sealed class FailedStartTests
{
    [Fact]
    public void When_the_application_ends_first_the_plain_start_reads_a_disposed_provider()
    {
        using var factory = new AppFirstFactory(report: false);
        factory.Settings["Mcp:Authority"] = "";

        var e = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.IsType<ObjectDisposedException>(e);
        Assert.DoesNotContain("Mcp:Authority", e.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void When_the_application_ends_first_the_helper_reports_the_starts_own_exception()
    {
        using var factory = new AppFirstFactory(report: true);
        factory.Settings["Mcp:Authority"] = "";

        var e = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.IsNotType<ObjectDisposedException>(e);
        Assert.Contains("Mcp:Authority", e.ToString(), StringComparison.Ordinal);
    }

    /// <summary>The factory starts the host only once the application's entry point has ended.</summary>
    private sealed class AppFirstFactory(bool report) : McpServerFactory<Program>(McpKommunFactory.Name)
    {
        protected override IHost CreateHost(IHostBuilder builder)
        {
            if (report)
            {
                return HostStarts.Create(builder, base.CreateHost, appFirst: true);
            }

            var host = builder.Build();
            // Null when the framework renamed DeferredHost._hostStartedTcs: HostStarts would then report nothing, so this canary says so.
            var entry = HostStarts.EntryPoint(host) ?? throw new InvalidOperationException(
                "DeferredHost._hostStartedTcs was not found: the framework changed and HostStarts needs a look.");
            entry.ContinueWith(_ => { }, TaskScheduler.Default).Wait(TimeSpan.FromSeconds(30));
            host.Start();
            return host;
        }
    }
}
