using System.IO.Compression;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Meta.Media;

public class MediaStorage : IMediaStorage
{
    public MediaStorage(IOptions<MediaStorageOptions> options, ILogger<MediaStorage> logger)
    {
        _rootPath = Path.GetFullPath(options.Value.RootPath);
        _audioPath = Path.Combine(_rootPath, AudioDirectoryName);
        _imagesPath = Path.Combine(_rootPath, ImagesDirectoryName);
        _archivedImagesPath = Path.Combine(_imagesPath, "archive");
        _logger = logger;
    }

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".avif",
        ".bmp",
        ".gif",
        ".heic",
        ".jpeg",
        ".jpg",
        ".png",
        ".svg",
        ".webp"
    };

    private const string AudioDirectoryName = "audio";
    private const string ImagesDirectoryName = "images";
    private const string AudioExtension = ".mp3";

    private readonly string _audioPath;
    private readonly string _imagesPath;
    private readonly string _archivedImagesPath;
    private readonly ILogger<MediaStorage> _logger;
    private readonly SemaphoreSlim _imageOperations = new(1, 1);
    private readonly string _rootPath;
    private bool _loggedRootPath;

    public Task EnsureStorage()
    {
        Directory.CreateDirectory(_audioPath);
        Directory.CreateDirectory(_archivedImagesPath);

        if (!_loggedRootPath)
        {
            _logger.LogInformation("[MediaStorage] Root directory: {RootPath}", _rootPath);
            _loggedRootPath = true;
        }

        return Task.CompletedTask;
    }

    public async Task SaveAudio(long id, Stream stream, CancellationToken cancellationToken = default)
    {
        await EnsureStorage();

        var path = GetAudioPath(id);
        var tempPath = Path.Combine(_audioPath, $"{id}.{Guid.NewGuid():N}.tmp");

        try
        {
            await using (var file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 1024 * 128, useAsync: true))
            {
                await stream.CopyToAsync(file, cancellationToken);
                await file.FlushAsync(cancellationToken);
            }

            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);

            throw;
        }
    }

    public async Task<IReadOnlyList<MediaImage>> GetImages(ImageLocation location = ImageLocation.Active)
    {
        await EnsureStorage();

        return new DirectoryInfo(GetImagesPath(location)).EnumerateFiles()
                        .Where(file => IsSupportedImagePath(file.Name) && file.Exists)
                        .Select(ToMediaImage)
                        .OrderBy(image => image.FileName, StringComparer.OrdinalIgnoreCase)
                        .ToList();
    }

    public async Task<IReadOnlyList<string>> GetImageKeys()
    {
        var images = await GetImages();
        return images.Select(image => image.Key).ToList();
    }

    public async Task<MediaImage> SaveImage(string fileName, Stream stream)
    {
        await EnsureStorage();

        var safeFileName = NormalizeImageFileName(fileName);
        var tempPath = Path.Combine(_imagesPath, $"{Guid.NewGuid():N}.tmp");

        try
        {
            await using (var file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 1024 * 128, useAsync: true))
                await stream.CopyToAsync(file);

            await _imageOperations.WaitAsync();
            try
            {
                var path = GetAvailableImagePath(safeFileName);
                File.Move(tempPath, path);
                return ToMediaImage(new FileInfo(path));
            }
            finally
            {
                _imageOperations.Release();
            }
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    public async Task<bool> DeleteImage(string key, ImageLocation location = ImageLocation.Active)
    {
        await EnsureStorage();

        await _imageOperations.WaitAsync();
        try
        {
            var path = GetImagePath(key, location);
            if (!File.Exists(path))
                return false;

            File.Delete(path);
            return true;
        }
        finally
        {
            _imageOperations.Release();
        }
    }

    public async Task<int> MoveImages(IReadOnlyCollection<string> keys, ImageLocation destination)
    {
        await EnsureStorage();
        var source = destination == ImageLocation.Archive ? ImageLocation.Active : ImageLocation.Archive;

        await _imageOperations.WaitAsync();
        try
        {
            var moved = 0;
            foreach (var key in keys)
            {
                var sourcePath = GetImagePath(key, source);
                if (!File.Exists(sourcePath))
                    continue;

                File.Move(sourcePath, GetImagePath(key, destination));
                moved++;
            }

            return moved;
        }
        finally
        {
            _imageOperations.Release();
        }
    }

    public async Task WriteImagesArchive(Stream stream, ImageLocation location = ImageLocation.Active)
    {
        var images = await GetImages(location);

        using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        foreach (var image in images)
        {
            var path = GetImagePath(image.Key, location);
            if (!File.Exists(path))
                continue;

            var entry = archive.CreateEntry(image.FileName, CompressionLevel.Fastest);
            await using var entryStream = entry.Open();
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 1024 * 128, useAsync: true);
            await file.CopyToAsync(entryStream);
        }
    }

    public string GetAudioUrl(long id) => $"/api/radio/media/audio/{id}";

    // Use a different cache key from responses served before archiving was available.
    public string GetImageUrl(string key) => $"/api/radio/media/images/{Uri.EscapeDataString(SafeFileName(key))}?v=2";

    public string GetAudioPath(long id) => Path.Combine(_audioPath, $"{id}{AudioExtension}");

    public string GetImagePath(string key, ImageLocation location = ImageLocation.Active) =>
        Path.Combine(GetImagesPath(location), SafeFileName(key));

    private string GetImagesPath(ImageLocation location) => location switch
    {
        ImageLocation.Active => _imagesPath,
        ImageLocation.Archive => _archivedImagesPath,
        _ => throw new ArgumentOutOfRangeException(nameof(location))
    };

    private static bool IsSupportedImagePath(string path)
    {
        return ImageExtensions.Contains(Path.GetExtension(path));
    }

    private string GetAvailableImagePath(string safeFileName)
    {
        var baseName = Path.GetFileNameWithoutExtension(safeFileName);
        var extension = Path.GetExtension(safeFileName);
        var candidate = safeFileName;

        for (var suffix = 1; File.Exists(GetImagePath(candidate)) ||
                             File.Exists(GetImagePath(candidate, ImageLocation.Archive)); suffix++)
            candidate = $"{baseName}-{suffix}{extension}";

        return GetImagePath(candidate);
    }

    private static string NormalizeImageFileName(string fileName)
    {
        var safeFileName = SafeFileName(fileName);
        if (string.IsNullOrWhiteSpace(safeFileName))
            throw new InvalidOperationException("Image file name is empty.");

        if (!IsSupportedImagePath(safeFileName))
            throw new InvalidOperationException($"Unsupported image file type: {safeFileName}");

        return safeFileName;
    }

    private static string SafeFileName(string key) => Path.GetFileName(key);

    private static MediaImage ToMediaImage(FileInfo info)
    {
        return new MediaImage(info.Name, info.Name, info.Length, info.LastWriteTimeUtc);
    }
}
