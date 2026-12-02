using System.Text.Json;
using System.Text.RegularExpressions;
using Kalla.Domain.Admin;

namespace Kalla.AdminApi;

/// <summary>
/// The handbook's bundle as the admin image carries it (admin design §19.1, §19.4): <c>handbook/</c> beside the binaries,
/// with <c>manifest.json</c> (<c>{ version, files[] { path, source, sha256 } }</c>, written by
/// <c>scripts/handbook/generate.py --bundle</c>). The directory is the deployment knob <see cref="PathKey"/>, by default
/// <see cref="DefaultPath"/>; the handbook's sync reads the same key. Read once, on first use: the bundle is part of the
/// image and does not change while the process runs. Only the files the manifest lists are ever served, each at a path
/// that stays inside the directory; a deployment without the bundle (a development host, a test host) has none, and Help
/// says so.
/// </summary>
public sealed partial class HandbookBundle(IConfiguration configuration, ILogger<HandbookBundle> logger)
{
    /// <summary>The bundle's directory (<c>Section:Key</c>, a deployment knob).</summary>
    public const string PathKey = "Handbook:Path";

    /// <summary>The image's bundle, beside the binaries (Kalla.AdminApi.csproj copies it there at publish).</summary>
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "handbook");

    /// <summary>The file types Help shows: its pages and the images they show.</summary>
    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.Ordinal)
    {
        [".md"] = "text/markdown; charset=utf-8",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".svg"] = "image/svg+xml",
    };

    private readonly Lazy<HandbookContents?> _contents = new(() => Load(configuration, logger), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The bundle's version and files; null when there is no bundle or its manifest cannot be read.</summary>
    public HandbookContents? Contents => _contents.Value;

    /// <summary>The full path and content type of a listed file that exists; null for any other path.</summary>
    public (string FullPath, string ContentType)? Find(string path)
    {
        if (Contents is not { } contents || !contents.ByPath.TryGetValue(path, out var file))
        {
            return null;
        }

        var full = Path.GetFullPath(Path.Combine(contents.Root, file.Path));
        var info = new FileInfo(full);
        // A listed path was checked when the manifest was read; this is the second fence, and a link is never followed out.
        return Inside(contents.Root, full) && info.Exists && info.LinkTarget is null ? (full, ContentTypes[Path.GetExtension(full)]) : null;
    }

    private static HandbookContents? Load(IConfiguration configuration, ILogger logger)
    {
        var configured = configuration[PathKey];
        var root = Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? DefaultPath : configured);
        var manifest = Path.Combine(root, "manifest.json");
        if (!File.Exists(manifest))
        {
            LogNoBundle(logger, root);
            return null;
        }

        try
        {
            var read = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(manifest), JsonSerializerOptions.Web);
            if (read is not { Version: { Length: > 0 } version, Files: { } entries })
            {
                LogUnreadable(logger, manifest, "no version or files");
                return null;
            }

            var files = new List<HandbookFile>();
            foreach (var entry in entries)
            {
                if (entry.Path is not { } path || !Listable(root, path))
                {
                    LogEntryRefused(logger, entry.Path ?? "");
                    continue;
                }

                // A listed file that is not there (the repository's handbook/ as a development bundle has no operations/) is left out.
                if (!File.Exists(Path.Combine(root, path)))
                {
                    LogEntryMissing(logger, path);
                    continue;
                }

                files.Add(new HandbookFile(path, entry.Source ?? path, path.EndsWith(".md", StringComparison.Ordinal) ? Title(Path.Combine(root, path)) : null));
            }

            return new HandbookContents(root, version, files);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            LogUnreadable(logger, manifest, e.Message);
            return null;
        }
    }

    /// <summary>A relative path of plain segments, of a type Help shows, that resolves inside the bundle.</summary>
    private static bool Listable(string root, string path) =>
        SafePath().IsMatch(path) && path.Split('/').All(s => s is not ("." or "..")) && ContentTypes.ContainsKey(Path.GetExtension(path)) &&
        Inside(root, Path.GetFullPath(Path.Combine(root, path)));

    private static bool Inside(string root, string full) =>
        full.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>A page's title for Help's contents: its front matter's <c>title</c>, else its first <c>#</c> heading.</summary>
    private static string? Title(string file)
    {
        var lines = File.ReadLines(file).Take(200).ToList();
        var start = 0;
        if (lines.FirstOrDefault() == "---")
        {
            var end = lines.IndexOf("---", 1);
            var title = lines.Skip(1).Take(Math.Max(0, end - 1)).FirstOrDefault(l => l.StartsWith("title: ", StringComparison.Ordinal));
            if (title is not null)
            {
                var value = title["title: ".Length..].Trim();
                return value.Length >= 2 && value[0] == '"' && value[^1] == '"' ? value[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal) : value;
            }

            start = end + 1;
        }

        var fence = false;
        foreach (var line in lines.Skip(start))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                fence = !fence;
            }
            else if (!fence && line.StartsWith("# ", StringComparison.Ordinal))
            {
                return line[2..].Trim().TrimEnd('#').Trim();
            }
        }

        return null;
    }

    [GeneratedRegex("^[A-Za-z0-9_-][A-Za-z0-9._-]*(/[A-Za-z0-9_-][A-Za-z0-9._-]*)*$")]
    private static partial Regex SafePath();

    private sealed record Manifest(string? Version, List<ManifestEntry>? Files);

    private sealed record ManifestEntry(string? Path, string? Source);

    [LoggerMessage(Level = LogLevel.Information, Message = "No handbook bundle at {Root}; Help says it is not available in this deployment")]
    private static partial void LogNoBundle(ILogger logger, string root);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The handbook's manifest {Manifest} cannot be read ({Reason}); Help says it is not available")]
    private static partial void LogUnreadable(ILogger logger, string manifest, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The handbook's manifest lists {Path}, which is not a file Help serves; it is left out")]
    private static partial void LogEntryRefused(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The handbook's manifest lists {Path}, which is not in the bundle; it is left out")]
    private static partial void LogEntryMissing(ILogger logger, string path);
}

/// <summary>A readable bundle: its directory, its version and its listed files by path.</summary>
public sealed class HandbookContents(string root, string version, IReadOnlyList<HandbookFile> files)
{
    public string Root { get; } = root;

    public string Version { get; } = version;

    public IReadOnlyList<HandbookFile> Files { get; } = files;

    public IReadOnlyDictionary<string, HandbookFile> ByPath { get; } = files.GroupBy(f => f.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
}

/// <summary>A file of the bundle: its path there, its path in the repository (links between pages are written to it), a page's title.</summary>
public sealed record HandbookFile(string Path, string Source, string? Title);

/// <summary>What Help reads first: whether the deployment has the handbook, its version and its files.</summary>
public sealed record HandbookIndex(bool Available, string? Version, IReadOnlyList<HandbookFile> Files);

/// <summary>
/// <c>GET /api/handbook</c> and <c>GET /api/handbook/files/{path}</c> (admin design §19.4): the bundle's index and its
/// files, read-only, to every signed-in role (<c>Read</c>: it is documentation, not data). Endpoints rather than a static
/// file provider over the directory, because only the files the manifest lists may be served, behind the session and the
/// <c>/api</c> group's rate limit and <c>no-store</c>; a static provider would serve whatever lies in the directory, and
/// before authorization. Without a bundle the index says <c>available: false</c> (Help shows that it is not available),
/// and every file is 404.
/// </summary>
public static class HandbookEndpoints
{
    public static RouteGroupBuilder MapHandbook(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var handbook = api.MapGroup("/handbook").WithTags("Handbook");

        handbook.MapGet("", (HandbookBundle bundle) => bundle.Contents is { } contents
                ? new HandbookIndex(true, contents.Version, contents.Files)
                : new HandbookIndex(false, null, []))
            .RequireAuthorization(AdminPolicies.Read).WithName("GetHandbook").WithSummary("The handbook's version and files, or that this deployment has none");

        handbook.MapGet("/files/{**path}", (string path, HandbookBundle bundle, HttpContext http) =>
            {
                if (bundle.Find(path) is not { } file)
                {
                    throw AdminFaults.Of(AdminErrorCodes.NotFound);
                }

                // Opened directly, an SVG would be a document on this origin: no scripts, no requests, sandboxed.
                http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; img-src data:; style-src 'unsafe-inline'; sandbox";
                return TypedResults.PhysicalFile(file.FullPath, file.ContentType);
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("GetHandbookFile").WithSummary("One file the handbook's manifest lists: a page or an image");

        return api;
    }
}
