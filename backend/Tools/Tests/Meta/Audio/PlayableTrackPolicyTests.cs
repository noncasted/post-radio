using FluentAssertions;
using Meta.Audio;
using Xunit;

namespace Tests.Meta.Audio;

public class PlayableTrackPolicyTests
{
    [Theory]
    [InlineData(true, true, 41_000L, true)]
    [InlineData(true, true, 31_000L, true)]
    [InlineData(true, false, 41_000L, false)]
    [InlineData(false, true, 41_000L, false)]
    [InlineData(true, true, 30_000L, false)]
    [InlineData(true, true, null, false)]
    public void BackendPlaybackGateRejectsInvalidOrShortTracks(bool isLoaded, bool isValid, long? durationMs, bool expected)
    {
        AudioTrackValidation.IsPlayableAudio(isLoaded, isValid, durationMs).Should().Be(expected);
    }

    [Theory]
    [InlineData(true, true, 41_000L, false)]
    [InlineData(true, true, 31_000L, false)]
    [InlineData(true, false, 41_000L, true)]
    [InlineData(false, true, 41_000L, false)]
    [InlineData(true, true, 30_000L, true)]
    [InlineData(true, true, null, true)]
    [InlineData(false, false, null, true)]
    [InlineData(false, true, null, false)]
    public void InvalidPlaybackCandidateIncludesLoadedShortTracks(
        bool isLoaded,
        bool isValid,
        long? durationMs,
        bool expected)
    {
        AudioTrackValidation.IsInvalidPlaybackCandidate(isLoaded, isValid, durationMs).Should().Be(expected);
    }

    [Fact]
    public void OverriddenImportIsNeverALoadCandidate()
    {
        AudioTrackValidation.IsLoadCandidate(false, false, null, isLoadingOverridden: true)
                            .Should()
                            .BeFalse();
        AudioTrackValidation.IsLoadCandidate(true, false, 10_000L, isLoadingOverridden: true)
                            .Should()
                            .BeFalse();
        AudioTrackValidation.IsLoadCandidate(true, true, 41_000L, isLoadingOverridden: true)
                            .Should()
                            .BeFalse();
    }

    [Fact]
    public void NonOverriddenUnplayableTrackIsALoadCandidate()
    {
        AudioTrackValidation.IsLoadCandidate(false, false, null)
                            .Should()
                            .BeTrue();
        AudioTrackValidation.IsLoadCandidate(true, true, 30_000L)
                            .Should()
                            .BeTrue();
        AudioTrackValidation.IsLoadCandidate(true, true, 41_000L)
                            .Should()
                            .BeFalse();
    }

    [Fact]
    public void LoadingOverriddenExceptionIdentifiesTheSongAndBlocksReplace()
    {
        var exception = new SongLoadingOverriddenException(1820897418);

        exception.SongId.Should().Be(1820897418);
        exception.Message.Should().Contain("1820897418");
        exception.Message.Should().Contain("overridden");
    }
}
