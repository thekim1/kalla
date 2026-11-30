namespace Kalla.Worker.Tests;

/// <summary>
/// A test class on one of the ragdb collections: each test starts after <c>reset</c> (the class passes its database's
/// <see cref="RagDatabaseFixture.ResetAsync"/>). A class that sets up or cleans up more overrides <see cref="InitializeAsync"/>
/// or <see cref="DisposeAsync"/> and calls the base's; one whose tests also need a blob store derives from
/// <see cref="EngineTest"/>.
/// </summary>
public abstract class DatabaseTest : IAsyncLifetime
{
    private readonly Func<Task> _reset;

    // The reset as a delegate, not the fixture: a class keeps using its own fixture parameter, which it may not also pass
    // to a base constructor (CS9107).
    protected DatabaseTest(Func<Task> reset) => _reset = reset;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    public virtual async ValueTask InitializeAsync() => await _reset();

    public virtual ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }
}
