using FluentAssertions;
using Meta.Audio;
using Xunit;

namespace Tests.Meta.Audio;

public class DownloadAnnouncementTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(30000)]
    [InlineData(31000)]
    public void CompleteDownload_ShortOrUnknownDuration_WaitsForValidRetry(int? milliseconds)
    {
        var playlist = Guid.NewGuid();
        var state = new SongState { Playlists = [playlist] };
        state.MarkNewTrack();

        state.CompleteDownload(milliseconds is int ms ? TimeSpan.FromMilliseconds(ms) : null).Should().BeEmpty();
        state.CompleteDownload(TimeSpan.FromMilliseconds(31001)).Should().Equal(playlist);
        state.CompleteDownload(TimeSpan.FromMinutes(2)).Should().BeEmpty();
    }

    [Fact]
    public void CompleteDownload_OldTrack_DoesNotAnnounceRepair()
    {
        var state = new SongState { Playlists = [Guid.NewGuid()] };
        state.CompleteDownload(TimeSpan.FromMinutes(2)).Should().BeEmpty();
    }
}
