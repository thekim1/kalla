using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace Kalla.Mcp.Evenemang.Events;

/// <summary><c>Events:*</c> (tools design §8.6), checked when the host starts.</summary>
public sealed class EventOptions : IValidatableObject
{
    public const string SectionName = "Events";

    private static readonly string[] NowFormats = ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss"];

    /// <summary>
    /// A saved calendar page to read instead of the live one; a relative path is taken from the binary's directory.
    /// Development only: a deployment must never answer from a test file.
    /// </summary>
    public string? SourceFile { get; set; }

    /// <summary>
    /// The time the server's clock starts at, Swedish local time (<c>2026-12-22T08:00</c>), since a saved page grows old.
    /// Development only. It moves the calendar's clock and nothing else: tokens are checked against the real time.
    /// </summary>
    public string? Now { get; set; }

    /// <summary>
    /// The calendar's page: what is fetched when there is no <see cref="SourceFile"/>, and what every result names as its
    /// source. <c>https</c> only, but for Development, where a test's own site has no certificate.
    /// </summary>
    public string SourceUrl { get; set; } = "https://www.skola.umea.se/skolor/ung-i-umea-kommun/sidor/hander-pa-lovet.html";

    /// <summary>
    /// The time between two fetches of the page. A site is not to be asked more often than every 15 minutes, and above 5
    /// hours the copy would be old (<see cref="EventCatalogue.StaleAfter"/>) before it is renewed.
    /// </summary>
    [Range(15, 300, ErrorMessage = "Events:RefreshMinutes must be from {1} to {2}.")]
    public int RefreshMinutes { get; set; } = 60;

    /// <summary>The hosts an event's link may lead to. The default is in appsettings.json, as a bound list adds to one set here.</summary>
    public IList<string> LinkHosts { get; set; } = [];

    /// <summary>Set by the host.</summary>
    internal bool IsDevelopment { get; set; }

    /// <summary><see cref="Now"/> as a local time; null when unset or unreadable.</summary>
    internal DateTime? StartsAt =>
        DateTime.TryParseExact(Now, NowFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var now) && SwedishTime.IsReadable(now) ? now : null;

    internal string ResolvedSourceFile => Path.Combine(AppContext.BaseDirectory, SourceFile ?? "");

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!IsDevelopment && !string.IsNullOrEmpty(SourceFile))
        {
            yield return new ValidationResult("Events:SourceFile is for Development only: remove it, a deployment never answers from a file.", [nameof(SourceFile)]);
        }

        if (!IsDevelopment && !string.IsNullOrEmpty(Now))
        {
            yield return new ValidationResult("Events:Now is for Development only: remove it, a deployment uses the real time.", [nameof(Now)]);
        }

        if (!string.IsNullOrEmpty(Now) && StartsAt is null)
        {
            yield return new ValidationResult("Events:Now must be a local time such as 2026-12-22T08:00.", [nameof(Now)]);
        }

        if (!Uri.TryCreate(SourceUrl, UriKind.Absolute, out var source) || !(source.Scheme == Uri.UriSchemeHttps || (IsDevelopment && source.Scheme == Uri.UriSchemeHttp)) || source.UserInfo.Length > 0)
        {
            yield return new ValidationResult("Events:SourceUrl must be an absolute https URL.", [nameof(SourceUrl)]);
        }

        if (LinkHosts.Count == 0 || LinkHosts.Any(h => Uri.CheckHostName(h) == UriHostNameType.Unknown))
        {
            yield return new ValidationResult("Events:LinkHosts must list host names only, at least one.", [nameof(LinkHosts)]);
        }
    }
}
