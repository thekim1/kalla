using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Kalla.TestKit;

/// <summary>
/// A <see cref="WebApplicationFactory{TEntryPoint}"/> whose failed start reports the start's own exception (#1201, K-22).
/// Use it as the root of a test host whose start a test expects to fail.
/// </summary>
public class StartReportingFactory<TEntryPoint> : WebApplicationFactory<TEntryPoint>
    where TEntryPoint : class
{
    protected override IHost CreateHost(IHostBuilder builder) => HostStarts.Create(builder, base.CreateHost);
}

/// <summary>
/// Why a failed start can show up as <c>ObjectDisposedException: IServiceProvider</c> (#1201, K-22). With a top-level
/// <c>Program</c>, <c>WebApplicationFactory</c> builds the host through <c>DeferredHostBuilder</c>: the application's own
/// thread goes on from <c>Build()</c> to <c>app.Run()</c>, and the factory then calls <c>DeferredHost.StartAsync</c>, which
/// first reads <c>_host.Services.GetRequiredService&lt;IHostApplicationLifetime&gt;()</c> and then waits for the
/// application's start (aspnetcore <c>src/Mvc/Mvc.Testing/src/DeferredHostBuilder.cs</c>). When the start fails,
/// <c>HostingAbstractionsHostExtensions.RunAsync</c> disposes the host in its <c>finally</c>, then the exception ends the
/// entry point (<c>DeferredHostBuilder.EntryPointCompleted</c>). If the application's thread gets there before the factory
/// reads <c>Services</c>, as it can under load, the read throws <c>ObjectDisposedException</c> and the start's own
/// exception, already waiting in the deferred host, is never read. <see cref="Create"/> reads it then.
/// </summary>
public static class HostStarts
{
    private static readonly TimeSpan EntryPointWait = TimeSpan.FromSeconds(30);

    /// <summary>
    /// <paramref name="create"/> (the factory's own <c>CreateHost</c>) on <paramref name="builder"/>; when it throws
    /// <see cref="ObjectDisposedException"/> because the application's start failed first, the start's own exception instead.
    /// <paramref name="appFirst"/> makes the race certain (the factory starts only after the application has ended), to test this.
    /// </summary>
    public static IHost Create(IHostBuilder builder, Func<IHostBuilder, IHost> create, bool appFirst = false)
    {
        ArgumentNullException.ThrowIfNull(create);
        var recording = new RecordingHostBuilder(builder, appFirst);
        try
        {
            return create(recording);
        }
        catch (ObjectDisposedException) when (recording.Host is { } host && EntryPoint(host) is { } entry)
        {
            entry.ContinueWith(_ => { }, TaskScheduler.Default).Wait(EntryPointWait);
            if (entry.Exception?.InnerException is { } own)
            {
                ExceptionDispatchInfo.Throw(own);
            }

            throw;
        }
    }

    /// <summary>The deferred host's start task, which ends with the entry point's exception; null for any other host.</summary>
    internal static Task? EntryPoint(IHost host) =>
        (host.GetType().GetField("_hostStartedTcs", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(host) as TaskCompletionSource)?.Task;

    /// <summary>The factory's builder, keeping the host it built.</summary>
    private sealed class RecordingHostBuilder(IHostBuilder inner, bool appFirst) : IHostBuilder
    {
        public IHost? Host { get; private set; }

        public IDictionary<object, object> Properties => inner.Properties;

        public IHost Build()
        {
            Host = inner.Build();
            if (appFirst && EntryPoint(Host) is { } entry)
            {
                entry.ContinueWith(_ => { }, TaskScheduler.Default).Wait(EntryPointWait);
            }

            return Host;
        }

        public IHostBuilder ConfigureAppConfiguration(Action<HostBuilderContext, IConfigurationBuilder> configureDelegate) =>
            Chain(inner.ConfigureAppConfiguration(configureDelegate));

        public IHostBuilder ConfigureContainer<TContainerBuilder>(Action<HostBuilderContext, TContainerBuilder> configureDelegate) =>
            Chain(inner.ConfigureContainer(configureDelegate));

        public IHostBuilder ConfigureHostConfiguration(Action<IConfigurationBuilder> configureDelegate) =>
            Chain(inner.ConfigureHostConfiguration(configureDelegate));

        public IHostBuilder ConfigureServices(Action<HostBuilderContext, IServiceCollection> configureDelegate) =>
            Chain(inner.ConfigureServices(configureDelegate));

        public IHostBuilder UseServiceProviderFactory<TContainerBuilder>(IServiceProviderFactory<TContainerBuilder> factory)
            where TContainerBuilder : notnull =>
            Chain(inner.UseServiceProviderFactory(factory));

        public IHostBuilder UseServiceProviderFactory<TContainerBuilder>(Func<HostBuilderContext, IServiceProviderFactory<TContainerBuilder>> factory)
            where TContainerBuilder : notnull =>
            Chain(inner.UseServiceProviderFactory(factory));

        private RecordingHostBuilder Chain(IHostBuilder _) => this;
    }
}
