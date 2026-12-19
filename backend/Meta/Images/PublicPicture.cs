namespace Meta.Images;

public sealed record PublicPicture(Guid Id, string Url, long SizeBytes, int? Width, int? Height, string? Description);
