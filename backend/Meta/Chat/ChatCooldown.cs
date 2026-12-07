namespace Meta.Chat;

public sealed class ChatCooldown
{
    public const int Seconds = 5;

    private const int MaxSenders = 10_000;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(Seconds);
    private readonly HashSet<string> _senders = new(StringComparer.Ordinal);
    private readonly Queue<(string Sender, long Timestamp)> _expiry = new();

    public bool TryAcquire(string sender)
    {
        lock (_senders)
        {
            var now = TimeProvider.System.GetTimestamp();

            while (_expiry.TryPeek(out var entry) && TimeProvider.System.GetElapsedTime(entry.Timestamp, now) >= Interval)
            {
                _expiry.Dequeue();
                _senders.Remove(entry.Sender);
            }

            if (_senders.Count >= MaxSenders || !_senders.Add(sender))
                return false;

            _expiry.Enqueue((sender, now));
            return true;
        }
    }
}
