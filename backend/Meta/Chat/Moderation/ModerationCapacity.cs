namespace Meta.Chat.Moderation;

public sealed class ModerationCapacity : IDisposable
{
    internal const int Limit = 8;
    internal SemaphoreSlim Slots { get; } = new(Limit);

    public void Dispose()
    {
        Slots.Dispose();
    }
}
