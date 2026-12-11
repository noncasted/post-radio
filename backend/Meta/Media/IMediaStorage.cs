namespace Meta.Media;

public interface IMediaStorage
{
    Task EnsureStorage();
    Task SaveAudio(long id, Stream stream, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MediaImage>> GetImages(ImageLocation location = ImageLocation.Active);
    Task<IReadOnlyList<string>> GetImageKeys();
    Task<MediaImage> SaveImage(string fileName, Stream stream);
    Task<bool> DeleteImage(string key, ImageLocation location = ImageLocation.Active);
    Task<int> MoveImages(IReadOnlyCollection<string> keys, ImageLocation destination);
    Task WriteImagesArchive(Stream stream, ImageLocation location = ImageLocation.Active);
    string GetAudioUrl(long id);
    string GetImageUrl(string key);
    string GetAudioPath(long id);
    string GetImagePath(string key, ImageLocation location = ImageLocation.Active);
}
