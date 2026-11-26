using Internal;

namespace Tests.Fixtures;

// xunit creates and disposes an instance per test, so what a test runs on TestLifetime ends with it, failed or not.
public abstract class LifetimeTest : IDisposable
{
    private readonly Lifetime _lifetime = new();

    protected IReadOnlyLifetime TestLifetime => _lifetime;

    public virtual void Dispose()
    {
        _lifetime.Terminate();
    }
}
