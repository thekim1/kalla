using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kalla.Tools.Auth;

/// <summary>Which credential the tool identity has in this process (tools design §4.6).</summary>
public enum ToolCredentialKind
{
    None,

    /// <summary>The Keycloak client secret (<c>Tools:ClientSecret</c>).</summary>
    Secret,

    /// <summary>The Entra certificate (<c>Tools:CertificatePath</c>), for a <c>private_key_jwt</c> assertion.</summary>
    Certificate,
}

/// <summary>
/// The tool identity's credential (tools design §4.6): the certificate when its file is mounted, otherwise the client
/// secret. The certificate is read again when its file changes, so a renewal needs no restart. Neither value is ever
/// logged; a certificate that cannot be read counts as missing (fail closed) and is logged without its content.
/// </summary>
public sealed partial class ToolCredentials(IOptions<ToolsOptions> options, ILogger<ToolCredentials> logger) : IDisposable
{
    private readonly Lock _gate = new();
    private X509Certificate2? _certificate;
    private DateTime _certificateWritten;

    public ToolCredentialKind Kind => Certificate is not null ? ToolCredentialKind.Certificate
        : string.IsNullOrEmpty(options.Value.ClientSecret) ? ToolCredentialKind.None : ToolCredentialKind.Secret;

    public string ClientId => options.Value.ClientId;

    public string? ClientSecret => string.IsNullOrEmpty(options.Value.ClientSecret) ? null : options.Value.ClientSecret;

    /// <summary>The mounted certificate with its private key, or null.</summary>
    public X509Certificate2? Certificate
    {
        get
        {
            var path = options.Value.CertificatePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }

            lock (_gate)
            {
                var written = File.GetLastWriteTimeUtc(path);
                if (_certificate is not null && written == _certificateWritten)
                {
                    return _certificate;
                }

                _certificate?.Dispose();
                _certificate = null;
                _certificateWritten = written;
                try
                {
                    var certificate = X509CertificateLoader.LoadPkcs12FromFile(path, options.Value.CertificatePassword);
                    if (!certificate.HasPrivateKey || certificate.GetRSAPrivateKey() is null)
                    {
                        certificate.Dispose();
                        LogUnusable(logger, path, "no RSA private key");
                        return null;
                    }

                    _certificate = certificate;
                }
                catch (CryptographicException e)
                {
                    LogUnusable(logger, path, e.GetType().Name);
                }

                return _certificate;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _certificate?.Dispose();
            _certificate = null;
        }
    }

    [LoggerMessage(LogLevel.Error, "The tool identity's certificate {Path} cannot be used ({Problem}); it counts as missing")]
    private static partial void LogUnusable(ILogger logger, string path, string problem);
}
