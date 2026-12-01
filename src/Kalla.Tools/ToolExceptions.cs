namespace Kalla.Tools;

/// <summary>
/// The hub could not authenticate to a tool server (tools design §4.6): no request was sent. <see cref="Code"/> is
/// <c>credential_unavailable</c> or <c>token_failed</c> (P3 adds <c>claims_required</c> and <c>consent_required</c>).
/// The message never holds a token, a secret or the identity provider's answer.
/// </summary>
public sealed class ToolAuthException : Exception
{
    public const string CredentialUnavailable = "credential_unavailable";
    public const string TokenFailed = "token_failed";

    public ToolAuthException(string code, string message, Exception? inner = null)
        : base(message, inner)
    {
        Code = code;
    }

    public ToolAuthException()
        : this(TokenFailed, "The tool hub could not get a token.")
    {
    }

    public ToolAuthException(string message)
        : this(TokenFailed, message)
    {
    }

    public ToolAuthException(string message, Exception innerException)
        : this(TokenFailed, message, innerException)
    {
    }

    public string Code { get; }
}

/// <summary>
/// The hub refused to talk to a tool server, or the server answered outside the protocol the hub accepts (tools design
/// §4.2): <see cref="Code"/> is one of the constants.
/// </summary>
public sealed class ToolConnectionException : Exception
{
    /// <summary>The URL is not absolute <c>https</c> (<c>http</c> only in Development) or carries user information.</summary>
    public const string UrlRefused = "url_refused";

    /// <summary>The host resolved to no address, or to an address outside <c>Tools:HostedNetworks</c> (the <c>mcp</c> network).</summary>
    public const string OutsideHostedNetwork = "outside_hosted_network";

    /// <summary>The server answered with a redirect; the hub follows none (a 3xx is an error).</summary>
    public const string RedirectRefused = "redirect_refused";

    /// <summary><c>tools/list</c> listed more than 500 tools.</summary>
    public const string TooManyTools = "too_many_tools";

    public ToolConnectionException(string code, string message, Exception? inner = null)
        : base(message, inner)
    {
        Code = code;
    }

    public ToolConnectionException()
        : this(UrlRefused, "The tool server was refused.")
    {
    }

    public ToolConnectionException(string message)
        : this(UrlRefused, message)
    {
    }

    public ToolConnectionException(string message, Exception innerException)
        : this(UrlRefused, message, innerException)
    {
    }

    public string Code { get; }
}
