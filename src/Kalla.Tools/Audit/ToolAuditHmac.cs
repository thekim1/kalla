using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Kalla.Domain.Json;

namespace Kalla.Tools.Audit;

/// <summary>
/// The keyed hashes of the tool hub (tools design §9.1, §4.9) with <c>Security:ToolAuditKey</c> (≥ 32 characters; the
/// bootstrap generates it for kalla-api and kalla-admin). <see cref="Arguments"/> is <c>ToolCallEvents.ArgumentsHmac</c>:
/// HMAC-SHA-256 of the arguments' canonical JSON (RFC 8785), keyed because arguments are often guessable; chat's stored
/// tool calls use the same function, so the two can be joined. <see cref="Subject"/> is the subject's part of the
/// rate-limit keys, so a subject id never reaches Redis.
/// <para>
/// Without the key (a deployment from before the bootstrap writes it) the process uses a random key of its own and
/// warns: the audit then holds no argument hash that another process or a restart can reproduce, and nothing is leaked.
/// </para>
/// </summary>
public sealed partial class ToolAuditHmac
{
    public const string ConfigurationKey = "Security:ToolAuditKey";
    public const int MinKeyLength = 32;

    private readonly byte[] _key;

    public ToolAuditHmac(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length < MinKeyLength)
        {
            throw new ArgumentException($"The tool audit key must have at least {MinKeyLength} bytes.", nameof(key));
        }

        _key = key;
    }

    /// <summary>Whether the key is the process's own random one (no <c>Security:ToolAuditKey</c>).</summary>
    public bool IsEphemeral { get; private init; }

    /// <summary>The key from <c>Security:ToolAuditKey</c>; a random one with a warning when it is absent; refused when too short.</summary>
    public static ToolAuditHmac FromConfiguration(IConfiguration configuration, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var value = configuration[ConfigurationKey];
        if (string.IsNullOrEmpty(value))
        {
            LogEphemeralKey(logger);
            return new ToolAuditHmac(RandomNumberGenerator.GetBytes(32)) { IsEphemeral = true };
        }

        return value.Length >= MinKeyLength
            ? new ToolAuditHmac(Encoding.UTF8.GetBytes(value))
            : throw new InvalidOperationException($"{ConfigurationKey} must have at least {MinKeyLength} characters.");
    }

    /// <summary>
    /// <c>ArgumentsHmac</c>: HMAC-SHA-256 of the canonical JSON of <paramref name="arguments"/>. Never throws: arguments the
    /// canonical form refuses (not I-JSON: a duplicate member, a number out of range, a lone surrogate; the model writes
    /// them) are hashed as their raw UTF-8 text behind a prefix of their own, so the audit row is written either way.
    /// </summary>
    public byte[] Arguments(JsonElement arguments)
    {
        if (arguments.ValueKind == JsonValueKind.Undefined)
        {
            return HMACSHA256.HashData(_key, Array.Empty<byte>());
        }

        try
        {
            return HMACSHA256.HashData(_key, CanonicalJson.Serialize(arguments));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes("raw\n" + arguments.GetRawText()));
        }
    }

    /// <summary>The subject's part of a rate-limit key: 32 hex characters of HMAC-SHA-256 over client and subject.</summary>
    public string Subject(Guid clientId, string subjectId)
    {
        ArgumentNullException.ThrowIfNull(subjectId);
        var mac = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"rl\n{clientId:N}\n{subjectId}"));
        return Convert.ToHexStringLower(mac.AsSpan(0, 16));
    }

    [LoggerMessage(LogLevel.Warning,
        "Security:ToolAuditKey is not set: this process hashes tool-call arguments with a random key of its own, so the audit's ArgumentsHmac cannot be matched across processes or restarts")]
    private static partial void LogEphemeralKey(ILogger logger);
}
