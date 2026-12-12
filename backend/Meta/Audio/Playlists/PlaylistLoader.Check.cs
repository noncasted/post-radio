using SoundCloudExplode.Exceptions;
using SoundCloudExplode.Tracks;

namespace Meta.Audio;

public partial class PlaylistLoader
{
    private const int MaxCheckBytes = 80 * 1024 * 1024;

    internal static string? TrackUrl(string? input)
    {
        if (input is not { Length: > 0 and <= 2048 } ||
            !Uri.TryCreate(input, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
            uri.Host is not ("soundcloud.com" or "www.soundcloud.com" or "m.soundcloud.com"))
            return null;

        var parts = uri.AbsolutePath.Trim('/').Split('/');
        if (parts.Length != 2 || parts[1] == "sets" ||
            parts.Any(s => s.Length == 0 || !s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
            return null;

        return $"https://soundcloud.com/{parts[0]}/{parts[1]}";
    }

    public async Task<TrackCheck> Check(string? input, CancellationToken cancellationToken)
    {
        var url = TrackUrl(input);
        if (url == null)
            return new TrackCheck(null, "invalid_url");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        Track? track = null;
        TrackCheck Result(string status, TimeSpan? duration = null) =>
            new(url, status, track?.Id, track?.PublisherMetadata?.Artist, track?.Title, ToDurationMs(duration));

        try
        {
            track = await _soundCloud.Tracks.GetAsync(url, ct);
            if (track == null)
                return Result("not_found");
            if (SoundCloudTrackPolicy.IsSnippedTrack(track))
                return Result("preview");
            if (SelectProgressiveTranscoding(track) == null)
                return Result("no_progressive");

            using var response = await OpenAudio(track, ct);
            if (response.Content.Headers.ContentLength > MaxCheckBytes)
                return Result("too_large");

            await response.Content.LoadIntoBufferAsync(MaxCheckBytes, ct);
            var duration = AudioDurationReader.TryReadDuration(await response.Content.ReadAsByteArrayAsync(ct));
            if (duration == null)
                return Result("invalid_audio");
            if (duration <= AudioTrackValidation.MinimumPlayableDuration)
                return Result("too_short", duration);
            if (GetTrackDurationMs(track) is long expected &&
                duration.Value.TotalMilliseconds + DurationTolerance.TotalMilliseconds < expected)
                return Result("incomplete", duration);

            return Result("available", duration);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result("timeout");
        }
        catch (TrackUnavailableException)
        {
            return Result("unavailable");
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return Result("check_failed");
        }
    }

    private async Task<HttpResponseMessage> OpenAudio(Track track, CancellationToken cancellationToken)
    {
        var mediaUrl = await GetDownloadUrlAsync(track, cancellationToken);
        if (string.IsNullOrWhiteSpace(mediaUrl))
            throw new TrackUnavailableException("SoundCloud download URL not found");

        var response = await _http.GetAsync(mediaUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.IsSuccessStatusCode)
            return response;

        response.Dispose();
        throw new HttpRequestException($"SoundCloud HTTP {(int)response.StatusCode}");
    }
}
