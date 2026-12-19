namespace Meta.Media;

public static class ImageSignature
{
    public static string? ContentType(ReadOnlySpan<byte> header)
    {
        if (header.Length < 12)
            return null;

        if (header.StartsWith((ReadOnlySpan<byte>)[0xff, 0xd8, 0xff]))
            return "image/jpeg";

        if (header.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4e, 0x47, 13, 10, 26, 10]))
            return "image/png";

        if (header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8))
            return "image/gif";

        return header.StartsWith("RIFF"u8) && header[8..].StartsWith("WEBP"u8) ? "image/webp" : null;
    }
}
