using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace Kalla.Worker.Parsing;

/// <summary>
/// The worker's client of the parser sidecar (plans/parser/design.md §7). <c>ConvertAsync</c> sends one document
/// or page range as <c>multipart/form-data</c> (<c>file</c> + <c>options</c>) and reads the <c>multipart/mixed</c>
/// answer: <c>result.json</c>, then <c>docling.json.gz</c> when Docling ran, then for an e-mail one part per attachment
/// with bytes (<c>att-&lt;index&gt;</c>, §5.2). <see cref="InspectAsync"/> sends the same
/// shape (options optional) and reads the page signals the parse plan is made from (§6.2); <see cref="NerAsync"/> sends
/// text units as JSON and reads the persons' code-point spans (§7.8). A non-200 answer is thrown as
/// <see cref="ParserException"/> with the contract's error body. The caller owns the <see cref="HttpClient"/>: its base
/// address is the parser, its timeout the request deadline plus 15 s (design §10.4).
/// </summary>
public sealed class ParserClient(HttpClient http, JsonSerializerOptions? json = null)
{
    /// <summary>
    /// Largest part the client reads: an e-mail's attachment, within the 90 MB the parser allows for all of a message's
    /// attachments (§5.3); the Docling part is at most 60 MB and result.json is capped lower by the parser.
    /// </summary>
    public const long MaxPartBytes = 90L * 1024 * 1024;

    private static readonly Uri ConvertPath = new("v1/convert", UriKind.Relative);
    private static readonly Uri InspectPath = new("v1/inspect", UriKind.Relative);
    private static readonly Uri NerPath = new("v1/ner", UriKind.Relative);
    private static readonly Uri InfoPath = new("v1/info", UriKind.Relative);
    private static readonly Uri ReadyPath = new("health/ready", UriKind.Relative);

    private readonly JsonSerializerOptions _json = json ?? ParserJson.Create();

    /// <summary>
    /// Converts <paramref name="file"/>. The Docling JSON part, when present, is copied to
    /// <paramref name="doclingGzip"/> as sent (gzip), or skipped when it is null.
    /// </summary>
    public Task<ParserConvertResult> ConvertAsync(
        Stream file,
        ParserConvertOptions options,
        Stream? doclingGzip,
        CancellationToken cancellationToken) =>
        ConvertAsync(file, options, doclingGzip, attachmentPart: null, cancellationToken);

    /// <summary>
    /// Converts <paramref name="file"/> as above; each e-mail attachment part (§5.2) is handed to
    /// <paramref name="attachmentPart"/> with its <c>Content-ID</c> (<c>att-&lt;index&gt;</c>) and its bytes, after the
    /// result part, or skipped when it is null.
    /// </summary>
    public async Task<ParserConvertResult> ConvertAsync(
        Stream file,
        ParserConvertOptions options,
        Stream? doclingGzip,
        Func<string, Stream, CancellationToken, Task>? attachmentPart,
        CancellationToken cancellationToken)
    {
        using var content = Form(file, options);
        using var request = new HttpRequestMessage(HttpMethod.Post, ConvertPath) { Content = content };
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw await ToExceptionAsync(response, cancellationToken);
        }

        var boundary = response.Content.Headers.ContentType?.Parameters
            .FirstOrDefault(p => string.Equals(p.Name, "boundary", StringComparison.OrdinalIgnoreCase))?.Value?.Trim('"')
            ?? throw new InvalidDataException("The parser answered without a multipart boundary.");
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        var reader = new MultipartReader(boundary, body) { BodyLengthLimit = MaxPartBytes };

        ParserConvertResult? result = null;
        while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
        {
            var id = section.Headers?.TryGetValue("Content-ID", out var value) == true ? value.ToString() : null;
            if (string.Equals(id, "result", StringComparison.Ordinal))
            {
                result = await JsonSerializer.DeserializeAsync<ParserConvertResult>(section.Body, _json, cancellationToken);
            }
            else if (string.Equals(id, "docling", StringComparison.Ordinal) && doclingGzip is not null)
            {
                await section.Body.CopyToAsync(doclingGzip, cancellationToken);
            }
            else if (id is not null && id.StartsWith("att-", StringComparison.Ordinal) && attachmentPart is not null)
            {
                await attachmentPart(id, section.Body, cancellationToken);
            }
            else
            {
                await section.Body.CopyToAsync(Stream.Null, cancellationToken);
            }
        }

        return result ?? throw new InvalidDataException("The parser's answer has no result part.");
    }

    /// <summary>Inspects <paramref name="file"/>: page count, rangeability and per-page signals, no models.</summary>
    public async Task<ParserInspectResult> InspectAsync(
        Stream file,
        ParserInspectOptions? options,
        CancellationToken cancellationToken)
    {
        using var content = Form(file, options ?? new ParserInspectOptions());
        using var request = new HttpRequestMessage(HttpMethod.Post, InspectPath) { Content = content };
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw await ToExceptionAsync(response, cancellationToken);
        }

        return await response.Content.ReadFromJsonAsync<ParserInspectResult>(_json, cancellationToken)
            ?? throw new InvalidDataException("The parser's /v1/inspect answer is empty.");
    }

    /// <summary>Finds person names in <paramref name="request"/>'s texts; spans are code points (<see cref="ParserText"/>).</summary>
    public async Task<ParserNerResult> NerAsync(ParserNerRequest request, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync(NerPath, request, _json, cancellationToken);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw await ToExceptionAsync(response, cancellationToken);
        }

        return await response.Content.ReadFromJsonAsync<ParserNerResult>(_json, cancellationToken)
            ?? throw new InvalidDataException("The parser's /v1/ner answer is empty.");
    }

    /// <summary>
    /// Whether the parser's <c>/health/ready</c> answers 200: every slot passed its warm-up self-test and one is warm or cold
    /// (parser <c>health.py</c>). Throws <see cref="HttpRequestException"/> when the parser cannot be reached.
    /// </summary>
    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(ReadyPath, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        return response.StatusCode == HttpStatusCode.OK;
    }

    public async Task<ParserInfo> GetInfoAsync(CancellationToken cancellationToken) =>
        await http.GetFromJsonAsync<ParserInfo>(InfoPath, _json, cancellationToken)
        ?? throw new InvalidDataException("The parser's /v1/info answer is empty.");

    private MultipartFormDataContent Form<TOptions>(Stream file, TOptions options)
    {
        var content = new MultipartFormDataContent();
        var fileContent = new StreamContent(file);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        // The parser gets the extension in the options only, never a file name (design §7.1).
        content.Add(fileContent, "file", "input");
        content.Add(new StringContent(JsonSerializer.Serialize(options, _json), Encoding.UTF8, "application/json"), "options");
        return content;
    }

    private async Task<ParserException> ToExceptionAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        ParserErrorResponse? error = null;
        try
        {
            error = await response.Content.ReadFromJsonAsync<ParserErrorResponse>(_json, cancellationToken);
        }
        catch (JsonException)
        {
            // Not the contract's error body (a proxy, or a crash before the handler): the status code is all there is.
        }

        var retryAfter = response.Headers.RetryAfter?.Delta;
        return new ParserException(response.StatusCode, error, retryAfter);
    }
}

/// <summary>A non-200 answer of the parser; <see cref="Error"/> is the contract's error body when it sent one.</summary>
public sealed class ParserException : Exception
{
    public ParserException()
    {
    }

    public ParserException(string message)
        : base(message)
    {
    }

    public ParserException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ParserException(HttpStatusCode statusCode, ParserErrorResponse? error, TimeSpan? retryAfter)
        : base($"The parser answered {(int)statusCode} {error?.Error.Code ?? "without an error body"}.")
    {
        StatusCode = statusCode;
        Error = error;
        RetryAfter = retryAfter;
    }

    public HttpStatusCode StatusCode { get; }

    public ParserErrorResponse? Error { get; }

    /// <summary>From <c>Retry-After</c> on <c>busy</c> and <c>not_ready</c> (503).</summary>
    public TimeSpan? RetryAfter { get; }
}
