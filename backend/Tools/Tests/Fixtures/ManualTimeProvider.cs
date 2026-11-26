namespace Tests.Fixtures;

// A clock the test moves by hand. Only GetUtcNow is manual: timers and delays still run on the system clock.
public class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan delta)
    {
        _now += delta;
    }
}
