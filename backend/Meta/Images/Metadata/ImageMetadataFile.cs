namespace Meta.Images;

[GenerateSerializer]
public sealed record ImageMetadataFile(
    [property: Id(0)] string FileName,
    [property: Id(1)] long SizeBytes,
    [property: Id(2)] DateTime LastModifiedUtc,
    [property: Id(3)] string Sha256,
    [property: Id(4)] DateTime? UploadedAtUtc,
    [property: Id(5)] string? SourceImageUrl);
