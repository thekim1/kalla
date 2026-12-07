using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Persistence;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Handbook;

/// <summary>
/// A mutating route that may act on the built-in handbook's knowledge base (<see cref="HandbookGuard"/>): it reads the knowledge base
/// and changes neither it nor its source. Every such route is named in <c>HandbookGuardTests</c>' allow-list, so a new one is added on
/// purpose.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class AllowsBuiltInHandbookAttribute : Attribute;

/// <summary>
/// The read-only guard of the built-in handbook (admin design §19.1): every POST, PUT, PATCH and DELETE under <c>/api</c> whose route
/// names the handbook's knowledge base or its source (any route value), or one of its source's documents or runs, is refused before
/// the endpoint runs: <c>collection_built_in</c> for a platform admin, 404 for anyone else (the knowledge base is in no department's
/// scope). One place, so a route that forgets it cannot exist; behind it, <see cref="CollectionEndpoints.Scoped"/> never holds the
/// handbook, so a write that loads its target the usual way finds nothing either. The handbook sync (<see cref="HandbookSync"/>) is
/// no request and writes through its own path. A route that only reads despite its method carries
/// <see cref="AllowsBuiltInHandbookAttribute"/>.
/// </summary>
public sealed class HandbookGuard(RequestDelegate next)
{
    private const string ApiPrefix = "/api/";

    public async Task InvokeAsync(HttpContext context, RagDbContext db)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(db);
        if (context.GetEndpoint() is RouteEndpoint endpoint && Mutating(context.Request.Method)
            && endpoint.RoutePattern.RawText is { } pattern && pattern.StartsWith(ApiPrefix, StringComparison.OrdinalIgnoreCase)
            && endpoint.Metadata.GetMetadata<AllowsBuiltInHandbookAttribute>() is null
            && await TargetsHandbookAsync(context, endpoint.RoutePattern, db))
        {
            throw context.User.IsInRole(RagRoles.PlatformAdmin) ? AdminFaults.Of(AdminErrorCodes.CollectionBuiltIn) : AdminFaults.Of(AdminErrorCodes.NotFound);
        }

        await next(context);
    }

    private static bool Mutating(string method) => HttpMethods.IsPost(method) || HttpMethods.IsPut(method) || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method);

    /// <summary>
    /// Whether a route value is the handbook's collection or source id, or the route is a document's or run's (by its first segment
    /// after <c>/api/</c>) of the handbook's source.
    /// </summary>
    private static async Task<bool> TargetsHandbookAsync(HttpContext context, RoutePattern pattern, RagDbContext db)
    {
        var ids = context.Request.RouteValues.Values.Select(v => Guid.TryParse(v?.ToString(), out var id) ? id : (Guid?)null).OfType<Guid>().ToList();
        if (ids.Any(id => id == HandbookKnowledgeBase.Id || id == HandbookKnowledgeBase.SourceId))
        {
            return true;
        }

        if (pattern.PathSegments.Count < 3 || context.Request.RouteValues["id"] is not { } value || !Guid.TryParse(value.ToString(), out var target))
        {
            return false;
        }

        var resource = string.Concat(pattern.PathSegments[1].Parts.OfType<RoutePatternLiteralPart>().Select(p => p.Content));
        return resource switch
        {
            "documents" => await db.Documents.AsNoTracking().AnyAsync(d => d.Id == target && d.SourceId == HandbookKnowledgeBase.SourceId, context.RequestAborted),
            "runs" => await db.Runs.AsNoTracking().AnyAsync(r => r.Id == target && r.SourceId == HandbookKnowledgeBase.SourceId, context.RequestAborted),
            _ => false,
        };
    }
}
