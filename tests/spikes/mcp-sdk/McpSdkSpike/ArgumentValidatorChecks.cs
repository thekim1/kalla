using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using LateApexEarlySpeed.Json.Schema;
using LateApexEarlySpeed.Json.Schema.Common;

namespace McpSdkSpike;

/// <summary>
/// Postponed V1 (B-84): does the platform's JSON Schema 2020-12 validator (LateApexEarlySpeed.Json.Schema 4.2.4) cover
/// tools §4.7 step 2's keyword subset with a 50 ms regex timeout per call?
/// </summary>
public sealed class ArgumentValidatorChecks
{
    private static readonly JsonSchemaOptions Options = new()
    {
        OutputFormat = OutputFormat.List,
        RegexMatchTimeout = TimeSpan.FromMilliseconds(50),
    };

    private const string Schema = """
        {
          "type": "object",
          "properties": {
            "kind": { "type": "string", "enum": ["bygglov", "marklov"] },
            "version": { "const": 1 },
            "area": { "type": "number", "minimum": 0, "maximum": 1000 },
            "name": { "type": "string", "minLength": 2, "maxLength": 10 },
            "postcode": { "type": "string", "pattern": "^[0-9]{3} ?[0-9]{2}$" },
            "rooms": { "type": "array", "items": { "type": "integer" }, "minItems": 1, "maxItems": 3 },
            "day": { "type": "string", "format": "date" },
            "at": { "type": "string", "format": "date-time" },
            "link": { "type": "string", "format": "uri" }
          },
          "required": ["kind"],
          "additionalProperties": false
        }
        """;

    private static readonly JsonValidator Validator = new(Schema);

    private static ValidationResult Validate(string json) => Validator.Validate(JsonDocument.Parse(json).RootElement, Options);

    [Fact]
    public void A_valid_instance_passes() =>
        Assert.True(Validate("""
            {"kind":"bygglov","version":1,"area":12.5,"name":"Anna","postcode":"903 25","rooms":[1,2],
             "day":"2026-11-30","at":"2026-11-30T10:00:00Z","link":"https://www.umea.se/"}
            """).IsValid);

    [Theory]
    [InlineData("""{"kind":7}""", "type")]
    [InlineData("""{"kind":"bygglov","area":"12"}""", "type")]
    [InlineData("""{}""", "required")]
    [InlineData("""{"kind":"bygglov","extra":1}""", "additionalProperties")]
    [InlineData("""{"kind":"rivningslov"}""", "enum")]
    [InlineData("""{"kind":"bygglov","version":2}""", "const")]
    [InlineData("""{"kind":"bygglov","area":-1}""", "minimum")]
    [InlineData("""{"kind":"bygglov","area":1001}""", "maximum")]
    [InlineData("""{"kind":"bygglov","name":"A"}""", "minLength")]
    [InlineData("""{"kind":"bygglov","name":"Anna-Karin Svensson"}""", "maxLength")]
    [InlineData("""{"kind":"bygglov","postcode":"90325x"}""", "pattern")]
    [InlineData("""{"kind":"bygglov","rooms":["a"]}""", "type")]
    [InlineData("""{"kind":"bygglov","rooms":[]}""", "minItems")]
    [InlineData("""{"kind":"bygglov","rooms":[1,2,3,4]}""", "maxItems")]
    [InlineData("""{"kind":"bygglov","day":"2026-13-40"}""", "format")]
    [InlineData("""{"kind":"bygglov","at":"30 nov 2026"}""", "format")]
    [InlineData("""{"kind":"bygglov","link":"not a uri"}""", "format")]
    public void Each_keyword_of_the_subset_is_asserted(string json, string keyword)
    {
        var result = Validate(json);
        Assert.False(result.IsValid);

        // additionalProperties: false is reported as the boolean false schema at the extra property, with no keyword.
        Assert.Contains(result.ValidationErrors, e => keyword == "additionalProperties"
            ? e.InstanceLocation.ToString() == "/extra" && e.ErrorMessage.Contains("false json schema", StringComparison.OrdinalIgnoreCase)
            : e.Keyword == keyword);
    }

    [Fact]
    public void A_catastrophic_pattern_times_out_at_the_per_call_timeout()
    {
        var evil = new JsonValidator("""{"type":"string","pattern":"^(a+)+$"}""");
        var input = JsonDocument.Parse($"\"{new string('a', 40)}!\"").RootElement;

        var watch = Stopwatch.StartNew();
        Assert.Throws<RegexMatchTimeoutException>(() => evil.Validate(input, Options));
        watch.Stop();

        // 50 ms requested; the library's default would be 200 ms. Allow scheduling noise but not the default.
        Assert.InRange(watch.ElapsedMilliseconds, 40, 190);
    }

    [Fact]
    public void An_unknown_format_is_not_a_failure()
    {
        var v = new JsonValidator("""{"type":"string","format":"x-kommun-diarienummer"}""");
        Assert.True(v.Validate(JsonDocument.Parse("\"anything\"").RootElement, Options).IsValid);
    }

    [Fact]
    public void An_external_ref_does_not_compile_or_fetch()
    {
        // tools §4.7: a pinned definition never makes us fetch anything; the validator has no registry or populator.
        var ex = Record.Exception(() =>
        {
            var v = new JsonValidator("""{"$ref":"https://schemas.example.test/x.json"}""");
            v.Validate(JsonDocument.Parse("1").RootElement, Options);
        });
        Assert.NotNull(ex);
    }
}
