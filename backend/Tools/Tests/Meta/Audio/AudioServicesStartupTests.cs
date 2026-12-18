using Infrastructure;
using Meta.Audio;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SoundCloudExplode;
using Tests.Fixtures;
using Xunit;

namespace Tests.Meta.Audio;

public class AudioServicesStartupTests : LifetimeTest
{
    [Fact]
    public async Task Startup_WithoutSoundCloudPlaylists_CreatesYouTubeOnlyIfMissing()
    {
        using var http = new HttpClient();
        var playlists = Substitute.For<IPlaylistsCollection>();
        var orleans = Substitute.For<IOrleans>();
        var playlist = Substitute.For<IPlaylist>();
        orleans.Grains.GetGrain<IPlaylist>(YouTubePlaylist.Id).Returns(playlist);
        var startup = new AudioServicesStartup(new SoundCloudClient("test", http), playlists,
            new PlaylistFactory(orleans), Options.Create(new AudioOptions()), NullLogger<AudioServicesStartup>.Instance);

        await startup.OnCoordinatorSetupCompleted(TestLifetime);
        playlists.ContainsKey(YouTubePlaylist.Id).Returns(true);
        await startup.OnCoordinatorSetupCompleted(TestLifetime);

        await playlist.Received(1).SetName("YouTube");
        await playlist.DidNotReceive().SetFrontendVisibility(Arg.Any<bool>());
    }
}
