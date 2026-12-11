using Meta.Media;
using Microsoft.JSInterop;

namespace Console.Radio;

public partial class Images
{
    private const int ReferenceImageWidth = 1280;
    private const int ReferenceImageHeight = 720;
    private const int MinimumImageFitPercent = 98;
    private const int ResolutionBatchSize = 12;

    private readonly Dictionary<MediaImage, ImageResolution> _resolutions = new();
    private ImageLocation _location = ImageLocation.Active;
    private bool _isMoving;
    private bool _isCheckingResolutions;

    private bool IsArchive => _location == ImageLocation.Archive;
    private bool IsBusy => _isUploading || _isPasting || _isMoving || _isCheckingResolutions;
    private string MoveIcon => IsArchive ? "archive-restore" : "archive";
    private string MoveLabel => IsArchive ? "Restore" : "Move to archive";

    private async Task ShowImages(ImageLocation location)
    {
        if (IsBusy || _location == location)
            return;

        _error = string.Empty;
        try
        {
            var images = await ReadImages(location);
            _location = location;
            _selectedImage = null;
            _page = 0;
            ExitSelectionMode();
            ApplyImages(images);
        }
        catch (Exception ex)
        {
            _error = $"[Images] Could not open {location}: {ex.Message}";
            ToastService.Error(_error, "Error");
        }
    }

    private async Task ReloadCurrentImages()
    {
        ApplyImages(await ReadImages(_location));
    }

    private Task<IReadOnlyList<MediaImage>> ReadImages(ImageLocation location)
    {
        return location == ImageLocation.Archive
            ? Storage.GetImages(ImageLocation.Archive)
            : Task.FromResult(Collection.Images);
    }

    private async Task SelectBelowMinimumResolution()
    {
        if (IsBusy || IsArchive)
            return;

        _isCheckingResolutions = true;
        _error = string.Empty;
        var matches = new List<string>();
        var unreadable = 0;

        try
        {
            _resolutions.Clear();
            var rasterImages = _images.Where(image => !image.FileName.EndsWith(".svg", StringComparison.OrdinalIgnoreCase));
            foreach (var images in rasterImages.Chunk(ResolutionBatchSize))
            {
                var urls = images.Select(GetImageUrl).ToArray();
                var resolutions = await JS.InvokeAsync<ImageResolution?[]>("readImageResolutions", (object)urls);
                for (var index = 0; index < images.Length; index++)
                {
                    if (resolutions[index] is not { Width: > 0, Height: > 0 } resolution)
                    {
                        unreadable++;
                        continue;
                    }

                    var image = images[index];
                    _resolutions[image] = resolution;
                    // A frame fitted with its aspect ratio intact reaches at least one edge of the reference area.
                    if (resolution.Width * 100L < ReferenceImageWidth * MinimumImageFitPercent &&
                        resolution.Height * 100L < ReferenceImageHeight * MinimumImageFitPercent)
                        matches.Add(image.Key);
                }
            }

            if (matches.Count > 0)
            {
                EnterSelectionMode();
                _selectedImageKeys.UnionWith(matches);
            }
            else if (unreadable == 0)
            {
                ToastService.Success("All active images meet the resolution threshold for their aspect ratio.", "Images");
            }

            if (unreadable > 0)
            {
                _error = $"Could not read the resolution of {unreadable} image(s).";
                ToastService.Warning(_error, "Images");
            }
        }
        catch (Exception ex)
        {
            _error = $"[Images] Could not check image resolutions: {ex.Message}";
            ToastService.Error(_error, "Error");
        }
        finally
        {
            _isCheckingResolutions = false;
        }
    }

    private Task MoveSelection() => MoveImages(GetSelectedImages());

    private Task MoveSelected() => _selectedImage is { } image ? MoveImages([image]) : Task.CompletedTask;

    private async Task MoveImages(IReadOnlyCollection<MediaImage> images)
    {
        if (IsBusy || images.Count == 0)
            return;

        _isMoving = true;
        _error = string.Empty;
        var destination = IsArchive ? ImageLocation.Active : ImageLocation.Archive;
        try
        {
            var moved = await Collection.Move(images.Select(image => image.Key).ToArray(), destination);
            _selectedImage = null;
            ExitSelectionMode();
            await ReloadCurrentImages();

            var action = destination == ImageLocation.Archive ? "Archived" : "Restored";
            if (moved == images.Count)
                ToastService.Success($"{action} {moved} image(s).", "Images");
            else
                ToastService.Warning($"{action} {moved} of {images.Count} image(s). The others were already moved or removed.", "Images");
        }
        catch (Exception ex)
        {
            _error = $"[Images] Could not move images: {ex.Message}";
            ToastService.Error(_error, "Error");
            _selectedImage = null;
            await ReloadCurrentImages();
        }
        finally
        {
            _isMoving = false;
        }
    }

    private string ArchiveQuery(char separator) => IsArchive ? $"{separator}archived=true" : "";

    private string? GetResolutionLabel(MediaImage image)
    {
        return _resolutions.TryGetValue(image, out var resolution)
            ? $"{resolution.Width} × {resolution.Height}"
            : null;
    }

    private sealed record ImageResolution(int Width, int Height);
}
