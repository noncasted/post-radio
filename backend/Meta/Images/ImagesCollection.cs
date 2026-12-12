using Common;
using Common.Extensions;
using Internal;
using Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Meta.Media;

namespace Meta.Images;

public interface IImagesCollection
{
    int Count { get; }
    IReadOnlyList<MediaImage> Images { get; }

    Task Refresh();
    Task<string> GetUrl(int index);
    Task<IReadOnlyList<string>> GetUrls(int start, int count);
    IReadOnlyList<string> GetCatalogUrls();
    Task<MediaImage> Save(string fileName, Stream stream);
    Task<bool> Delete(string key, ImageLocation location = ImageLocation.Active);
    Task<int> Move(IReadOnlyCollection<string> keys, ImageLocation destination);
}

public class ImagesRefreshQueueId : IDurableQueueId
{
    public string ToRaw() => "images-collection-refresh";
}

[GenerateSerializer]
public class ImagesRefreshPayload
{
    [Id(0)] public DateTime RequestedAt { get; init; }
}

public class ImagesCollection : IImagesCollection, ICoordinatorSetupCompleted
{
    public ImagesCollection(IMediaStorage mediaStorage, IMessaging messaging, PictureGallery? gallery = null)
    {
        _mediaStorage = mediaStorage;
        _messaging = messaging;
        _gallery = gallery;
    }

    private readonly PictureGallery? _gallery;
    private readonly IMessaging _messaging;
    private readonly IMediaStorage _mediaStorage;
    private readonly ImagesRefreshQueueId _refreshQueue = new();
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    private IReadOnlyList<MediaImage> _entries = new List<MediaImage>();

    public int Count => _entries.Count;
    public IReadOnlyList<MediaImage> Images => _entries;

    public async Task OnCoordinatorSetupCompleted(IReadOnlyLifetime lifetime)
    {
        await _mediaStorage.EnsureStorage();
        await _messaging.ListenDurableQueue<ImagesRefreshPayload>(lifetime, _refreshQueue, _ => OnRefreshRequested().NoAwait());
        await OnRefreshRequested();
    }

    public async Task Refresh()
    {
        await OnRefreshRequested();
        await _messaging.PushDirectQueue(_refreshQueue, new ImagesRefreshPayload { RequestedAt = DateTime.UtcNow });
    }

    public Task<string> GetUrl(int index)
    {
        var key = _entries[index].Key;
        return Task.FromResult(_mediaStorage.GetImageUrl(key));
    }

    public Task<IReadOnlyList<string>> GetUrls(int start, int count)
    {
        var entries = _entries;

        if (entries.Count == 0 || count <= 0)
            return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

        var offset = (int)(((long)start % entries.Count + entries.Count) % entries.Count);
        var urls = new List<string>(count);

        for (var i = 0; i < count; i++)
            urls.Add(_mediaStorage.GetImageUrl(entries[(offset + i) % entries.Count].Key));

        return Task.FromResult<IReadOnlyList<string>>(urls);
    }

    public IReadOnlyList<string> GetCatalogUrls()
    {
        return _entries.Select(image => _mediaStorage.GetImageUrl(image.Key)).ToArray();
    }

    public async Task<MediaImage> Save(string fileName, Stream stream)
    {
        var image = await _mediaStorage.SaveImage(fileName, stream);
        await Refresh();
        return image;
    }

    public async Task<bool> Delete(string key, ImageLocation location = ImageLocation.Active)
    {
        var removed = await _mediaStorage.DeleteImage(key, location);
        if (removed && location == ImageLocation.Active)
            await Refresh();

        return removed;
    }

    public async Task<int> Move(IReadOnlyCollection<string> keys, ImageLocation destination)
    {
        try
        {
            return await _mediaStorage.MoveImages(keys, destination);
        }
        finally
        {
            await Refresh();
        }
    }

    private async Task OnRefreshRequested()
    {
        await _refreshLock.WaitAsync();
        try
        {
            _entries = await _mediaStorage.GetImages();
            if (_gallery != null)
                await _gallery.Refresh(_entries);
        }
        finally
        {
            _refreshLock.Release();
        }
    }
}

public static class ImagesServicesExtensions
{
    public static IHostApplicationBuilder AddImagesServices(this IHostApplicationBuilder builder)
    {
        builder.Services.AddSingleton<ImageCatalog>();
        builder.Services.AddSingleton<ImageMetadataService>();
        builder.Add<ImagesCollection>()
               .As<IImagesCollection>()
               .As<ICoordinatorSetupCompleted>();

        return builder;
    }
}
