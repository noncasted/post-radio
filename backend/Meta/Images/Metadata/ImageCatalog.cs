using System.Text.Json;
using System.Text.Json.Serialization;

namespace Meta.Images;

public sealed class ImageCatalog
{
    private readonly Dictionary<string, ImageCatalogEntry> _entries = Load();

    internal ImageCatalogEntry? Find(string sha256) => _entries.GetValueOrDefault(sha256);

    private static Dictionary<string, ImageCatalogEntry> Load()
    {
        using var stream = typeof(ImageCatalog).Assembly.GetManifestResourceStream("Meta.Images.image-catalog.json")
            ?? throw new InvalidOperationException("The image catalog resource is missing.");
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        options.Converters.Add(new JsonStringEnumConverter<ImageCategory>(allowIntegerValues: false));
        var catalog = JsonSerializer.Deserialize<CatalogDocument>(stream, options)
            ?? throw new InvalidOperationException("The image catalog is empty.");

        var entries = new Dictionary<string, ImageCatalogEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in catalog.Storage.Concat(catalog.Accepted))
            entries[entry.Sha256] = entry;

        return entries;
    }

    private sealed record CatalogDocument(ImageCatalogEntry[] Storage, ImageCatalogEntry[] Accepted);
}
