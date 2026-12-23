using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Channels;
using Kalla.Mcp.Evenemang.Events;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Kalla.Mcp.Evenemang.Tests;

/// <summary>
/// No test leaves the machine: whatever starts the server here without naming a page gets an address that nothing listens
/// on, for the whole process, instead of the default, which is the real calendar's; and no server starts on an address that
/// is not this machine's (<see cref="Guard"/>), whether it would fetch it or only name it.
/// </summary>
internal static class NoRealSite
{
    public const string Url = "https://127.0.0.1:1/kalender.html";

    public const string Refusal = "A test must not name a page on another machine.";

    [ModuleInitializer]
    public static void Set() => Environment.SetEnvironmentVariable("Events__SourceUrl", Url);

    public static void Guard(IWebHostBuilder builder) => builder.ConfigureTestServices(services => services.PostConfigure<EventOptions>(o =>
    {
        if (Uri.TryCreate(o.SourceUrl, UriKind.Absolute, out var url) && url.Host.Length > 0 && !url.IsLoopback)
        {
            throw new InvalidOperationException(Refusal);
        }
    }));
}

/// <summary>The calendar's web site, in process: it answers what the test says and remembers what it was asked.</summary>
public sealed class CalendarSite : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<SiteRequest> _requests = new();
    private readonly Channel<bool> _arrived = Channel.CreateUnbounded<bool>();
    private readonly Channel<bool> _aborted = Channel.CreateUnbounded<bool>();

    private CalendarSite(WebApplication app) => _app = app;

    /// <summary>The page with a query, which no log may show.</summary>
    public string Url => _app.Urls.Single() + "/kalender.html?nyckel=hemlig-nyckel";

    public RequestDelegate Answer { get; set; } = Page(Fixture());

    public IReadOnlyCollection<SiteRequest> Requests => _requests;

    /// <summary>Waits for a request to reach an answer that calls <see cref="HangAsync"/>.</summary>
    public Task ArrivedAsync() => Signals.NextAsync(_arrived);

    /// <summary>Waits for the client to hang up on one.</summary>
    public Task AbortedAsync() => Signals.NextAsync(_aborted);

    public static async Task<CalendarSite> StartAsync(X509Certificate2? certificate = null)
    {
        var builder = WebApplication.CreateEmptyBuilder(new());
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrelCore().UseKestrelHttpsConfiguration().ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, o =>
        {
            if (certificate is not null)
            {
                o.UseHttps(certificate);
            }
        }));
        var app = builder.Build();
        var site = new CalendarSite(app);
        app.Run(http =>
        {
            site._requests.Enqueue(new(http.Request.Method, http.Request.Path, http.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase)));
            return site.Answer(http);
        });
        await app.StartAsync(TestContext.Current.CancellationToken);
        return site;
    }

    /// <summary>A server that writes these bytes to each connection and closes it: answers that Kestrel itself would refuse to give.</summary>
    public static async Task<(IAsyncDisposable Site, string Url)> RawAsync(byte[] answer)
    {
        var builder = WebApplication.CreateEmptyBuilder(new());
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrelCore().ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, o => o.Run(async connection =>
        {
            var request = await connection.Transport.Input.ReadAsync(connection.ConnectionClosed);
            connection.Transport.Input.AdvanceTo(request.Buffer.End);
            await connection.Transport.Output.WriteAsync(answer, connection.ConnectionClosed);
            await connection.Transport.Output.CompleteAsync();
        })));
        var app = builder.Build();
        app.Run(_ => Task.CompletedTask);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return (app, app.Urls.Single() + "/kalender.html");
    }

    /// <summary>Holds the answer until the client hangs up.</summary>
    public async Task HangAsync(HttpContext http)
    {
        _arrived.Writer.TryWrite(true);
        try
        {
            await Task.Delay(Timeout.Infinite, http.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            _aborted.Writer.TryWrite(true);
        }
    }

    public static RequestDelegate Status(int status, params (string Name, string Value)[] headers) => http =>
    {
        http.Response.StatusCode = status;
        foreach (var (name, value) in headers)
        {
            http.Response.Headers[name] = value;
        }

        return http.Response.WriteAsync("<html>Sidmärke</html>");
    };

    public static RequestDelegate Page(string page) => Bytes(Encoding.UTF8.GetBytes(page));

    public static RequestDelegate Bytes(byte[] page, string? contentType = "text/html; charset=utf-8", string? encoding = null) => async http =>
    {
        http.Response.ContentType = contentType;
        if (encoding is not null)
        {
            http.Response.Headers.ContentEncoding = encoding;
        }

        await http.Response.Body.WriteAsync(page, http.RequestAborted);
    };

    /// <summary>The invented events of <c>Fixtures/</c>, 63 rows.</summary>
    public static string Fixture() => File.ReadAllText(EvenemangFactory.Fixture("events-page.html"));

    /// <summary>A calendar of these rows (raw JSON).</summary>
    public static string Calendar(params string[] rows) =>
        "<html><script>angular.module(\"SchoolBreakListing\").value(\"config\", angular.fromJson({\"categories\":[{\"id\":15,\"name\":\"Familj\"}],\"events\":["
        + string.Join(',', rows) + "]}));</script></html>";

    public static string Row(string name, string from, string to) =>
        $$"""{"name":"{{name}}","text":"Textmärke.","from":"{{from}}","to":"{{to}}","url":"https://alltomvasterbotten.se/evenemang/bad/","isFree":true,"categories":[]}""";

    public static X509Certificate2 SelfSigned()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        var request = new CertificateRequest("CN=kalender.test", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(names.Build());
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}

public sealed record SiteRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers);

/// <summary>
/// A clock that stands still until the test moves it, and that tells when the fetching has gone to sleep: a wait is known
/// only once its timer is there, so the test never moves the clock too early and never waits for real time.
/// </summary>
public sealed class SteppedTime() : FakeTimeProvider(Sample.Instant("2026-12-22 08:00")), IDisposable
{
    private readonly Channel<TimeSpan> _waits = Channel.CreateUnbounded<TimeSpan>();
    private readonly Channel<TimeSpan> _limits = Channel.CreateUnbounded<TimeSpan>();

    /// <summary>The wait after the next fetch that ends; the fetch is counted, logged and its copy in place by then.</summary>
    public Task<TimeSpan> NextWaitAsync() => Signals.NextAsync(_waits);

    /// <summary>The time limit of the next fetch that begins.</summary>
    public Task<TimeSpan> NextLimitAsync() => Signals.NextAsync(_limits);

    public bool IsWaiting => _waits.Reader.TryPeek(out _);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        (dueTime < TimeSpan.FromMinutes(1) ? _limits : _waits).Writer.TryWrite(dueTime);
        return timer;
    }

    public void Dispose() => _waits.Writer.TryComplete();
}

internal static class Signals
{
    /// <summary>The next one, or a failure after a while of real time instead of a test that hangs.</summary>
    public static async Task<T> NextAsync<T>(Channel<T> channel) =>
        await channel.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
}

/// <summary>What the fetching's instruments gave, by the server they belong to; made before the server, whose first fetch it must not miss.</summary>
public sealed class EventMeters : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly ConcurrentQueue<(object? Scope, string Outcome)> _fetches = new();
    private readonly ConcurrentQueue<(object? Scope, double Age)> _ages = new();

    public EventMeters()
    {
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == "Kalla" && instrument.Name.StartsWith("rag.mcp.events.", StringComparison.Ordinal))
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            _fetches.Enqueue((instrument.Meter.Scope, $"{instrument.Name} {string.Join(',', tags.ToArray().Select(t => $"{t.Key}={t.Value}"))} {value}")));
        _listener.SetMeasurementEventCallback<double>((instrument, value, _, _) => _ages.Enqueue((instrument.Meter.Scope, value)));
        _listener.Start();
    }

    /// <summary>The outcomes of the server's fetches, in order.</summary>
    public string[] Outcomes(IServiceProvider server) =>
        [.. _fetches.Where(f => f.Scope == Scope(server)).Select(f => f.Outcome.Replace("rag.mcp.events.fetch outcome=", "", StringComparison.Ordinal).Replace(" 1", "", StringComparison.Ordinal))];

    /// <summary>The age the server reports now, in seconds; null when it reports none.</summary>
    public double? Age(IServiceProvider server)
    {
        _ages.Clear();
        _listener.RecordObservableInstruments();
        return _ages.Where(a => a.Scope == Scope(server)).Select(a => (double?)a.Age).SingleOrDefault();
    }

    private static object Scope(IServiceProvider server) => server.GetService(typeof(IMeterFactory))!;

    public void Dispose() => _listener.Dispose();
}
