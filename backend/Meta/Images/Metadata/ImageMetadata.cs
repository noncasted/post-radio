using Infrastructure;
using Infrastructure.State;

namespace Meta.Images;

public sealed class ImageMetadata([State] State<ImageMetadataState> state, ImageCatalog catalog)
    : Grain, IImageMetadata
{
    public async Task<ImageMetadataState> SyncFile(ImageMetadataFile file)
    {
        var current = await state.ReadValue();
        var entry = catalog.Find(file.Sha256);
        var needsUpdate = current.Id == Guid.Empty || current.LastModifiedUtc != file.LastModifiedUtc
            || current.UploadedAtUtc == null && file.UploadedAtUtc != null
            || current.SourceImageUrl == null && file.SourceImageUrl != null
            || entry != null && HasCatalogChanges(current, entry);

        if (!needsUpdate)
            return current;

        current.UpdateFile(this.GetPrimaryKey(), file);
        if (entry != null)
            current.ApplyCatalog(entry);

        await state.Write();
        return current;
    }

    public async Task<ImageMetadataState> RecordResolution(int width, int height)
    {
        var current = await state.ReadValue();
        if (current.Id == Guid.Empty)
            throw new InvalidOperationException("The image metadata has not been initialized.");

        if (current.Width == null)
        {
            current.SetResolution(width, height);
            await state.Write();
        }

        return current;
    }

    private static bool HasCatalogChanges(ImageMetadataState current, ImageCatalogEntry entry)
    {
        return entry.SourcePage != null && entry.SourcePage != current.SourcePage
            || entry.SourceImageUrl != null && entry.SourceImageUrl != current.SourceImageUrl
            || entry.Description != null && entry.Description != current.Description
            || entry.Category != null && entry.Category != current.Category
            || entry.Mood != null && entry.Mood != current.Mood
            || entry.Width > 0 && entry.Height > 0 && (entry.Width != current.Width || entry.Height != current.Height);
    }
}
