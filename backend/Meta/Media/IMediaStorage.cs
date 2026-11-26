namespace Meta.Media;

public interface IMediaStorage
{
    Task EnsureStorage();
    Task SaveAudio(long id, Stream stream, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MediaImage>> GetImages();
    Task<IReadOnlyList<string>> GetImageKeys();
    Task<MediaImage> SaveImage(string fileName, Stream stream);
    Task<bool> DeleteImage(string key);
    Task WriteImagesArchive(Stream stream);
    string GetAudioUrl(long id);
    string GetImageUrl(string key);
    string GetAudioPath(long id);
    string GetImagePath(string key);
}
