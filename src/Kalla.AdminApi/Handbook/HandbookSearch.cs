using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Access;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Domain.Retrieval;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Gateway;
using Kalla.Infrastructure.Persistence;
using Kalla.AdminApi.AdminAssistant;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Handbook;

/// <summary>
/// One section the handbook search found (admin design §19.3): the page's <see cref="Title"/>, its bundle path (<see cref="Page"/>,
/// <c>pages/assistants.md</c>), the section's heading (<see cref="Section"/>), its Help address (<see cref="Route"/>,
/// <c>/help/pages/assistants#…</c>), its text cut at <see cref="HandbookSearch.MaxText"/> characters, the least policy that sees or
/// does what the page describes (<see cref="Policy"/>, from its front matter; null when the file names none) and the handbook's
/// <see cref="Version"/> (the bundle manifest's; null without a bundle).
/// </summary>
public sealed record HandbookSearchHit(string Title, string Page, string Section, string Route, string Text, string? Policy, string? Version);

/// <summary>
/// A handbook search's result: at most the asked number of <see cref="Hits"/> in rank order; <see cref="Missed"/> when there is none or
/// the best is under the not-found threshold (the coverage signal is <c>low</c>, knowledge design §7); and what the search's gateway calls
/// cost (<see cref="CostUsd"/>: the gateway's cost, else the estimate from the model list's prices, <see cref="CostEstimated"/>; null when
/// a call had neither; 0 when no call was made, the query's vector coming from the cache).
/// </summary>
public sealed record HandbookSearchResult(IReadOnlyList<HandbookSearchHit> Hits, bool Missed, decimal? CostUsd, bool CostEstimated);

/// <summary>Whether the handbook search can run (admin design §19.3), and when not, why: what the assistant's frame says.</summary>
public enum HandbookAvailability
{
    /// <summary>The search runs.</summary>
    Available,

    /// <summary><c>Settings.AdminAssistant.Handbook</c> is off.</summary>
    Off,

    /// <summary>The setting is on, but the handbook's knowledge base is missing or has no embedding profile that is not retired.</summary>
    NoProfile,

    /// <summary>The setting is on and the profile is there, but the handbook has no live content yet.</summary>
    NoContent,
}

/// <summary>
/// The handbook search (admin design §19.3, §19.4): a query through <see cref="AdminRetrieval"/>'s core, fixed to the handbook's
/// built-in knowledge base (<see cref="HandbookKnowledgeBase"/>), hybrid, the sections it finds with their chunk metadata. Shared by the
/// admin assistant's <c>search_handbook</c> and Help's search box, so it knows neither: the caller decides who may search (the handbook is
/// <c>public</c> documentation, every role's) and what is counted. It stores, logs and traces nothing of the query or the results.
/// </summary>
public sealed class HandbookSearch(RagDbContext db, AdminRetrieval retrieval, IConfiguration configuration)
{
    /// <summary>The sections a search returns without a limit.</summary>
    public const int DefaultLimit = 5;

    /// <summary>The most sections a search returns.</summary>
    public const int MaxLimit = 10;

    /// <summary>The most characters of a section's text; a longer one ends in <see cref="CutMarker"/> within them.</summary>
    public const int MaxText = 2_000;

    /// <summary>The end of a cut text.</summary>
    public const string CutMarker = "…";

    /// <summary>The separator of a chunk's heading path (the worker's <c>ChunkText.PathSeparator</c>).</summary>
    private const string HeadingSeparator = " › ";

    /// <summary>
    /// Whether the search can run: <c>Settings.AdminAssistant.Handbook</c> is on, the handbook's knowledge base exists with an embedding
    /// profile that is not retired, and it has live content (a live document of its source).
    /// </summary>
    public async Task<bool> IsAvailableAsync(CancellationToken ct) => await AvailabilityAsync(ct) == HandbookAvailability.Available;

    /// <summary>
    /// <see cref="IsAvailableAsync"/> with the reason when the search can't run: the setting off, no embedding profile (or no knowledge
    /// base), or no live content, checked in that order.
    /// </summary>
    public async Task<HandbookAvailability> AvailabilityAsync(CancellationToken ct)
    {
        if (!AdminAssistantConfig.Parse(await db.Settings.AsNoTracking().Select(s => s.AdminAssistant).SingleOrDefaultAsync(ct)).Handbook)
        {
            return HandbookAvailability.Off;
        }

        var profile = await db.Collections.AsNoTracking().Where(c => c.Id == HandbookKnowledgeBase.Id && c.DeletedAt == null)
            .Select(c => (Guid?)c.EmbeddingProfileId).SingleOrDefaultAsync(ct);
        if (profile is not { } id || !await db.EmbeddingProfiles.AsNoTracking().AnyAsync(p => p.Id == id && p.State != EmbeddingProfileStates.Retired, ct))
        {
            return HandbookAvailability.NoProfile;
        }

        return await db.Documents.AsNoTracking().AnyAsync(d => d.SourceId == HandbookKnowledgeBase.SourceId && d.DeletedAt == null && d.LiveChunkSetId != null, ct)
            ? HandbookAvailability.Available : HandbookAvailability.NoContent;
    }

    /// <summary>
    /// The best sections for <paramref name="query"/>, at most <paramref name="limit"/> (clamped to 1..<see cref="MaxLimit"/>). The caller
    /// has checked <see cref="IsAvailableAsync"/>; without the knowledge base it is the route's <c>not_found</c>, and the core's faults
    /// pass through (<see cref="AdminRetrieval.SearchAsync"/>).
    /// </summary>
    public async Task<HandbookSearchResult> SearchAsync(string query, int limit, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var collection = await db.Collections.AsNoTracking().SingleOrDefaultAsync(c => c.Id == HandbookKnowledgeBase.Id && c.DeletedAt == null, ct)
            ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
        var run = await retrieval.SearchAsync(db, collection, query, Math.Clamp(limit, 1, MaxLimit), RetrievalMode.Hybrid, ct);
        List<Guid> ids = [.. run.Hits.Select(h => h.Chunk.ChunkId)];
        var metadata = await db.Chunks.AsNoTracking().Where(c => ids.Contains(c.Id)).Select(c => new { c.Id, c.Metadata }).ToDictionaryAsync(c => c.Id, c => c.Metadata, ct);
        var version = (await HandbookSyncBundle.ReadManifestAsync(HandbookSyncBundle.Root(configuration), ct))?.Version;
        List<HandbookSearchHit> hits = [];
        foreach (var hit in run.Hits)
        {
            var page = hit.Document.DisplayName ?? "";
            var title = hit.Document.Title ?? page;
            var (route, policy) = Facts(metadata.GetValueOrDefault(hit.Chunk.ChunkId));
            var section = hit.Chunk.HeadingPath is { Length: > 0 } path ? path.Split(HeadingSeparator)[^1] : title;
            hits.Add(new HandbookSearchHit(title, page, section, route ?? HelpRoute(page), Cut(hit.Chunk.Text), policy, version));
        }

        var (cost, estimated) = await CostAsync(run.Calls, ct);
        return new HandbookSearchResult(hits, hits.Count == 0 || run.Search.Coverage.Status == CoverageStatus.Low, cost, estimated);
    }

    /// <summary>
    /// <paramref name="hits"/> with the sections of <paramref name="tabFile"/> (the open tab's handbook file, <see cref="HandbookPages.TabFile"/>)
    /// first, each group in its rank order, cut to <paramref name="limit"/> (admin design §19.3; #1551): <c>search_handbook</c> searches for
    /// <see cref="MaxLimit"/> sections when the turn has a tab file and calls this after <see cref="SearchAsync"/>. Without a tab file, or
    /// with none of its sections among the hits, the order is the query's. Help's search box has no page context and does not call it.
    /// </summary>
    public static IReadOnlyList<HandbookSearchHit> TabFirst(IReadOnlyList<HandbookSearchHit> hits, string? tabFile, int limit)
    {
        ArgumentNullException.ThrowIfNull(hits);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        IEnumerable<HandbookSearchHit> ordered = tabFile is null ? hits
            : hits.Where(h => string.Equals(h.Page, tabFile, StringComparison.Ordinal)).Concat(hits.Where(h => !string.Equals(h.Page, tabFile, StringComparison.Ordinal)));
        return [.. ordered.Take(limit)];
    }

    /// <summary>A page's Help address without a section: <c>/help/</c> and its bundle path without <c>.md</c>.</summary>
    public static string HelpRoute(string page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return "/help/" + (page.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? page[..^3] : page);
    }

    /// <summary><paramref name="text"/> within <see cref="MaxText"/> characters, a cut one ending in <see cref="CutMarker"/>, never inside a surrogate pair.</summary>
    public static string Cut(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length <= MaxText)
        {
            return text;
        }

        var end = MaxText - CutMarker.Length;
        return text[..(char.IsHighSurrogate(text[end - 1]) ? end - 1 : end)] + CutMarker;
    }

    /// <summary>A handbook chunk's <c>route</c> and <c>policy</c> (chunk metadata, admin design §19.2); nulls when it has none.</summary>
    private static (string? Route, string? Policy) Facts(string? json)
    {
        if (json is null)
        {
            return (null, null);
        }

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        string? Text(string name) => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
        return (Text("route") is { Length: > 0 } route && route.StartsWith("/help/", StringComparison.Ordinal) ? route : null, Text("policy"));
    }

    /// <summary>
    /// The calls' cost: each call's gateway cost, else its estimate at the model list's price (an embedding has no output, so a missing
    /// output price counts 0 there); null when one call has neither.
    /// </summary>
    private async Task<(decimal? CostUsd, bool Estimated)> CostAsync(IReadOnlyList<GatewayCallUsage> calls, CancellationToken ct)
    {
        decimal total = 0;
        var estimated = false;
        foreach (var call in calls)
        {
            if (call.CostUsd is { } paid)
            {
                total += paid;
                continue;
            }

            estimated = true;
            var row = await db.GatewayModels.AsNoTracking().Where(m => m.Name == call.Model)
                .Select(m => new { m.InputPerMillionUsd, m.CachedInputPerMillionUsd, m.OutputPerMillionUsd }).SingleOrDefaultAsync(ct);
            var price = row is null ? null
                : new ModelPricesEntry(row.InputPerMillionUsd, row.CachedInputPerMillionUsd, row.OutputPerMillionUsd ?? (call.OutputTokens == 0 ? 0m : null));
            if (CostEstimate.Calculate(call.InputTokens, call.CachedInputTokens, call.OutputTokens, price) is not { } estimate)
            {
                return (null, true);
            }

            total += estimate;
        }

        return (total, estimated);
    }
}

/// <summary>
/// The handbook page of an admin route (admin design §19.3 "with a page context the frame names the handbook page of that route"), by the
/// rule <c>scripts/handbook/check.py</c> enforces and <c>helpPagePath()</c> in <c>src/admin-ui/src/utils/help.ts</c> follows: the route's
/// name gives <c>pages/&lt;route&gt;.md</c>, or <c>pages/&lt;route&gt;-&lt;tab&gt;.md</c> on a page with tabs. The page context holds the path
/// without its query and the page's <c>tab</c> query value when it has one (§18.2), so the name comes from <see cref="RouteNames"/> (the
/// router's routes, <c>src/admin-ui/src/router</c>): the open tab's file comes first, then every other file of the route. Only files the
/// bundle lists are named.
/// </summary>
public static class HandbookPages
{
    /// <summary>The router's named routes by path, a parameter as <c>*</c>; the routes without a page file (setup, forbidden, not-found, help) are not here.</summary>
    public static IReadOnlyList<(string Path, string Name)> RouteNames { get; } =
    [
        ("/", "overview"), ("/map", "map"), ("/collections", "collections"), ("/collections/*", "collection"), ("/assistants", "assistants"),
        ("/assistants/*", "assistant"), ("/skills", "skills"), ("/skills/*", "skill"), ("/sources/*", "source"), ("/publications/*", "publication"), ("/runs/*", "run"), ("/feedback", "feedback"),
        ("/costs", "costs"), ("/audit", "audit"), ("/organisation", "organisation"), ("/plattform/clients", "platform-clients"),
        ("/plattform/gateway-models", "platform-models"), ("/plattform/settings", "platform-settings"), ("/plattform/settings/*", "platform-settings"),
    ];

    /// <summary>The route name of <paramref name="path"/> (without query and hash, a trailing slash ignored); null for a path without a page file.</summary>
    public static string? RouteName(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var segments = path.Split('?', '#')[0].Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var (pattern, name) in RouteNames)
        {
            var parts = pattern.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == segments.Length && parts.Zip(segments).All(p => p.First == "*" || string.Equals(p.First, p.Second, StringComparison.Ordinal)))
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>
    /// The bundle file of the open tab <paramref name="tab"/> on <paramref name="path"/>'s page, <c>pages/&lt;route&gt;-&lt;tab&gt;.md</c>,
    /// when <paramref name="files"/> (the manifest's paths) lists it; null for no tab, a tab that is not a plain name, or one whose file
    /// the bundle does not list (the value is then ignored, §18.2).
    /// </summary>
    public static string? TabFile(string path, IEnumerable<string> files, string? tab)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (string.IsNullOrEmpty(tab) || !tab.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-') || RouteName(path) is not { } name)
        {
            return null;
        }

        var file = $"pages/{name}-{tab}.md";
        return files.Contains(file, StringComparer.Ordinal) ? file : null;
    }

    /// <summary>
    /// The bundle files of <paramref name="path"/>'s page among <paramref name="files"/> (the manifest's paths): the open tab's file first
    /// (<see cref="TabFile"/>), then <c>pages/&lt;route&gt;.md</c> when listed and every other <c>pages/&lt;route&gt;-&lt;tab&gt;.md</c>,
    /// sorted; none for a path without a page file.
    /// </summary>
    public static IReadOnlyList<string> Of(string path, IEnumerable<string> files, string? tab = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (RouteName(path) is not { } name)
        {
            return [];
        }

        var listed = files.ToHashSet(StringComparer.Ordinal);
        var first = TabFile(path, listed, tab);
        var page = $"pages/{name}.md";
        IEnumerable<string> rest = listed.Contains(page) ? [page] : [];
        rest = rest.Concat(listed.Where(f => f.StartsWith($"pages/{name}-", StringComparison.Ordinal) && f.EndsWith(".md", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        return first is null ? [.. rest] : [first, .. rest.Where(f => f != first)];
    }
}
