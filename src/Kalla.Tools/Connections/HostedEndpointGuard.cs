using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace Kalla.Tools.Connections;

/// <summary>Name resolution behind <see cref="HostedEndpointGuard"/>; a fake in tests.</summary>
public interface IToolDnsResolver
{
    Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken);
}

public sealed class SystemToolDnsResolver : IToolDnsResolver
{
    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) => Dns.GetHostAddressesAsync(host, cancellationToken);
}

/// <summary>
/// The hosted-subnet check (tools design §4.2; the inverse of the worker's egress guard, connectors design §7): a
/// <c>hosted</c> server's host must resolve only into <c>Tools:HostedNetworks</c>, the <c>mcp</c> network. It runs on
/// <b>every connection</b> as the <see cref="SocketsHttpHandler.ConnectCallback"/>, which resolves the host once and
/// connects to the checked address itself, so a changed DNS answer cannot move a pooled client elsewhere. Registration
/// (B-91) uses <see cref="CheckAsync"/> for the same rule.
/// </summary>
public sealed class HostedEndpointGuard(IOptions<ToolsOptions> options, IToolDnsResolver dns)
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(3);

    /// <summary>The URL's form: absolute, <c>https</c> (<c>http</c> only in Development), no user information.</summary>
    public void CheckUrl(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri || !(url.Scheme == Uri.UriSchemeHttps || (options.Value.AllowHttp && url.Scheme == Uri.UriSchemeHttp))
            || !string.IsNullOrEmpty(url.UserInfo) || !string.IsNullOrEmpty(url.Fragment))
        {
            throw new ToolConnectionException(ToolConnectionException.UrlRefused, "A tool server URL is an absolute https URL without user information.");
        }
    }

    /// <summary>The URL's form and its host's addresses, as on a connection.</summary>
    public async Task CheckAsync(Uri url, CancellationToken cancellationToken)
    {
        CheckUrl(url);
        await ResolveAsync(url.IdnHost, cancellationToken);
    }

    /// <summary>The host's addresses, all inside the hosted networks; throws <see cref="ToolConnectionException"/> otherwise.</summary>
    public async Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(host);
        var networks = options.Value.ParsedHostedNetworks();
        var addresses = IPAddress.TryParse(host.Trim('[', ']'), out var literal) ? [literal] : await dns.ResolveAsync(host, cancellationToken);
        var normalised = addresses.Select(a => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a).ToArray();
        if (normalised.Length == 0 || networks.Count == 0 || !normalised.All(a => networks.Any(n => n.Contains(a))))
        {
            throw new ToolConnectionException(ToolConnectionException.OutsideHostedNetwork,
                "The tool server's host does not resolve into the mcp network (Tools:HostedNetworks).");
        }

        return normalised;
    }

    /// <summary>The <see cref="SocketsHttpHandler.ConnectCallback"/>: check, then connect to the first checked address that answers.</summary>
    public async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var addresses = await ResolveAsync(context.DnsEndPoint.Host, cancellationToken);
        SocketException? last = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(ConnectTimeout);
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), timeout.Token);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException e)
            {
                socket.Dispose();
                last = e;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The 3 s connect bound passed: that address did not accept the connection either.
                socket.Dispose();
                last = new SocketException((int)SocketError.TimedOut);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw new HttpRequestException(HttpRequestError.ConnectionError, "No address of the tool server accepted the connection.", last);
    }
}
