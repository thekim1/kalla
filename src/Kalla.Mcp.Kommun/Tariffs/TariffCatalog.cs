using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using LateApexEarlySpeed.Json.Schema;
using LateApexEarlySpeed.Json.Schema.Common;

namespace Kalla.Mcp.Kommun.Tariffs;

/// <summary>A tariff file that fails the schema or the checks after it; the server does not start (tools design §8.5).</summary>
public sealed class InvalidTariffException(string message) : Exception(message);

/// <summary>
/// The tariffs of <c>Data/tariffs/*.json</c>, loaded once at start. Every file is checked against
/// <c>Contracts/tariff.schema.json</c> (the platform's validator, <c>LateApexEarlySpeed.Json.Schema</c>; no external
/// <c>$ref</c> is fetched), then for what a schema cannot say: unique ids, contiguous brackets that cover the quantity
/// range. Any failure throws <see cref="InvalidTariffException"/>.
/// </summary>
public sealed class TariffCatalog
{
    public const string SchemaResourceName = "Kalla.Mcp.Kommun.tariff.schema.json";

    private static readonly CultureInfo Swedish = CultureInfo.GetCultureInfo("sv-SE");
    private static readonly JsonSerializerOptions ReadOptions = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict };
    private static readonly Lazy<JsonValidator> SchemaValidator = new(() => new JsonValidator(ReadSchema()));

    private readonly Dictionary<string, (Tariff Tariff, FeeType FeeType)> _byId;

    private TariffCatalog(IReadOnlyList<Tariff> tariffs)
    {
        Tariffs = tariffs;
        _byId = tariffs.SelectMany(t => t.FeeTypes.Select(f => (Tariff: t, FeeType: f))).ToDictionary(x => x.FeeType.Id, StringComparer.Ordinal);
    }

    public IReadOnlyList<Tariff> Tariffs { get; }

    /// <summary>The tariff schema compiled into the assembly.</summary>
    public static string ReadSchema()
    {
        using var stream = typeof(TariffCatalog).Assembly.GetManifestResourceStream(SchemaResourceName)
                           ?? throw new InvalidOperationException($"The embedded resource {SchemaResourceName} is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Loads and checks every <c>*.json</c> in <paramref name="directory"/> (in ordinal order of the file names).</summary>
    public static TariffCatalog Load(string directory)
    {
        if (!Directory.Exists(directory))
        {
            throw new InvalidTariffException($"The tariff directory {directory} does not exist.");
        }

        var files = Directory.GetFiles(directory, "*.json").Order(StringComparer.Ordinal).ToList();
        if (files.Count == 0)
        {
            throw new InvalidTariffException($"The tariff directory {directory} holds no *.json file.");
        }

        var tariffs = files.Select(f => Parse(Path.GetFileName(f), File.ReadAllText(f))).ToList();
        var duplicate = tariffs.SelectMany(t => t.FeeTypes).GroupBy(f => f.Id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidTariffException($"The fee type id '{duplicate.Key}' is in more than one tariff file.");
        }

        return new TariffCatalog(tariffs);
    }

    /// <summary>Checks one file's text; <paramref name="name"/> names it in the error.</summary>
    public static Tariff Parse(string name, string json)
    {
        ValidationResult result;
        try
        {
            result = SchemaValidator.Value.Validate(json, new JsonSchemaOptions { OutputFormat = OutputFormat.List });
        }
        catch (Exception e) when (e is JsonException or RegexMatchTimeoutException)
        {
            throw new InvalidTariffException($"{name}: not valid JSON or not checkable against the tariff schema ({e.Message}).");
        }

        if (!result.IsValid)
        {
            var errors = string.Join("; ", result.ValidationErrors.Select(e => $"{e.InstanceLocation} {e.Keyword}: {e.ErrorMessage}"));
            throw new InvalidTariffException($"{name}: does not match the tariff schema: {errors}");
        }

        var tariff = JsonSerializer.Deserialize<Tariff>(json, ReadOptions)
                     ?? throw new InvalidTariffException($"{name}: empty.");
        Check(name, tariff);
        return tariff;
    }

    private static void Check(string name, Tariff tariff)
    {
        if (!DateOnly.TryParseExact(tariff.ValidFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            throw new InvalidTariffException($"{name}: valid_from '{tariff.ValidFrom}' is not a date.");
        }

        foreach (var fee in tariff.FeeTypes)
        {
            var where = $"{name}: fee type '{fee.Id}'";
            if (fee.MinQuantity > fee.MaxQuantity)
            {
                throw new InvalidTariffException($"{where}: min_quantity is above max_quantity.");
            }

            // Brackets are half-open [from, to), in order, without gaps or overlaps, and cover [min_quantity, max_quantity].
            for (var i = 0; i < fee.Brackets.Count; i++)
            {
                var bracket = fee.Brackets[i];
                if (bracket.From >= bracket.To)
                {
                    throw new InvalidTariffException($"{where}: bracket {i} has from >= to.");
                }

                if (i > 0 && fee.Brackets[i - 1].To != bracket.From)
                {
                    throw new InvalidTariffException($"{where}: bracket {i} does not start where bracket {i - 1} ends.");
                }
            }

            if (fee.Brackets[0].From > fee.MinQuantity || fee.Brackets[^1].To < fee.MaxQuantity)
            {
                throw new InvalidTariffException($"{where}: the brackets do not cover min_quantity to max_quantity.");
            }

            var options = fee.Options ?? [];
            if (options.Select(o => o.Id).Distinct(StringComparer.Ordinal).Count() != options.Count)
            {
                throw new InvalidTariffException($"{where}: an option id is repeated.");
            }
        }

        if (tariff.FeeTypes.Select(f => f.Id).Distinct(StringComparer.Ordinal).Count() != tariff.FeeTypes.Count)
        {
            throw new InvalidTariffException($"{name}: a fee type id is repeated.");
        }
    }

    /// <summary>Every fee type, optionally of one area, in file then document order.</summary>
    public IEnumerable<(Tariff Tariff, FeeType FeeType)> FeeTypes(string? area) =>
        Tariffs.Where(t => area is null || string.Equals(t.Area, area, StringComparison.Ordinal))
            .SelectMany(t => t.FeeTypes.Select(f => (t, f)));

    /// <summary>
    /// The fee for <paramref name="quantity"/> with <paramref name="optionIds"/>: the bracket's amount plus each option's,
    /// in <c>decimal</c>, rounded to whole kronor. Business errors come back as <see cref="FeeError"/> with a short Swedish text.
    /// </summary>
    public FeeOutcome Calculate(string feeTypeId, decimal quantity, IReadOnlyList<string>? optionIds)
    {
        if (!_byId.TryGetValue(feeTypeId, out var entry))
        {
            return new FeeError("Okänd avgiftstyp.");
        }

        var (tariff, fee) = entry;
        if (quantity < fee.MinQuantity || quantity > fee.MaxQuantity)
        {
            return new FeeError($"Uppgiften ligger utanför taxans intervall ({Number(fee.MinQuantity)}–{Number(fee.MaxQuantity)} {UnitText(fee.Unit)}).");
        }

        // [from, to); the range's upper end, when it is the last bracket's "to", belongs to the last bracket.
        var bracket = fee.Brackets.FirstOrDefault(b => b.From <= quantity && quantity < b.To)
                      ?? (quantity == fee.Brackets[^1].To ? fee.Brackets[^1] : null);
        if (bracket is null)
        {
            return new FeeError($"Uppgiften ligger utanför taxans intervall ({Number(fee.MinQuantity)}–{Number(fee.MaxQuantity)} {UnitText(fee.Unit)}).");
        }

        var lines = new List<FeeLine> { new($"{fee.Name} ({Number(bracket.From)}–{Number(bracket.To)} {UnitText(fee.Unit)})", Kronor(bracket.Amount)) };
        foreach (var optionId in (optionIds ?? []).Distinct(StringComparer.Ordinal))
        {
            var option = fee.Options?.FirstOrDefault(o => string.Equals(o.Id, optionId, StringComparison.Ordinal));
            if (option is null)
            {
                return new FeeError("Okänt tillval för avgiftstypen.");
            }

            lines.Add(new FeeLine(option.Name, Kronor(option.Amount)));
        }

        return new FeeCalculation(
            fee.Id, fee.Name, tariff.ValidFrom, lines, Kronor(lines.Sum(l => l.Amount)), "SEK", false,
            new SourceRef(tariff.Source.Title, tariff.Source.Url), tariff.SampleData, Disclaimer(tariff.SampleData));
    }

    public static string Disclaimer(bool sampleData) => sampleData
        ? "Exempeldata: beloppen är påhittade och gäller inte som avgift. Den slutliga avgiften beslutas av kommunen."
        : "Beräkningen är preliminär. Den slutliga avgiften beslutas av kommunen.";

    private static decimal Kronor(decimal amount) => Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    private static string Number(decimal value) => value.ToString("0.##", Swedish);

    private static string UnitText(string unit) => unit switch
    {
        "m2" => "m²",
        "timme" => "timmar",
        _ => unit,
    };
}

/// <summary>The result of <see cref="TariffCatalog.Calculate"/>: a calculation or a business error.</summary>
public abstract record FeeOutcome;

public sealed record FeeError(string Message) : FeeOutcome;
