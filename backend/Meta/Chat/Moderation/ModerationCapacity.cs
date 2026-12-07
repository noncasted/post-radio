namespace Meta.Chat.Moderation;

public sealed class ModerationCapacity : IDisposable
{
    internal SemaphoreSlim Slots { get; } = new(8);

    public void Dispose()
    {
        Slots.Dispose();
    }
}
