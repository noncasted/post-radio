using Microsoft.Extensions.Options;

namespace Meta.Media;

public sealed class SuggestionInbox(IOptions<MediaStorageOptions> options)
{
    private readonly string _root = Path.GetFullPath(Path.Combine(options.Value.RootPath, "suggestions"));

    public string? CreatePath(string kind, int limit)
    {
        var directory = Directory.CreateDirectory(_root);
        var count = 0;
        long bytes = limit;
        foreach (var file in directory.EnumerateFiles())
        {
            if (file.Extension == ".tmp" || !file.Exists)
                continue;

            bytes += file.Length;
            if (++count >= 5000 || bytes > 1024L * 1024 * 1024)
                return null;
        }

        return Path.Combine(_root, $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{kind}-{Guid.NewGuid():N}");
    }

    public FileInfo[] List()
    {
        if (!Directory.Exists(_root))
            return [];

        return new DirectoryInfo(_root).EnumerateFiles()
            .Where(file => IsSuggestion(file.Name) && file.Exists)
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ToArray();
    }

    public string? MediaPath(string name)
    {
        if (!IsSuggestion(name) || name.EndsWith(".txt", StringComparison.Ordinal))
            return null;

        var path = Path.Combine(_root, name);
        return File.Exists(path) ? path : null;
    }

    public void Delete(string name)
    {
        if (!IsSuggestion(name))
            throw new ArgumentException("Invalid suggestion name.", nameof(name));

        File.Delete(Path.Combine(_root, name));
    }

    private static bool IsSuggestion(string name)
    {
        return Path.GetFileName(name) == name &&
               Path.GetExtension(name) is ".jpg" or ".png" or ".webp" or ".txt";
    }
}
