namespace Meta.Audio;

public sealed record TrackCheck(string? Url, string Status, long? Id = null, string? Author = null,
    string? Title = null, long? DurationMs = null)
{
    public bool Available => Status == "available" ||
        (Status == "loaded" && DurationMs > AudioTrackValidation.MinimumPlayableDuration.TotalMilliseconds);
}
