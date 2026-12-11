namespace Meta.Images;

public interface IImageMetadata : IGrainWithGuidKey
{
    Task<ImageMetadataState> SyncFile(ImageMetadataFile file);
    Task<ImageMetadataState> RecordResolution(int width, int height);
}
