using System.Text;
using Kalla.Answering.Chat;
using Kalla.Domain.Retrieval;

namespace Kalla.Answering.Agent;

/// <summary>
/// The run-wide source numbers of an agent run (tools design §6.8): the prefetch's documents keep their numbers 1..k (chat
/// design §7.2), and each later <c>search_knowledge</c> result reuses the number of a document already seen and gives a new
/// document the next one, in order of the document's best rank. Every chunk shown is kept with a run-wide rank (after the
/// prefetch's), so the final answer's markers map to <see cref="Sources"/> exactly as a RAG answer's do, and the turn's sources
/// (<see cref="Merged"/>) hold every document seen. Not thread-safe: the loop adds results in the model's call order.
/// </summary>
public sealed class RunSources
{
    private readonly List<PromptSource> _sources;
    private readonly Dictionary<Guid, int> _numbers = [];
    private readonly Dictionary<Guid, RetrievedChunk> _chunks = [];
    private readonly List<RetrievedChunk> _added = [];
    private readonly string _note;
    private readonly string _degradedLine;
    private int _nextRank;

    /// <param name="prefetched">The prefetch's numbered sources (empty: none).</param>
    /// <param name="prefetch">The prefetch's retrieval, null when none ran.</param>
    /// <param name="note">The <c>&lt;sources&gt;</c> note (chat design §7.2: the editable label and the locked data note).</param>
    /// <param name="degradedLine">The line a degraded result starts with (chat design §10.2).</param>
    public RunSources(IReadOnlyList<PromptSource> prefetched, RetrievalResult? prefetch, string note, string degradedLine)
    {
        ArgumentNullException.ThrowIfNull(prefetched);
        _sources = [.. prefetched];
        foreach (var source in prefetched)
        {
            _numbers.TryAdd(source.Citation.Id, source.Number);
            foreach (var chunk in source.Chunks)
            {
                _numbers.TryAdd(chunk.DocumentId, source.Number);
                _chunks.TryAdd(chunk.ChunkId, chunk);
            }
        }

        Prefetch = prefetch;
        _nextRank = Math.Max(prefetch?.Results.Select(r => r.Rank).DefaultIfEmpty(0).Max() ?? 0, prefetched.SelectMany(s => s.Chunks).Select(c => c.Rank).DefaultIfEmpty(0).Max()) + 1;
        _note = note;
        _degradedLine = degradedLine;
    }

    /// <summary>The prefetch's retrieval (null: none ran).</summary>
    public RetrievalResult? Prefetch { get; }

    /// <summary>Every numbered document so far, by number.</summary>
    public IReadOnlyList<PromptSource> Sources
    {
        get
        {
            // A streamed answer reads the sources while the loop may add to them (tools design §6.7, §6.8).
            lock (_sources)
            {
                return [.. _sources.OrderBy(s => s.Number)];
            }
        }
    }

    /// <summary>How many documents are numbered so far.</summary>
    public int Count
    {
        get
        {
            lock (_sources)
            {
                return _sources.Count;
            }
        }
    }

    /// <summary>
    /// The block for one result: its documents in best-rank order with their run-wide numbers, whole documents while they fit in
    /// <paramref name="maxChars"/> (the first cut if it alone is too long), the degraded line first when the search was degraded.
    /// Only the documents shown are numbered and kept.
    /// </summary>
    public string Add(RetrievalResult result, int maxChars)
    {
        ArgumentNullException.ThrowIfNull(result);
        lock (_sources)
        {
            return AddLocked(result, maxChars);
        }
    }

    private string AddLocked(RetrievalResult result, int maxChars)
    {
        var sections = result.Sections.ToDictionary(s => s.Id);
        var text = new StringBuilder();
        var shown = 0;
        foreach (var document in result.Results.OrderBy(r => r.Rank).GroupBy(r => r.DocumentId))
        {
            var number = _numbers.TryGetValue(document.Key, out var known) ? known : _sources.Count == 0 ? 1 : _sources.Max(s => s.Number) + 1;
            var original = document.OrderBy(r => r.Rank).ToList();
            var block = PromptBuilder.SourceBlock(number, original, sections);
            if (text.Length + block.Length > maxChars)
            {
                if (shown > 0)
                {
                    continue;
                }

                block = block[..Math.Max(0, maxChars - 12)] + "\n</source>\n";
            }

            text.Append(block);
            shown++;
            var chunks = original.Select(Keep).ToList();
            if (known == 0)
            {
                _numbers[document.Key] = number;
                _sources.Add(new PromptSource(number, chunks[0].Citation, chunks));
            }
            else
            {
                var index = _sources.FindIndex(s => s.Number == number);
                var existing = _sources[index];
                _sources[index] = existing with { Chunks = [.. existing.Chunks, .. chunks.Where(c => existing.Chunks.All(e => e.ChunkId != c.ChunkId))] };
            }
        }

        var head = result.Coverage.Status == CoverageStatus.Unknown ? _degradedLine + "\n" : "";
        if (shown == 0)
        {
            return head + "Inga träffar i kunskapsbanken för den sökningen.";
        }

        return head + "<sources note=\"" + PromptBuilder.Attribute(_note, 1200) + "\">\n" + text + "</sources>";
    }

    /// <summary>
    /// The turn's retrieval for the sources it records and the cited counts (chat design §12.1, tools design §6.8): the
    /// prefetch's results and every chunk a later search showed, at its run-wide rank. The prefetch's coverage and the rest of
    /// it stay; without a prefetch, the first later search's.
    /// </summary>
    public RetrievalResult? Merged(RetrievalResult? fallback = null)
    {
        var basis = Prefetch ?? fallback;
        if (basis is null && _added.Count == 0)
        {
            return null;
        }

        basis ??= new RetrievalResult([], [], new Coverage(CoverageStatus.Ok, null, null, null, null), null, 0, new RetrievalTimings(0, 0, 0, 0, 0, 0));
        return basis with { Results = [.. basis.Results, .. _added] };
    }

    /// <summary>The chunk at its run-wide rank: one seen before keeps its first rank.</summary>
    private RetrievedChunk Keep(RetrievedChunk chunk)
    {
        if (_chunks.TryGetValue(chunk.ChunkId, out var seen))
        {
            return seen;
        }

        var ranked = chunk with { Rank = _nextRank++ };
        _chunks[chunk.ChunkId] = ranked;
        _added.Add(ranked);
        return ranked;
    }
}
