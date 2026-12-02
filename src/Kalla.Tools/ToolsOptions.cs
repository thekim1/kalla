using System.ComponentModel.DataAnnotations;
using System.Net;
using Kalla.Domain.Services;

namespace Kalla.Tools;

/// <summary>
/// <c>Tools:*</c>, the deployment knobs of the in-process tool hub (tools design §4.2, §4.3, §4.6; repo-and-deployment §3),
/// read by the chat role of kalla-api and by kalla-admin. The credential of the tool identity <c>kalla-tools</c> is the
/// certificate at <see cref="CertificatePath"/> (Entra, <c>private_key_jwt</c>) or, when it is not mounted, the client
/// secret <see cref="ClientSecret"/> (Keycloak, the secret file <c>Tools__ClientSecret</c>); neither is ever in the database.
/// </summary>
public sealed class ToolsOptions : IValidatableObject
{
    public const string SectionName = "Tools";

    /// <summary>The certificate's default mount (tools design §4.6; api and admin only, never the worker).</summary>
    public const string DefaultCertificatePath = "/run/certs/kalla-tools-entra.pfx";

    /// <summary>The OIDC authority the token is asked from; unset = <c>Oidc:Authority</c>, the deployment's <c>KALLA_OIDC_AUTHORITY</c>.</summary>
    public string? Authority { get; set; }

    /// <summary>The tool identity's client (Keycloak) or application (Entra) id.</summary>
    [Required]
    public string ClientId { get; set; } = "kalla-tools";

    /// <summary>The Keycloak client secret of <see cref="ClientId"/>; used only when no certificate is mounted.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>The Entra certificate (PKCS #12) for the <c>private_key_jwt</c> assertion; preferred when the file exists.</summary>
    public string CertificatePath { get; set; } = DefaultCertificatePath;

    /// <summary>The certificate file's password, if it has one.</summary>
    public string? CertificatePassword { get; set; }

    /// <summary>
    /// The <c>mcp</c> network's subnets in CIDR notation: a hosted server's host must resolve into them, checked on every
    /// connection (tools design §4.2). Empty = no server is reachable (fail closed).
    /// </summary>
    public string[] HostedNetworks { get; set; } = [];

    /// <summary>The most pooled MCP clients a process keeps (tools design §4.3); the least recently used is closed first.</summary>
    [Range(1, 10_000)]
    public int MaxPooledClients { get; set; } = 50;

    /// <summary>A pooled client unused this long is closed (tools design §4.3).</summary>
    public TimeSpan PooledClientIdleTimeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// A pooled client is verified again before its next call once its last verification is older than this (tools design
    /// §4.3), so a definition changed behind a live connection stops being called within it.
    /// </summary>
    public TimeSpan VerifyInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>The largest arguments object a call may send, in UTF-8 bytes (tools design §4.7 step 2).</summary>
    [Range(256, 1_048_576)]
    public int MaxArgumentBytes { get; set; } = 8 * 1024;

    /// <summary>The longest tool result the model sees, in characters, before the wrapper (tools design §4.8).</summary>
    [Range(1_000, 200_000)]
    public int MaxResultChars { get; set; } = 16_000;

    /// <summary>
    /// Whether the hub may call a <c>write</c> tool (tools design §5.5). Always false in P2: a start with it true fails
    /// validation; write tools arrive with confirmation in P3.
    /// </summary>
    public bool AllowWrite { get; set; }

    /// <summary>Set by the host: <c>http</c> server URLs only in Development (tools design §4.2).</summary>
    public bool AllowHttp { get; set; }

    /// <summary><see cref="HostedNetworks"/> parsed; invalid entries are refused by <see cref="Validate"/>.</summary>
    public IReadOnlyList<IPNetwork> ParsedHostedNetworks() => NetworkRanges.ParseValid(HostedNetworks);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        foreach (var entry in HostedNetworks)
        {
            if (!NetworkRanges.TryParse(entry, out _, out _))
            {
                yield return new ValidationResult($"Tools:HostedNetworks has an entry that is not an address or a CIDR network: '{entry}'.",
                    [nameof(HostedNetworks)]);
            }
        }

        if (VerifyInterval <= TimeSpan.Zero)
        {
            yield return new ValidationResult("Tools:VerifyInterval must be positive.", [nameof(VerifyInterval)]);
        }

        if (AllowWrite)
        {
            yield return new ValidationResult("Tools:AllowWrite must be false: write tools are not supported before P3 (tools design §5.5).",
                [nameof(AllowWrite)]);
        }

        if (PooledClientIdleTimeout <= TimeSpan.Zero)
        {
            yield return new ValidationResult("Tools:PooledClientIdleTimeout must be positive.", [nameof(PooledClientIdleTimeout)]);
        }
    }
}
