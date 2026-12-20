using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Infrastructure.Persistence;
using Kalla.AdminApi.Handbook;

namespace Kalla.AdminApi.AdminAssistant;

/// <summary>
/// <c>search_handbook</c>, the thirteenth read tool (admin design §19.3): <see cref="HandbookSearch"/> on the retrieval test's core, fixed to
/// the handbook. The one tool whose policy is not its route's: the retrieval test is <c>EditOrEditPipelines</c> because it searches any
/// knowledge base, unpublished ones too; this tool reads one <c>public</c> knowledge base of documentation, so every role's <c>Read</c>.
/// Listed only while the search is available (<see cref="HandbookSearch.IsAvailableAsync"/>). Its embedding call's cost counts against
/// the turn (<see cref="AdminToolResult.Cost"/>), and each search is counted (<see cref="HandbookSearchCounts"/>) and nothing else kept.
/// With the page context's tab file (<see cref="AdminToolCall.HandbookTab"/>) that file's sections come first (§18.2, §19.3).
/// </summary>
public sealed partial class AdminToolRegistry
{
    /// <summary>The handbook tool's name.</summary>
    public const string SearchHandbook = "search_handbook";

    // A property, not a field: Tools (in AdminTools.cs) is initialised first, and partial files have no order.
    private static string HandbookSchema => string.Create(CultureInfo.InvariantCulture, $$"""
        {
          "type": "object",
          "properties": {
            "query": { "type": "string", "minLength": 1, "maxLength": 1000, "description": "The question or the words to look for, in the user's words; a Swedish question works too." },
            "limit": { "type": "integer", "minimum": 1, "maximum": {{HandbookSearch.MaxLimit}}, "description": "The most sections ({{HandbookSearch.DefaultLimit}} when left out, {{HandbookSearch.MaxLimit}} at most)." }
          },
          "required": ["query"],
          "additionalProperties": false
        }
        """);

    private static AdminTool HandbookTool() => AdminTool.Of(SearchHandbook,
        "Searches Källa's handbook, the platform's own documentation of every admin page, setting, error code, role and word. Use it for how the platform works, what a setting, field, message or word means and how to do something; not for what is true of this deployment (the other tools read that). Each section has its page's `title`, its file (`page`), its heading (`section`), `route` (the section's Help page, to link to), its `text` (cut at 2,000 characters), `policy` (the least policy that sees or can do what it describes, to compare with the user's) and the handbook's `version`. `found` false: the search was weak (nothing matched, or what matched covers the question only in part); say you are not sure, and don't fill the gap from general knowledge.",
        HandbookSchema, SearchHandbookAsync, (services, ct) => services.GetRequiredService<HandbookSearch>().IsAvailableAsync(ct));

    // The policy is Read, not the mirrored route's EditOrEditPipelines (§19.3; the policy test names this exception and no other).
    [AdminTool(AdminPolicies.Read, "TestRetrieval")]
    private static async Task<AdminToolResult> SearchHandbookAsync(AdminToolCall call, CancellationToken ct)
    {
        // §19.3 (#1551): with the open tab's handbook file, one search for the most sections, that file's first, cut to `limit`.
        var limit = call.Number("limit") ?? HandbookSearch.DefaultLimit;
        var tab = call.HandbookTab;
        var result = await call.Service<HandbookSearch>().SearchAsync(call.Text("query")!, tab is null ? limit : HandbookSearch.MaxLimit, ct);
        var hits = HandbookSearch.TabFirst(result.Hits, tab, limit);
        await call.Service<HandbookSearchCounts>().AddAsync(!result.Missed, ct);
        return new AdminToolResult(call.Content(new HandbookSearchContent(!result.Missed, hits)), Classification.Public,
            [.. hits.DistinctBy(h => h.Route, StringComparer.Ordinal).Select(h => new AdminToolLink(h.Title == h.Section ? h.Title : $"{h.Title}: {h.Section}", h.Route))])
        {
            Cost = new AdminToolCost(result.CostUsd, result.CostEstimated),
        };
    }
}

/// <summary>
/// <c>search_handbook</c>'s content: whether the handbook had something (<see cref="Found"/>) and the sections, the open tab's file's
/// first when the turn has one (<see cref="HandbookSearch.TabFirst"/>).
/// </summary>
public sealed record HandbookSearchContent(bool Found, IReadOnlyList<HandbookSearchHit> Items);

/// <summary>
/// What is kept of an assistant's handbook search (admin design §19.3; user, 2026-12-02: counts only): the metric
/// <c>rag.admin.assistant.handbook_searches{outcome}</c> and one added to the Europe/Stockholm day's row of
/// <c>config."HandbookSearchDays"</c>, <c>Found</c> or <c>Missed</c>. No query, no page, no user and no result, anywhere.
/// </summary>
public sealed partial class HandbookSearchCounts(RagDbContext db, AdminAssistantMetrics metrics, TimeProvider time, ILogger<HandbookSearchCounts> logger)
{
    /// <summary>Counts one search: <paramref name="found"/>, else missed. A failed write is logged by its type and does not fail the search.</summary>
    public async Task AddAsync(bool found, CancellationToken ct)
    {
        metrics.HandbookSearch(found);
        var day = StockholmTime.DayOf(time.GetUtcNow());
        var (addFound, addMissed) = found ? (1, 0) : (0, 1);
        try
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO config."HandbookSearchDays" AS d ("Day", "Found", "Missed") VALUES ({day}, {addFound}, {addMissed})
                ON CONFLICT ("Day") DO UPDATE SET "Found" = d."Found" + excluded."Found", "Missed" = d."Missed" + excluded."Missed"
                """, ct);
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            LogNotCounted(logger, ex.GetType().Name);
        }
    }

    [LoggerMessage(LogLevel.Warning, "A handbook search was not counted ({ExceptionType})")]
    private static partial void LogNotCounted(ILogger logger, string exceptionType);
}
