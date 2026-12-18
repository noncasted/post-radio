using System.Security.Cryptography;
using System.Text;

namespace Meta.Listeners;

public static class ListenerIdentity
{
    public const int MaxClientIdLength = 128;

    public static Guid? ToListenerId(string? clientId)
    {
        var value = clientId?.Trim();

        if (string.IsNullOrEmpty(value) || value.Length > MaxClientIdLength)
            return null;

        // Сохраняет соответствие с идентификаторами в накопленной истории воспроизведения.
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return new Guid(hash.AsSpan(0, 16));
    }
}
