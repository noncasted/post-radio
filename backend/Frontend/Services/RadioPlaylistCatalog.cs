using System.Net.Http.Json;
using System.Text.Json;
using Frontend.Shared;
using Microsoft.Extensions.Logging;

namespace Frontend.Services;

public sealed class RadioPlaylistCatalog(
    IHttpClientFactory clients,
    ILogger<RadioPlaylistCatalog> logger)
{
    public async Task<PlaylistDto[]?> GetPlaylists(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(1));

        try
        {
            using var client = clients.CreateClient("meta");
            return await client.GetFromJsonAsync<PlaylistDto[]>("/api/radio/playlists", timeout.Token);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested
                                      && error is HttpRequestException or JsonException or OperationCanceledException)
        {
            logger.LogWarning(error, "Could not render the radio playlists");
            return null;
        }
    }
}
