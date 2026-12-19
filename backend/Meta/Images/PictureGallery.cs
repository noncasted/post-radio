using Meta.Media;
using Microsoft.Extensions.Logging;

namespace Meta.Images;

public sealed class PictureGallery(ImageMetadataService metadata, IMediaStorage storage, ILogger<PictureGallery> logger)
{
    private Dictionary<MediaImage, PublicPicture> _cache = new();

    public IReadOnlyList<PublicPicture> Pictures { get; private set; } = [];

    internal async Task Refresh(IReadOnlyList<MediaImage> images)
    {
        var next = new Dictionary<MediaImage, PublicPicture>();
        foreach (var image in images)
        {
            if (!_cache.TryGetValue(image, out var picture))
            {
                try
                {
                    var state = await metadata.Load(image.Key, ImageLocation.Active, CancellationToken.None);
                    picture = new PublicPicture(state.Id, storage.GetImageUrl(image.Key), state.SizeBytes,
                        state.Width, state.Height, state.Description);
                }
                catch (IOException error)
                {
                    logger.LogWarning(error, "Не удалось прочитать изображение {Key}", image.Key);
                    continue;
                }
            }

            next.Add(image, picture);
        }

        _cache = next;
        Pictures = next.Values.ToArray();
    }
}
