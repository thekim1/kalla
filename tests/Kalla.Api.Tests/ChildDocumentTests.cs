using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Answering;
using Kalla.Answering.Chat;
using Kalla.Domain.Entities;
using Kalla.Domain.Retrieval;
using Kalla.TestKit;

namespace Kalla.Api.Tests;

/// <summary>
/// B-103: an e-mail's attachments as child documents and macro-enabled files on the serving side (knowledge design §3.5,
/// §10.1, §10.3, §10.4; connectors design §10; parser design §3.1), over HTTP on <see cref="KnowledgeFixture"/>'s seeded
/// mail collection.
/// </summary>
public sealed class ChildDocumentTests(KnowledgeFixture db) : IClassFixture<KnowledgeFixture>, IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly WebApplicationFactory<Program> _api = db.ApiHost(db.MailSnapshot());

    public void Dispose() => _api.Dispose();

    private HttpClient Client(string? key = null)
    {
        var client = _api.CreateHttpsClient();
        if (key is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        return client;
    }

    private async Task<JsonNode> DocumentAsync(Guid id)
    {
        using var client = Client(db.InternalKey);
        return (await client.GetFromJsonAsync<JsonNode>(new Uri($"/v1/documents/{id}", UriKind.Relative), Ct))!;
    }

    private static async Task<JsonNode> Json(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;

    [Fact]
    public async Task An_uploaded_e_mails_attachment_is_titled_by_its_name_carries_its_parent_and_is_downloaded_by_grant()
    {
        var document = await DocumentAsync(db.UploadedMailPdf.Id);

        document["title"]!.GetValue<string>().ShouldBe("ritning-altan.pdf");
        document["parent"]!["id"]!.GetValue<Guid>().ShouldBe(db.UploadedMail.Id);
        document["parent"]!["title"]!.GetValue<string>().ShouldBe("Ansökan om bygglov för altan");
        document["source_type"]!.GetValue<string>().ShouldBe("file");
        document["url"].ShouldBeNull();
        document["checked"].ShouldBeNull();
        var link = document["download_url"]!.GetValue<string>();
        link.ShouldStartWith($"/v1/documents/{db.UploadedMailPdf.Id}/content?grant=g1.k1.");

        // The grant serves the attachment's own raw part (connectors §10), and its document by grant keeps the link.
        using var browser = Client();
        using var content = await browser.GetAsync(new Uri(link, UriKind.Relative), Ct);
        content.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await content.Content.ReadAsByteArrayAsync(Ct)).ShouldBe(KnowledgeFixture.AttachmentBytes);
        content.Content.Headers.ContentType!.MediaType.ShouldBe("application/pdf");
        content.Content.Headers.ContentDisposition!.FileNameStar.ShouldBe("ritning-altan.pdf");
        var grant = link[(link.IndexOf("grant=", StringComparison.Ordinal) + 6)..];
        var byGrant = await browser.GetFromJsonAsync<JsonNode>(new Uri($"/v1/documents/{db.UploadedMailPdf.Id}?grant={grant}", UriKind.Relative), Ct);
        byGrant!["download_url"]!.GetValue<string>().ShouldBe(link);
        byGrant["parent"]!["id"]!.GetValue<Guid>().ShouldBe(db.UploadedMail.Id);

        // The e-mail itself is a document without a parent: the member is absent.
        (await DocumentAsync(db.UploadedMail.Id)).AsObject().ContainsKey("parent").ShouldBeFalse();
    }

    [Fact]
    public async Task An_attachment_of_an_attached_e_mail_follows_the_e_mail_at_the_top_and_names_its_own_parent()
    {
        var document = await DocumentAsync(db.ForwardedMailDocx.Id);

        document["title"]!.GetValue<string>().ShouldBe("medgivande.docx");
        document["parent"]!["id"]!.GetValue<Guid>().ShouldBe(db.ForwardedMail.Id);
        document["parent"]!["title"]!.GetValue<string>().ShouldBe("Vidarebefordrat: grannens medgivande");
        document["source_type"]!.GetValue<string>().ShouldBe("file");
        document["download_url"]!.GetValue<string>().ShouldStartWith($"/v1/documents/{db.ForwardedMailDocx.Id}/content?grant=");
    }

    [Fact]
    public async Task A_crawled_e_mails_attachment_links_to_the_e_mail_and_is_not_served()
    {
        var document = await DocumentAsync(db.CrawledMailPdf.Id);

        document["title"]!.GetValue<string>().ShouldBe("planktaxa.pdf");
        document["parent"]!["title"]!.GetValue<string>().ShouldBe("Svar om plank");
        document["url"]!.GetValue<string>().ShouldBe(KnowledgeFixture.CrawledMailUrl);
        document["source_type"]!.GetValue<string>().ShouldBe("web");
        document["download_url"].ShouldBeNull();
        document["checked"]!.GetValue<DateTimeOffset>().ShouldBe(KnowledgeFixture.AltanChecked);

        // Its raw part is stored all the same: the 404 is the rule.
        using var client = Client(db.InternalKey);
        using var response = await client.GetAsync(new Uri($"/v1/documents/{db.CrawledMailPdf.Id}/content", UriKind.Relative), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Json(response))["code"]!.GetValue<string>().ShouldBe("content_not_served");
    }

    [Fact]
    public async Task A_macro_enabled_upload_has_no_download_url_and_its_content_is_never_served()
    {
        var document = await DocumentAsync(db.MacroUpload.Id);
        document["source_type"]!.GetValue<string>().ShouldBe("file");
        document["download_url"].ShouldBeNull();

        using var client = Client(db.InternalKey);
        using var byKey = await client.GetAsync(new Uri($"/v1/documents/{db.MacroUpload.Id}/content", UriKind.Relative), Ct);
        byKey.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Json(byKey))["code"]!.GetValue<string>().ShouldBe("content_not_served");

        // A grant for it (none is ever issued in a citation) neither serves it nor shows a link.
        var snapshot = db.MailSnapshot();
        var link = _api.Services.GetRequiredService<IDownloadLinks>()
            .For(db.Who(db.InternalClient, snapshot), db.MacroUpload.Id, db.MailCollection, null, "public")!;
        using var browser = Client();
        using var byGrant = await browser.GetAsync(new Uri(link, UriKind.Relative), Ct);
        byGrant.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Json(byGrant))["code"]!.GetValue<string>().ShouldBe("content_not_served");
        var grant = link[(link.IndexOf("grant=", StringComparison.Ordinal) + 6)..];
        var info = await browser.GetFromJsonAsync<JsonNode>(new Uri($"/v1/documents/{db.MacroUpload.Id}?grant={grant}", UriKind.Relative), Ct);
        info!["download_url"].ShouldBeNull();
    }

    [Fact]
    public async Task Retrieve_cites_an_attachment_with_its_parent_and_the_label_names_both_in_swedish_and_english()
    {
        using var client = Client(db.InternalKey);
        using var response = await client.PostAsync(new Uri("/v1/retrieve", UriKind.Relative), JsonContent.Create(new
        {
            query = "Vilka mått har altanen på ritningen?", collections = new[] { db.MailSnapshot().Collections[db.MailCollection].Slug }, top_k = 20,
        }), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var results = (await Json(response))["results"]!.AsArray();
        var pdf = results.Single(r => r!["document"]!["id"]!.GetValue<Guid>() == db.UploadedMailPdf.Id)!["document"]!;
        pdf["parent"]!["id"]!.GetValue<Guid>().ShouldBe(db.UploadedMail.Id);
        pdf["download_url"]!.GetValue<string>().ShouldStartWith($"/v1/documents/{db.UploadedMailPdf.Id}/content?grant=");

        // The chat role's label (§10.4) from the same citation.
        var snapshot = db.MailSnapshot();
        var result = await _api.Services.GetRequiredService<KnowledgeService>().RetrieveAsync(db.Who(db.InternalClient, snapshot),
            new RetrievalRequest("Vilka mått har altanen på ritningen?", null, [db.MailCollection], TopK: 20, Purpose: RetrievalPurpose.Http), Ct);
        var chunk = result.Results.Single(r => r.DocumentId == db.UploadedMailPdf.Id);
        chunk.Citation.Parent.ShouldBe(new CitationParent(db.UploadedMail.Id, "Ansökan om bygglov för altan"));
        var source = new PromptSource(1, chunk.Citation, [chunk]);
        Citations.Label(source, LanguageGuess.Swedish).ShouldBe("Bilaga ritning-altan.pdf i Ansökan om bygglov för altan (2026-02-03)");
        Citations.Label(source, LanguageGuess.English).ShouldBe("Attachment ritning-altan.pdf in Ansökan om bygglov för altan (2026-02-03)");

        var crawled = result.Results.Single(r => r.DocumentId == db.CrawledMailPdf.Id);
        Citations.Label(new PromptSource(2, crawled.Citation, [crawled]), LanguageGuess.English)
            .ShouldBe("Attachment planktaxa.pdf in Svar om plank (checked 2026-11-18)");
        Citations.Link(new PromptSource(2, crawled.Citation, [crawled])).ShouldBe(KnowledgeFixture.CrawledMailUrl);
    }

    [Fact]
    public async Task An_attachments_access_is_its_e_mails()
    {
        await using var writer = new ContentFixtureWriter(db.Connection(RagDatabase.Worker), db.Connection(RagDatabase.Admin));
        var spec = new FixtureDocumentSpec { CollectionId = db.MailCollection, EmbeddingProfileId = db.ProfileId, SourceId = db.MailSource };
        // Embedded as every live chunk is (the other tests of this class search the same collection).
        var embedding = Enumerable.Repeat(1f, KnowledgeFixture.Dimensions).ToArray();
        var mail = await writer.AddDocumentAsync(spec with { IdentityKind = IdentityKinds.Upload, Title = "Gammalt ärende" },
            [new FixtureChunk("Ett gammalt ärende.") { Embedding = embedding }], Ct);
        var child = await writer.AddDocumentAsync(spec with
        {
            IdentityKind = IdentityKinds.Attachment, CanonicalIdentity = $"upload:{Guid.NewGuid()}#att/0", Parent = new FixtureParent(mail.Id, 0),
            DisplayName = "beslut.pdf", MediaType = "application/pdf",
        }, [new FixtureChunk("Beslutet i det gamla ärendet.") { Embedding = embedding }], Ct);
        (await DocumentAsync(child.Id))["parent"]!["title"]!.GetValue<string>().ShouldBe("Gammalt ärende");

        // While the source's new level reaches the e-mail before its attachment, they are at two levels: the attachment answers on for a caller
        // who may see both, and not for one who may not see the e-mail.
        await writer.ExecuteAsync($"""UPDATE content."Documents" SET "Classification" = 'sensitive' WHERE "Id" = '{mail.Id}'""", Ct);
        var knowledge = _api.Services.GetRequiredService<KnowledgeService>();
        var who = db.Who(db.InternalClient, db.MailSnapshot());
        var upToInternal = who with { Client = who.Client with { Ceiling = "internal" } };
        (await Should.ThrowAsync<RetrievalDeniedException>(() => knowledge.GetDocumentAsync(upToInternal, child.Id, Ct))).Status.ShouldBe(404);
        await writer.ExecuteAsync($"""UPDATE content."Documents" SET "Classification" = 'internal' WHERE "Id" = '{mail.Id}'""", Ct);
        (await knowledge.GetDocumentAsync(upToInternal, child.Id, Ct)).ShouldNotBeNull();
        (await DocumentAsync(child.Id))["parent"]!["title"]!.GetValue<string>().ShouldBe("Gammalt ärende");

        // Outside the mail collection (the default snapshot) it is not visible, as its e-mail is not.
        using (var other = db.ApiHost())
        using (var client = other.CreateHttpsClient())
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", db.InternalKey);
            using var hidden = await client.GetAsync(new Uri($"/v1/documents/{child.Id}", UriKind.Relative), Ct);
            hidden.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        // A deleted e-mail takes its attachment out of sight even while the child's own row is still live.
        await writer.ExecuteAsync($"""UPDATE content."Documents" SET "DeletedAt" = now() WHERE "Id" = '{mail.Id}'""", Ct);
        using var api = Client(db.InternalKey);
        using var gone = await api.GetAsync(new Uri($"/v1/documents/{child.Id}", UriKind.Relative), Ct);
        gone.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Json(gone))["code"]!.GetValue<string>().ShouldBe("not_found");
    }
}
