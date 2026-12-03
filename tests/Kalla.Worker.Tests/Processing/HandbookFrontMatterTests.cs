using System.Text;
using Kalla.Retrieval.Text;
using Kalla.Worker.Processing;
using Kalla.Worker.Processing.Chunking;
using Kalla.Worker.Processing.Clean;
using Kalla.Worker.Processing.Text;

namespace Kalla.Worker.Tests.Processing;

/// <summary>
/// The handbook's Markdown (admin design §19.2, §19.3): front matter is taken off the text, and for a document of the handbook's source
/// it becomes the chunks' topics and metadata (<c>kind</c>, <c>policy</c>, the admin route) with each chunk's Help address, and its
/// <c>also</c> synonyms go into every chunk's keyword text only (§19.2 rule 7).
/// </summary>
public sealed class HandbookFrontMatterTests
{
    private static readonly Chunker Chunker = new(Bgem3TokenCounter.Shared, SwedishDecompounder.Default);

    private const string Page = """
        ---
        title: Knowledge bases
        kind: page
        route: collections
        policy: Read
        topics: [knowledge-bases, sources, "Not A Tag"]
        also: [kunskapsbas, "a: b"]
        generated: false
        ---

        # Knowledge bases

        Intro before the first section, long enough to be kept as a block of its own text.

        ## What it is for

        The list of knowledge bases holds every knowledge base of your department, with its sources, its state and its quality, so you can see at a glance which of them need attention today and which do not. Again, the list of knowledge bases holds every knowledge base of your department, with its sources, its state and its quality, so you can see at a glance which of them need attention today and which do not. A third sentence says the same once more in other words, so this section is long enough to stand alone as a chunk.

        ## Who sees it?

        Everyone with a role sees the list of knowledge bases of their own departments and the ones that are shared with them, and a platform administrator sees every one of them, the built-in handbook too. Everyone with a role sees the list of knowledge bases of their own departments and the ones that are shared with them, and a platform administrator sees every one of them, the built-in handbook too. A third sentence says the same once more in other words, so this section is long enough to stand alone as a chunk.

        ### What it is for

        A repeated heading gets a number after its anchor, as the handbook's checks and Help count them, so each section can be linked by itself without any doubt about which one is meant. A repeated heading gets a number after its anchor, as the handbook's checks and Help count them, so each section can be linked by itself without any doubt about which one is meant. A third sentence says the same once more in other words, so this section is long enough to stand alone as a chunk.
        """;

    [Fact]
    public void Front_matter_is_parsed_and_left_out_of_the_text()
    {
        var (front, body) = FrontMatter.Split(Page.ReplaceLineEndings("\n"));
        front.ShouldNotBeNull();
        (front.Kind, front.Policy, front.Route).ShouldBe(("page", "Read", "collections"));
        front.Topics.ShouldBe(["knowledge-bases", "sources", "Not A Tag"]);
        front.Also.ShouldBe(["kunskapsbas", "a: b"]);
        body.ShouldStartWith("\n# Knowledge bases");

        FrontMatter.Split("# No front matter\n").FrontMatter.ShouldBeNull();
        FrontMatter.Split("---\nnot closed\n").FrontMatter.ShouldBeNull();

        var parsed = PlainTextParser.Parse(Encoding.UTF8.GetBytes(Page.ReplaceLineEndings("\n")), markdown: true);
        (parsed.FrontMatter!.Kind, parsed.FrontMatter.Policy, parsed.FrontMatter.Route).ShouldBe((front.Kind, front.Policy, front.Route));
        parsed.FrontMatter.Topics.ShouldBe(front.Topics);
        parsed.FrontMatter.Also.ShouldBe(front.Also);
        parsed.Title.ShouldBe("Knowledge bases");
        parsed.Blocks.ShouldNotContain(b => b.Text.Contains("policy", StringComparison.Ordinal));
    }

    [Fact]
    public void A_handbook_page_gives_its_chunks_topics_metadata_and_help_addresses()
    {
        var cleaned = Cleaner.Clean(PlainTextParser.Parse(Encoding.UTF8.GetBytes(Page.ReplaceLineEndings("\n")), markdown: true));
        var input = StageInputs.Metadata("text/markdown", cleaned, null, "pages/collections.md", null, null, handbook: true);
        input.HelpPage.ShouldBe("/help/pages/collections");
        var metadata = Metadata.Apply([], input);
        metadata.Tags.ShouldBe(["knowledge-bases", "sources"]);

        var chunks = Chunker.Chunk(cleaned, new ChunkOptions(), metadata).Chunks;
        chunks.ShouldAllBe(c => c.Metadata != null && c.Metadata.Kind == "page" && c.Metadata.Policy == "Read" && c.Metadata.AdminRoute == "collections");
        chunks.Select(c => c.Metadata!.Route).ShouldBe(
            ["/help/pages/collections", "/help/pages/collections#what-it-is-for", "/help/pages/collections#who-sees-it", "/help/pages/collections#what-it-is-for-1"]);
        ChunkMetadata.Parse(chunks[1].Metadata!.ToJson()).ShouldBe(chunks[1].Metadata);
        chunks[1].Metadata!.ToJson().ShouldBe("""{"route":"/help/pages/collections#what-it-is-for","kind":"page","policy":"Read","adminRoute":"collections"}""");
    }

    [Fact]
    public void An_operations_page_is_kind_operations_and_other_documents_carry_no_metadata()
    {
        var text = "# Runbook\n\n## Restore a point in time\n\nRestore the database to a point in time with the steps that the runbook gives for it.\n";
        var cleaned = Cleaner.Clean(PlainTextParser.Parse(Encoding.UTF8.GetBytes(text), markdown: true));
        var operations = Metadata.Apply([], StageInputs.Metadata("text/markdown", cleaned, null, "operations/runbook.md", null, null, handbook: true));
        operations.Page.ShouldBe(new ChunkMetadata("/help/operations/runbook") { Kind = "operations" });
        Chunker.Chunk(cleaned, new ChunkOptions(), operations).Chunks[^1].Metadata!.Route.ShouldBe("/help/operations/runbook#restore-a-point-in-time");

        // Not the handbook's source: front matter is still taken off the text, and nothing of it reaches the chunks.
        var page = Cleaner.Clean(PlainTextParser.Parse(Encoding.UTF8.GetBytes(Page.ReplaceLineEndings("\n")), markdown: true));
        var other = Metadata.Apply([], StageInputs.Metadata("text/markdown", page, null, "pages/collections.md", null, null));
        (other.Page, other.Tags.Count).ShouldBe((null, 0));
        Chunker.Chunk(page, new ChunkOptions(), other).Chunks.ShouldAllBe(c => c.Metadata == null);
    }

    [Fact]
    public void A_handbook_page_puts_its_also_words_in_the_keyword_text_only()
    {
        var cleaned = Cleaner.Clean(PlainTextParser.Parse(Encoding.UTF8.GetBytes(Page.ReplaceLineEndings("\n")), markdown: true));
        var input = StageInputs.Metadata("text/markdown", cleaned, null, "pages/collections.md", null, null, handbook: true);
        var metadata = Metadata.Apply([], input);
        metadata.Also.ShouldBe(["kunskapsbas", "a: b"]);

        var parts = SwedishDecompounder.Default.Split("kunskapsbas");
        parts.ShouldNotBeEmpty();
        var chunks = Chunker.Chunk(cleaned, new ChunkOptions(), metadata).Chunks;
        var without = Chunker.Chunk(cleaned, new ChunkOptions(), metadata with { Also = null }).Chunks;
        chunks.Count.ShouldBe(without.Count);
        for (var i = 0; i < chunks.Count; i++)
        {
            chunks[i].SearchText.ShouldContain("kunskapsbas a: b");
            parts.ShouldBeSubsetOf(chunks[i].SearchText.Split([' ', '\n'])); // and the decompounder's parts of an also word
            chunks[i].Text.ShouldNotContain("kunskapsbas");
            chunks[i].Prefix.ShouldNotContain("kunskapsbas");
            (chunks[i].Text, chunks[i].Prefix, chunks[i].TextHash, chunks[i].TokenCount)
                .ShouldBe((without[i].Text, without[i].Prefix, without[i].TextHash, without[i].TokenCount));
            without[i].SearchText.ShouldNotContain("kunskapsbas");
        }

        // Not the handbook's source: the same page's also words reach nothing.
        var other = Metadata.Apply([], StageInputs.Metadata("text/markdown", cleaned, null, "pages/collections.md", null, null));
        other.Also.ShouldBeNull();
        Chunker.Chunk(cleaned, new ChunkOptions(), other).Chunks.Select(c => c.SearchText).ShouldBe(without.Select(c => c.SearchText));
    }

    [Theory]
    [InlineData("What it is for", "what-it-is-for")]
    [InlineData("Why is *Publish* greyed out?", "why-is-publish-greyed-out")]
    [InlineData("Share with [another](x.md) department", "share-with-another-department")]
    [InlineData("Åtgärda `code` fel", "åtgärda-code-fel")]
    public void A_heading_anchor_is_made_as_the_handbook_makes_it(string heading, string anchor) => SectionSplitter.Slug(heading).ShouldBe(anchor);
}
