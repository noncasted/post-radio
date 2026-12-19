using System.Security.Cryptography;
using System.Text;
using Common;
using Infrastructure;
using Meta.Media;

namespace Meta.Images;

public sealed class ImageMetadataService(IMediaStorage storage, IOrleans orleans)
{
    public Task<ImageMetadataState> Load(string key, ImageLocation location, CancellationToken cancellationToken) =>
        SyncFile(key, location, null, null, cancellationToken);

    public Task<ImageMetadataState> RegisterUpload(MediaImage image, string? sourceImageUrl = null) =>
        SyncFile(image.Key, ImageLocation.Active, image.LastModifiedUtc, sourceImageUrl, CancellationToken.None);

    public Task<ImageMetadataState> RecordResolution(Guid id, int width, int height) =>
        orleans.GetGrain<IImageMetadata>(id).RecordResolution(width, height);

    private async Task<ImageMetadataState> SyncFile(
        string key, ImageLocation location, DateTime? uploadedAtUtc, string? sourceImageUrl,
        CancellationToken cancellationToken)
    {
        var path = storage.GetImagePath(key, location);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.Read | FileShare.Delete, bufferSize: 64 * 1024, useAsync: true);

        var fileName = Path.GetFileName(path);
        var sha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
        var file = new ImageMetadataFile(fileName, stream.Length, File.GetLastWriteTimeUtc(stream.SafeFileHandle),
            sha256, uploadedAtUtc, sourceImageUrl);
        var id = GetImageId(fileName, sha256);
        cancellationToken.ThrowIfCancellationRequested();
        return await orleans.GetGrain<IImageMetadata>(id).SyncFile(file);
    }

    private static Guid GetImageId(string fileName, string sha256)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"post-radio/image/{sha256}/{fileName}"));
        hash[6] = (byte)((hash[6] & 0x0f) | 0x80);
        hash[8] = (byte)((hash[8] & 0x3f) | 0x80);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }
}
