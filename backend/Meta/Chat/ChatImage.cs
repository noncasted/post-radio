using System.Buffers.Binary;
using Meta.Media;

namespace Meta.Chat;

public sealed class ChatImage
{
    public const int MaxBytes = 10 * 1024 * 1024;

    private ChatImage(byte[] bytes, string contentType)
    {
        Bytes = bytes;
        ContentType = contentType;
    }

    public byte[] Bytes { get; }
    public string ContentType { get; }

    public static ChatImage? FromBytes(byte[] bytes)
    {
        if (bytes.Length is < 26 or > MaxBytes)
            return null;

        var data = bytes.AsSpan();
        var type = ImageSignature.ContentType(data);
        if (type is null)
            return null;

        var valid = type switch
        {
            "image/jpeg" => data[^2] == 0xff && data[^1] == 0xd9,
            "image/png" => data[12..16].SequenceEqual("IHDR"u8) && data[^8..^4].SequenceEqual("IEND"u8),
            "image/gif" => data[^1] == 0x3b && data[13..].Contains((byte)0x2c),
            "image/webp" => BinaryPrimitives.ReadUInt32LittleEndian(data[4..]) == data.Length - 8 &&
                            data[12..15].SequenceEqual("VP8"u8),
            _ => false
        };

        return valid ? new ChatImage(bytes, type) : null;
    }
}
