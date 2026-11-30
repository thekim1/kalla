using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Kalla.TestKit;

/// <summary>
/// What the tests read from <c>Microsoft.Extensions.Diagnostics.Testing</c>'s log capture beyond its records: the log as one
/// text that includes each exception (for checks that a secret is never logged, and for failure messages), a
/// category-and-text check, the messages, and a record's scope values. A host's logs go to a collector with
/// <c>AddProvider(new FakeLoggerProvider(logs))</c>; code that takes its logger directly gets a <see cref="FakeLogger{T}"/>.
/// </summary>
public static class FakeLogs
{
    /// <summary>
    /// A collector that keeps the records at <paramref name="minimum"/> and above only (the options' filter is a set of levels,
    /// not a floor).
    /// </summary>
    public static FakeLogCollector AtLeast(LogLevel minimum) => FakeLogCollector.Create(new FakeLogCollectorOptions
    {
        FilteredLevels = new HashSet<LogLevel>(Enum.GetValues<LogLevel>().Where(level => level >= minimum && level != LogLevel.None)),
    });

    extension(FakeLogCollector logs)
    {
        /// <summary>Every record's <c>Text</c>, one per line.</summary>
        public string Text => string.Join("\n", logs.GetSnapshot().Select(record => record.Text));

        /// <summary>The records' formatted messages, in order.</summary>
        public IReadOnlyList<string> Messages => [.. logs.GetSnapshot().Select(record => record.Message)];

        /// <summary>Whether a record of <paramref name="category"/> contains <paramref name="text"/> in its message.</summary>
        public bool Logged(string category, string text) =>
            logs.GetSnapshot().Any(record => record.Category == category && record.Message.Contains(text, StringComparison.Ordinal));
    }
}

/// <summary>A captured record as one text, and its scope values (<see cref="FakeLogs"/>).</summary>
public static class FakeLogRecords
{
    extension(FakeLogRecord record)
    {
        /// <summary><c>category|event name|message</c>, then the exception (type, message, stack and inner exceptions) on its own lines.</summary>
        public string Text => $"{record.Category}|{record.Id.Name}|{record.Message}" + (record.Exception is null ? string.Empty : "\n" + record.Exception);

        /// <summary>The value of <paramref name="key"/> in the record's scopes (key-value scopes such as a dictionary), or null.</summary>
        public object? ScopeValue(string key) =>
            record.Scopes.OfType<IEnumerable<KeyValuePair<string, object>>>().SelectMany(scope => scope).Where(pair => pair.Key == key)
                .Select(pair => pair.Value).LastOrDefault();
    }
}
