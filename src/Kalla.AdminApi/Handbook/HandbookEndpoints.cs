using System.Text.Json;
using Kalla.Domain.Admin;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Handbook;

/// <summary>
/// The handbook's bundle as Help serves it (admin design §19.4), read through the one reader the sync uses too
/// (<see cref="HandbookSyncBundle"/>: the folder under <c>Handbook:Path</c>, the manifest, which paths stay inside the folder).
/// Read once, on first use: the bundle is part of the image and does not change while the process runs. Only the files the
/// manifest lists, of a type Help shows, that are in the folder, are ever served; a deployment without the bundle has none,
/// and Help says so.
/// </summary>
public sealed partial class HandbookBundle(IConfiguration configuration, ILogger<HandbookBundle> logger)
{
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

    private readonly Lazy<Task<HandbookContents?>> _contents = new(() => LoadAsync(configuration, logger), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The bundle's version and files; null when there is no bundle or its manifest cannot be read.</summary>
    public Task<HandbookContents?> ContentsAsync() => _contents.Value;

    /// <summary>The full path and content type of a listed file that exists; null for any other path.</summary>
    public async Task<(string FullPath, string ContentType)?> FindAsync(string path)
    {
        if (await ContentsAsync() is not { } contents || !contents.ByPath.TryGetValue(path, out var file) ||
            HandbookSyncBundle.Resolve(contents.Root, file.Path) is not { } full)
        {
            return null;
        }

        // A listed path was checked when the manifest was read; this is the second fence, and a link is never followed out.
        var info = new FileInfo(full);
        return info.Exists && info.LinkTarget is null ? (full, ContentTypes[Path.GetExtension(full)]) : null;
    }

    private static async Task<HandbookContents?> LoadAsync(IConfiguration configuration, ILogger logger)
    {
        var root = HandbookSyncBundle.Root(configuration);
        HandbookManifest? manifest;
        try
        {
            manifest = await HandbookSyncBundle.ReadManifestAsync(root, CancellationToken.None);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            LogUnreadable(logger, root, e.Message);
            return null;
        }

        if (manifest is null)
        {
            LogNoBundle(logger, root);
            return null;
        }

        var files = new List<HandbookFile>();
        foreach (var entry in manifest.Files)
        {
            if (entry.Path is not { } path || !ContentTypes.ContainsKey(Path.GetExtension(path)) || HandbookSyncBundle.Resolve(root, path) is not { } full)
            {
                LogEntryRefused(logger, entry.Path ?? "");
                continue;
            }

            // A listed file that is not there is left out.
            if (!File.Exists(full))
            {
                LogEntryMissing(logger, path);
                continue;
            }

            files.Add(new HandbookFile(path, entry.Source ?? path, path.EndsWith(".md", StringComparison.Ordinal) ? Title(full) : null));
        }

        return new HandbookContents(root, manifest.Version, files);
    }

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

    [LoggerMessage(Level = LogLevel.Information, Message = "No handbook bundle at {Root}; Help says it is not available in this deployment")]
    private static partial void LogNoBundle(ILogger logger, string root);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The handbook's manifest in {Root} cannot be read ({Reason}); Help says it is not available")]
    private static partial void LogUnreadable(ILogger logger, string root, string reason);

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

/// <summary>
/// What Help reads first: whether the deployment has the handbook, its version and its files, and whether Help's search box can
/// search (<see cref="HandbookSearch.IsAvailableAsync"/>: the setting on, the knowledge base with a profile and live content).
/// </summary>
public sealed record HandbookIndex(bool Available, string? Version, IReadOnlyList<HandbookFile> Files, bool Search);

/// <summary><c>POST /api/handbook/search</c>'s body: the words to look for (1 to <see cref="HandbookEndpoints.MaxQuery"/> characters) and the most sections.</summary>
public sealed record HandbookSearchRequest(string? Q, int? Limit);

/// <summary>One section Help's search found: its page's title, the section's heading, its Help address and its text (cut as the search cuts it).</summary>
public sealed record HelpSearchHit(string Title, string Section, string Route, string Text);

/// <summary>Help's search result: <see cref="Found"/> false when there is nothing, or nothing above the not-found threshold.</summary>
public sealed record HelpSearchResult(bool Found, IReadOnlyList<HelpSearchHit> Hits);

/// <summary>
/// <c>GET /api/handbook</c> and <c>GET /api/handbook/files/{path}</c> (admin design §19.4): the bundle's index and its
/// files, read-only, to every signed-in role (<c>Read</c>: it is documentation, not data). Endpoints rather than a static
/// file provider over the directory, because only the files the manifest lists may be served, behind the session and the
/// <c>/api</c> group's rate limit and <c>no-store</c>; a static provider would serve whatever lies in the directory, and
/// before authorization. Without a bundle the index says <c>available: false</c> (Help shows that it is not available),
/// and every file is 404.
/// <para>
/// <c>POST /api/handbook/search</c> is Help's search box: <see cref="HandbookSearch"/>, the same retrieval as <c>search_handbook</c>
/// without a model, <c>Read</c>. A POST with the words in the body, not a GET with them in the address, so a query reaches no access
/// log, proxy log, trace or browser history (admin design §18.8, §19.3: nothing of a query is kept). A search here is not counted
/// (the counts are the assistant's tool's). 404 <c>not_found</c> while the search is not available.
/// </para>
/// </summary>
public static class HandbookEndpoints
{
    /// <summary>The most characters of Help's query.</summary>
    public const int MaxQuery = 200;

    public static RouteGroupBuilder MapHandbook(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var handbook = api.MapGroup("/handbook").WithTags("Handbook");

        handbook.MapGet("", async (HandbookBundle bundle, HandbookSearch search, CancellationToken ct) => await bundle.ContentsAsync() is { } contents
                ? new HandbookIndex(true, contents.Version, contents.Files, await search.IsAvailableAsync(ct))
                : new HandbookIndex(false, null, [], false))
            .RequireAuthorization(AdminPolicies.Read).WithName("GetHandbook").WithSummary("The handbook's version and files, or that this deployment has none");

        handbook.MapPost("/search", async (HandbookSearchRequest request, HandbookSearch search, CancellationToken ct) =>
            {
                var query = request.Q?.Trim() ?? "";
                if (query.Length is 0 or > MaxQuery)
                {
                    throw AdminFaults.Field("q", AdminErrorCodes.InvalidValue);
                }

                if (request.Limit is < 1 or > HandbookSearch.MaxLimit)
                {
                    throw AdminFaults.Field("limit", AdminErrorCodes.InvalidValue);
                }

                if (!await search.IsAvailableAsync(ct))
                {
                    throw AdminFaults.Of(AdminErrorCodes.NotFound);
                }

                var result = await search.SearchAsync(query, request.Limit ?? HandbookSearch.DefaultLimit, ct);
                return new HelpSearchResult(!result.Missed, [.. result.Hits.Select(h => new HelpSearchHit(h.Title, h.Section, h.Route, h.Text))]);
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("SearchHandbook").WithSummary("Help's search: the handbook's best sections for some words");

        handbook.MapGet("/files/{**path}", async (string path, HandbookBundle bundle, HttpContext http) =>
            {
                if (await bundle.FindAsync(path) is not { } file)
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
