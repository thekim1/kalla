using System.Text;
using System.Text.RegularExpressions;
using Kalla.TestKit;

namespace Kalla.IntegrationTests;

/// <summary>
/// Pooler-safe SQL (performance pass §3.1, §8; data-model §1.1): no statement may leave session state on a pooled
/// connection, so a transaction-mode PgBouncer can be put in front of <c>kalla_api</c> and <c>kalla_worker</c> later without
/// a code change. Scans the string literals of every C# file under <c>src/</c> (the migrations included: a function they
/// define runs on the services' connections) and <c>deploy/postgres/app-roles.sql</c>.
/// </summary>
public sealed partial class PoolerSafeSqlTests
{
    /// <summary>
    /// What a file may do, with the reason; <c>Sql</c>, when set, is the one statement allowed. Keep it short.
    /// </summary>
    private static readonly (string File, string Rule, string? Sql, string Reason)[] Allowed =
    [
        ("src/Kalla.Infrastructure/Config/ConfigVersionMonitor.cs", "LISTEN", null,
            "the one listening connection per instance, unpooled, from ConnectionStrings:ragdb-listen (data-model §4.3)"),
        ("src/Kalla.Worker.Engine/Engine/HnswIndexHealth.cs", "session SET", "SET statement_timeout = 0",
            "the HNSW rebuild, on its own unpooled session from ConnectionStrings:ragdb-maintenance (Decisions \"M-2 open design calls\")"),
    ];

    private static readonly (string Rule, Regex Pattern)[] Rules =
    [
        // SET LOCAL is transaction-scoped and fine; set_config(…, true) likewise. RESET and DISCARD undo session state.
        ("session SET", SessionSet()),
        ("session set_config", SessionSetConfig()),
        ("RESET / DISCARD", ResetOrDiscard()),
        // Only the xact variants; the session ones outlive the transaction.
        ("session advisory lock", SessionAdvisoryLock()),
        ("WITH HOLD cursor", WithHold()),
        ("temp table without ON COMMIT DROP", TempTable()),
        // SQL-level PREPARE keeps a statement on the backend; EXECUTE alone runs only what a PREPARE made, and in PL/pgSQL
        // it is dynamic SQL (EXECUTE format(…)), so it is not a rule of its own.
        ("SQL PREPARE / DEALLOCATE", SqlPrepare()),
        ("LISTEN", Listen()),
    ];

    [Fact]
    public void No_sql_in_the_source_keeps_session_state()
    {
        var root = Path.GetDirectoryName(TestPostgres.RepositoryFile("Kalla.slnx"))!;
        var files = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Append(Path.Combine(root, "deploy", "postgres", "app-roles.sql"))
            .Order(StringComparer.Ordinal)
            .ToList();
        files.Count.ShouldBeGreaterThan(50);

        var findings = new List<string>();
        var literals = 0;
        foreach (var file in files)
        {
            var relative = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
            var text = File.ReadAllText(file);
            var sqlTexts = file.EndsWith(".sql", StringComparison.Ordinal) ? [text] : StringLiterals(text);
            literals += sqlTexts.Count;
            findings.AddRange(from sql in sqlTexts
                              from rule in Findings(sql)
                              where !Allowed.Any(a => a.File == relative && a.Rule == rule && (a.Sql is null || a.Sql == sql.Trim()))
                              select $"{relative}: {rule}: {Shorten(sql)}");
        }

        literals.ShouldBeGreaterThan(100);
        findings.ShouldBeEmpty();
    }

    [Theory]
    // Found.
    [InlineData("SET statement_timeout = '5s'", "session SET")]
    [InlineData("SET SESSION search_path TO content", "session SET")]
    [InlineData("SET SESSION lock_timeout = '1s'", "session SET")]
    [InlineData("BEGIN; set hnsw.ef_search = 200", "session SET")]
    [InlineData("select 1; set search_path = config", "session SET")]
    [InlineData("\n    SET ROLE kalla_admin", "session SET")]
    [InlineData("SET TIME ZONE 'UTC'", "session SET")]
    [InlineData("SET \"app.user\" = 'x'", "session SET")]
    [InlineData("SELECT set_config('app.user', $1, false)", "session set_config")]
    [InlineData("RESET ALL", "RESET / DISCARD")]
    [InlineData("DISCARD ALL", "RESET / DISCARD")]
    [InlineData("SELECT pg_advisory_lock(42)", "session advisory lock")]
    [InlineData("SELECT pg_try_advisory_lock(42)", "session advisory lock")]
    [InlineData("SELECT pg_try_advisory_lock_shared(1, 2)", "session advisory lock")]
    [InlineData("SELECT pg_advisory_unlock(42)", "session advisory lock")]
    [InlineData("DECLARE c CURSOR WITH HOLD FOR SELECT 1", "WITH HOLD cursor")]
    [InlineData("CREATE TEMP TABLE t (id int)", "temp table without ON COMMIT DROP")]
    [InlineData("PREPARE q (uuid) AS SELECT 1", "SQL PREPARE / DEALLOCATE")]
    [InlineData("SELECT 1;\n  DEALLOCATE ALL", "SQL PREPARE / DEALLOCATE")]
    [InlineData("LISTEN rag_jobs", "LISTEN")]
    [InlineData("LISTEN {channel}", "LISTEN")]
    // Allowed.
    [InlineData("SET LOCAL statement_timeout = '5s'", null)]
    [InlineData("SELECT set_config('app.user', $1, true)", null)]
    [InlineData("SELECT pg_try_advisory_xact_lock($1)", null)]
    [InlineData("UPDATE content.\"Jobs\" j\n    SET \"State\" = 'running'", null)]
    [InlineData("UPDATE content.\"Jobs\" SET \"State\" = 'queued' WHERE \"Id\" = $1", null)]
    [InlineData("LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$", null)]
    [InlineData("ALTER ROLE kalla_worker IN DATABASE ragdb SET statement_timeout = '60s'", null)]
    [InlineData("CREATE TEMP TABLE t (id int) ON COMMIT DROP", null)]
    [InlineData("SELECT pg_notify('rag_jobs', $1)", null)]
    [InlineData("SELECT \"Version\" FROM config.\"ConfigVersion\" WHERE \"Id\" = 1 FOR UPDATE", null)]
    [InlineData("BEGIN\n    EXECUTE format('CREATE INDEX %I ON %I (x)', n, t);\n    EXECUTE 'ANALYZE ' || t;\nEND", null)]
    [InlineData("PREPARE TRANSACTION 'x'", null)]
    [InlineData("CREATE TRIGGER t AFTER INSERT ON x FOR EACH ROW EXECUTE FUNCTION config.rag_config_changed('false')", null)]
    [InlineData("The value is invalid. Reset the form.", null)]
    [InlineData("Set when the host answered with a redirect.", null)]
    [InlineData("Set by the worker after the run; null until then.", null)]
    public void Each_rule_finds_its_form_and_passes_the_transaction_scoped_ones(string sql, string? rule)
    {
        if (rule is null)
        {
            Findings(sql).ShouldBeEmpty(sql);
        }
        else
        {
            Findings(sql).ShouldContain(rule, sql);
        }
    }

    [Fact]
    public void Literals_are_read_from_code_and_comments_are_skipped()
    {
        const string code = """""
            // LISTEN in a comment
            /* SET x = 1 */
            var a = "plain \" SET x = 1";
            var b = @"verbatim ""quoted"" text";
            var c = $"interpolated {x} text";
            var d = """
                SELECT "Id"
                """;
            var e = '"';
            var f = '\'';
            """"";

        StringLiterals(code).ShouldBe(["plain \\\" SET x = 1", "verbatim \"\"quoted\"\" text", "interpolated {x} text", "\n    SELECT \"Id\"\n    "]);
    }

    private static List<string> Findings(string sql) => [.. Rules.Where(r => r.Pattern.IsMatch(sql)).Select(r => r.Rule)];

    /// <summary>
    /// The contents of the string literals of a C# file (regular, verbatim, interpolated and raw), skipping comments and
    /// character literals. Escapes are kept as written; the rules do not depend on them.
    /// </summary>
    private static List<string> StringLiterals(string code)
    {
        var literals = new List<string>();
        var i = 0;
        while (i < code.Length)
        {
            if (code[i] == '/' && At(code, i + 1, '/'))
            {
                i = code.IndexOf('\n', i) is var end and >= 0 ? end : code.Length;
            }
            else if (code[i] == '/' && At(code, i + 1, '*'))
            {
                i = code.IndexOf("*/", i + 2, StringComparison.Ordinal) is var end and >= 0 ? end + 2 : code.Length;
            }
            else if (code[i] == '\'')
            {
                i++;
                while (i < code.Length && code[i] != '\'')
                {
                    i += code[i] == '\\' ? 2 : 1;
                }

                i++;
            }
            else if (code[i] == '"')
            {
                var start = i;
                while (start > 0 && code[start - 1] is '$' or '@')
                {
                    start--;
                }

                var verbatim = code.AsSpan(start, i - start).Contains('@');
                var quotes = 0;
                while (At(code, i + quotes, '"'))
                {
                    quotes++;
                }

                if (quotes >= 3)
                {
                    var delimiter = new string('"', quotes);
                    var end = code.IndexOf(delimiter, i + quotes, StringComparison.Ordinal);
                    end = end < 0 ? code.Length : end;
                    literals.Add(code[(i + quotes)..end]);
                    i = end + quotes;
                }
                else if (quotes == 2)
                {
                    literals.Add(string.Empty);
                    i += 2;
                }
                else
                {
                    var literal = new StringBuilder();
                    i++;
                    while (i < code.Length)
                    {
                        if (verbatim && code[i] == '"' && At(code, i + 1, '"'))
                        {
                            literal.Append("\"\"");
                            i += 2;
                        }
                        else if (code[i] == '"' || (!verbatim && code[i] == '\n'))
                        {
                            break;
                        }
                        else if (!verbatim && code[i] == '\\' && i + 1 < code.Length)
                        {
                            literal.Append(code, i, 2);
                            i += 2;
                        }
                        else
                        {
                            literal.Append(code[i++]);
                        }
                    }

                    literals.Add(literal.ToString());
                    i++;
                }
            }
            else
            {
                i++;
            }
        }

        return literals;
    }

    private static bool At(string s, int i, char c) => i < s.Length && s[i] == c;

    private static string Shorten(string literal)
    {
        var line = string.Join(' ', literal.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return line.Length > 120 ? line[..120] + "…" : line;
    }

    // A SET statement in SQL shape, SET LOCAL apart: at the start of a line or after a semicolon, an unquoted parameter
    // followed by = or TO, or ROLE, SESSION AUTHORIZATION, TIME ZONE, SCHEMA, NAMES (UPDATE … SET on its own line lists
    // quoted columns); a quoted parameter only where a statement starts, at the literal's start or after a semicolon.
    // Prose such as "Set when the host …" is not SQL (#79).
    [GeneratedRegex("""(?:^\s*|;\s*)SET\s+(?!LOCAL\b)(?:SESSION\s+)?(?:ROLE\b|AUTHORIZATION\b|SESSION\s+AUTHORIZATION\b|TIME\s+ZONE\b|SCHEMA\b|NAMES\b|[A-Za-z_][\w.]*\s*(?:=|\bTO\b))|(?:\A\s*|;\s*)SET\s+(?!LOCAL\b)(?:SESSION\s+)?"[^"]+"\s*(?:=|\bTO\b)""",
        RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex SessionSet();

    [GeneratedRegex("""set_config\s*\([^)]*,\s*false\s*\)""", RegexOptions.IgnoreCase)]
    private static partial Regex SessionSetConfig();

    [GeneratedRegex("""(?:^\s*|;\s*)(?:RESET|DISCARD)\s+[\w{"]""", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex ResetOrDiscard();

    [GeneratedRegex("""pg_(?:try_)?advisory_(?:un)?lock(?:_shared|_all)?\s*\(""", RegexOptions.IgnoreCase)]
    private static partial Regex SessionAdvisoryLock();

    [GeneratedRegex("""\bWITH\s+HOLD\b""", RegexOptions.IgnoreCase)]
    private static partial Regex WithHold();

    [GeneratedRegex("""\bCREATE\s+(?:(?:LOCAL|GLOBAL)\s+)?TEMP(?:ORARY)?\s+TABLE\b(?![^;]*\bON\s+COMMIT\s+DROP\b)""", RegexOptions.IgnoreCase)]
    private static partial Regex TempTable();

    [GeneratedRegex("""(?:^\s*|;\s*)(?:PREPARE\s+(?!TRANSACTION\b)|DEALLOCATE\s+)[\w{"]""", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex SqlPrepare();

    [GeneratedRegex("""(?:^\s*|;\s*)(?:UN)?LISTEN\s+[\w{"*]""", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex Listen();
}
