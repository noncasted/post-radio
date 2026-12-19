namespace Meta.Images;

internal sealed record ImageCatalogEntry(
    string Sha256,
    string? SourcePage,
    string? SourceImageUrl,
    string? Description,
    ImageCategory? Category,
    ImageMood? Mood,
    int Width,
    int Height);
