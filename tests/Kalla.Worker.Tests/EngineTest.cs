namespace Kalla.Worker.Tests;

/// <summary>
/// A <see cref="DatabaseTest"/> whose tests run against a blob store on disk: each test has a <see cref="BlobRoot"/> of its
/// own, which is deleted after the test.
/// </summary>
public abstract class EngineTest : DatabaseTest
{
    protected EngineTest(Func<Task> reset)
        : base(reset) => BlobRoot = Directory.CreateTempSubdirectory($"kalla-{GetType().Name}-");

    /// <summary>The test's own blob store root, a temporary directory.</summary>
    protected DirectoryInfo BlobRoot { get; }

    public override ValueTask DisposeAsync()
    {
        BlobRoot.Delete(recursive: true);
        return base.DisposeAsync();
    }
}
