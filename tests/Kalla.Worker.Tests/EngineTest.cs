namespace Kalla.Worker.Tests;

/// <summary>
/// A test class on one of the ragdb collections whose tests run against a blob store on disk: each test starts after
/// <c>reset</c> (the class passes its database's <see cref="RagDatabaseFixture.ResetAsync"/>) with a <see cref="BlobRoot"/>
/// of its own, which is deleted after the test. A class that sets up or cleans up more overrides
/// <see cref="InitializeAsync"/> or <see cref="DisposeAsync"/> and calls the base's.
/// </summary>
public abstract class EngineTest : IAsyncLifetime
{
    private readonly Func<Task> _reset;

    // The reset as a delegate, not the fixture: a class keeps using its own fixture parameter, which it may not also pass
    // to a base constructor (CS9107).
    protected EngineTest(Func<Task> reset)
    {
        _reset = reset;
        BlobRoot = Directory.CreateTempSubdirectory($"kalla-{GetType().Name}-");
    }

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The test's own blob store root, a temporary directory.</summary>
    protected DirectoryInfo BlobRoot { get; }

    public virtual async ValueTask InitializeAsync() => await _reset();

    public virtual ValueTask DisposeAsync()
    {
        BlobRoot.Delete(recursive: true);
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }
}
