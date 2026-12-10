using Common;
using Infrastructure.State;
using Newtonsoft.Json;
using Shared;

namespace Meta.Images;

[GenerateSerializer]
[GrainState(Table = "image_metadata", State = "image", Lookup = "ImageMetadata", Key = GrainKeyType.Guid)]
public sealed class ImageMetadataState : IDirectStateValue
{
    [Id(0), JsonProperty] public Guid Id { get; private set; }
    [Id(1), JsonProperty] public string FileName { get; private set; } = string.Empty;
    [Id(2), JsonProperty] public long SizeBytes { get; private set; }
    [Id(3), JsonProperty] public DateTime? UploadedAtUtc { get; private set; }
    [Id(4), JsonProperty] public DateTime LastModifiedUtc { get; private set; }
    [Id(5), JsonProperty] public int? Width { get; private set; }
    [Id(6), JsonProperty] public int? Height { get; private set; }
    [Id(7), JsonProperty] public string? SourcePage { get; private set; }
    [Id(8), JsonProperty] public string? SourceImageUrl { get; private set; }
    [Id(9), JsonProperty] public string? Description { get; private set; }
    [Id(10), JsonProperty] public ImageCategory? Category { get; private set; }
    [Id(11), JsonProperty] public ImageMood? Mood { get; private set; }
    [Id(12), JsonProperty] public string Sha256 { get; private set; } = string.Empty;

    public int Version => 0;

    internal void UpdateFile(Guid id, ImageMetadataFile file)
    {
        Id = id;
        FileName = file.FileName;
        SizeBytes = file.SizeBytes;
        Sha256 = file.Sha256;
        LastModifiedUtc = file.LastModifiedUtc;
        UploadedAtUtc ??= file.UploadedAtUtc;
        SourceImageUrl ??= file.SourceImageUrl;
    }

    internal void ApplyCatalog(ImageCatalogEntry entry)
    {
        SourcePage = entry.SourcePage ?? SourcePage;
        SourceImageUrl = entry.SourceImageUrl ?? SourceImageUrl;
        Description = entry.Description ?? Description;
        Category = entry.Category ?? Category;
        Mood = entry.Mood ?? Mood;

        if (entry.Width > 0 && entry.Height > 0)
            SetResolution(entry.Width, entry.Height);
    }

    internal void SetResolution(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Width = width;
        Height = height;
    }
}
