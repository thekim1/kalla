using Kalla.Mcp.Kommun.Tariffs;

namespace Kalla.Mcp.Kommun.Tests;

/// <summary>Tools design §8.5: tariffs as data, checked against the tariff schema at start; decimal, half-open brackets, whole kronor.</summary>
public sealed class TariffTests
{
    private const string Valid = """
        { "schema": "ume-tariff/1", "area": "test", "valid_from": "2026-01-01", "sample_data": true,
          "source": { "title": "Testtaxa", "url": "https://example.org/taxa" },
          "fee_types": [
            { "id": "avgift", "name": "Avgift", "unit": "m2", "min_quantity": 1, "max_quantity": 100,
              "brackets": [ { "from": 0, "to": 10, "amount": 1000 }, { "from": 10, "to": 100, "amount": 2000 } ],
              "options": [ { "id": "tillval", "name": "Tillval", "amount": 500 } ] } ] }
        """;

    private static string ShippedDirectory => Path.Combine(AppContext.BaseDirectory, "Data", "tariffs");

    [Fact]
    public void The_shipped_tariffs_load()
    {
        var catalog = TariffCatalog.Load(ShippedDirectory);

        var tariff = Assert.Single(catalog.Tariffs);
        Assert.Equal("plan-och-bygg", tariff.Area);
        Assert.True(tariff.SampleData);
    }

    [Fact]
    public void The_sample_tariff_gives_9800_plus_4400_for_25_square_metres_with_startbesked()
    {
        var result = Assert.IsType<FeeCalculation>(TariffCatalog.Load(ShippedDirectory)
            .Calculate("bygglov-tillbyggnad-enbostadshus", 25m, ["startbesked"]));

        Assert.Equal([9800m, 4400m], result.Lines.Select(l => l.Amount));
        Assert.Equal(14200m, result.Total);
        Assert.True(result.SampleData);
        Assert.Equal("2026-01-01", result.ValidFrom);
        Assert.Equal("Plan- och bygglovstaxa (exempel)", result.Source.Title);
    }

    [Theory]
    [InlineData(1, 1000)]
    [InlineData(9.99, 1000)]
    [InlineData(10, 2000)] // half-open: 10 is the second bracket's
    [InlineData(99.5, 2000)]
    [InlineData(100, 2000)] // the range's upper end belongs to the last bracket
    public void Brackets_are_half_open(double quantity, int amount)
    {
        var catalog = Catalog(Valid);

        var result = Assert.IsType<FeeCalculation>(catalog.Calculate("avgift", (decimal)quantity, null));

        Assert.Equal(amount, result.Total);
    }

    [Theory]
    [InlineData(0.99)]
    [InlineData(100.01)]
    public void Out_of_range_quantities_give_the_fixed_text(double quantity)
    {
        var error = Assert.IsType<FeeError>(Catalog(Valid).Calculate("avgift", (decimal)quantity, null));

        Assert.Equal("Uppgiften ligger utanför taxans intervall (1–100 m²).", error.Message);
    }

    [Fact]
    public void A_repeated_option_counts_once()
    {
        var result = Assert.IsType<FeeCalculation>(Catalog(Valid).Calculate("avgift", 5m, ["tillval", "tillval"]));

        Assert.Equal(1500m, result.Total);
    }

    public static TheoryData<string, string> InvalidFiles => new()
    {
        { "not JSON", "{ \"schema\": " },
        { "wrong schema id", Valid.Replace("ume-tariff/1", "ume-tariff/2", StringComparison.Ordinal) },
        { "missing source", Valid.Replace("\"source\": { \"title\": \"Testtaxa\", \"url\": \"https://example.org/taxa\" },", "", StringComparison.Ordinal) },
        { "amount in öre", Valid.Replace("\"amount\": 1000", "\"amount\": 1000.5", StringComparison.Ordinal) },
        { "negative amount", Valid.Replace("\"amount\": 1000", "\"amount\": -1", StringComparison.Ordinal) },
        { "unknown member", Valid.Replace("\"area\": \"test\",", "\"area\": \"test\", \"extra\": 1,", StringComparison.Ordinal) },
        { "not a date", Valid.Replace("2026-01-01", "2026-13-01", StringComparison.Ordinal) },
        { "http source", Valid.Replace("https://example.org/taxa", "http://example.org/taxa", StringComparison.Ordinal) },
        { "a gap between brackets", Valid.Replace("{ \"from\": 10, \"to\": 100", "{ \"from\": 11, \"to\": 100", StringComparison.Ordinal) },
        { "brackets short of the range", Valid.Replace("\"max_quantity\": 100", "\"max_quantity\": 150", StringComparison.Ordinal) },
        { "an empty bracket", Valid.Replace("{ \"from\": 0, \"to\": 10", "{ \"from\": 0, \"to\": 0", StringComparison.Ordinal) },
        { "a repeated option", Valid.Replace("\"options\": [ { \"id\": \"tillval\", \"name\": \"Tillval\", \"amount\": 500 } ]", "\"options\": [ { \"id\": \"tillval\", \"name\": \"Tillval\", \"amount\": 500 }, { \"id\": \"tillval\", \"name\": \"Igen\", \"amount\": 1 } ]", StringComparison.Ordinal) },
        { "an upper-case id", Valid.Replace("\"id\": \"avgift\"", "\"id\": \"Avgift\"", StringComparison.Ordinal) },
    };

    [Theory]
    [MemberData(nameof(InvalidFiles))]
    public void An_invalid_file_is_refused(string reason, string json)
    {
        var e = Assert.Throws<InvalidTariffException>(() => TariffCatalog.Parse("test.json", json));
        Assert.StartsWith("test.json", e.Message, StringComparison.Ordinal);
        TestContext.Current.TestOutputHelper?.WriteLine($"{reason}: {e.Message}");
    }

    [Fact]
    public void The_same_fee_type_in_two_files_is_refused()
    {
        var directory = Directory.CreateTempSubdirectory("kalla-tariffs-");
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "a.json"), Valid);
            File.WriteAllText(Path.Combine(directory.FullName, "b.json"), Valid.Replace("\"area\": \"test\"", "\"area\": \"annan\"", StringComparison.Ordinal));
            Assert.Throws<InvalidTariffException>(() => TariffCatalog.Load(directory.FullName));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void An_empty_or_missing_directory_is_refused()
    {
        var directory = Directory.CreateTempSubdirectory("kalla-tariffs-");
        try
        {
            Assert.Throws<InvalidTariffException>(() => TariffCatalog.Load(directory.FullName));
            Assert.Throws<InvalidTariffException>(() => TariffCatalog.Load(Path.Combine(directory.FullName, "missing")));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void The_server_does_not_start_with_an_invalid_tariff_file()
    {
        var directory = Directory.CreateTempSubdirectory("kalla-tariffs-");
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "plan-och-bygg.json"), Valid.Replace("\"amount\": 1000", "\"amount\": \"1000\"", StringComparison.Ordinal));
            using var factory = new McpKommunFactory();
            factory.Settings["Tariffs:Directory"] = directory.FullName;

            var e = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
            Assert.Contains(Chain(e), x => x is InvalidTariffException);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void The_server_does_not_start_without_an_authority()
    {
        using var factory = new McpKommunFactory();
        factory.Settings["Mcp:Authority"] = "";

        var e = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Mcp:Authority", e.ToString(), StringComparison.Ordinal);
    }

    private static IEnumerable<Exception> Chain(Exception e)
    {
        for (Exception? x = e; x is not null; x = x.InnerException)
        {
            yield return x;
            if (x is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions.SelectMany(Chain))
                {
                    yield return inner;
                }
            }
        }
    }

    private static TariffCatalog Catalog(string json)
    {
        var directory = Directory.CreateTempSubdirectory("kalla-tariffs-");
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "test.json"), json);
            return TariffCatalog.Load(directory.FullName);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
