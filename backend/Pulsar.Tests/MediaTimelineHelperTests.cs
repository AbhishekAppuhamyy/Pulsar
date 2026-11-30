using Pulsar.Core;
using Xunit;

namespace Pulsar.Tests;

public sealed class MediaTimelineHelperTests
{
    [Fact]
    public void ProjectPositionAdvancesWhilePlayingAndClampsToDuration()
    {
        var updated = new DateTimeOffset(2026, 11, 30, 18, 0, 0, TimeSpan.Zero);
        var sampled = updated.AddSeconds(5);

        long? projected = MediaTimelineHelper.ProjectPositionMs(
            rawPositionMs: 40_000,
            durationMs: 200_000,
            rate: 1.0,
            lastUpdatedTime: updated,
            sampledAt: sampled,
            playback: PlaybackState.Playing);
        Assert.Equal(45_000, projected);

        long? clamped = MediaTimelineHelper.ProjectPositionMs(
            rawPositionMs: 198_000,
            durationMs: 200_000,
            rate: 1.0,
            lastUpdatedTime: updated,
            sampledAt: sampled,
            playback: PlaybackState.Playing);
        Assert.Equal(200_000, clamped);

        // Indeterminate duration allows advancing without clamping
        long? indeterminate = MediaTimelineHelper.ProjectPositionMs(
            rawPositionMs: 10_000,
            durationMs: null,
            rate: 1.0,
            lastUpdatedTime: updated,
            sampledAt: sampled,
            playback: PlaybackState.Playing);
        Assert.Equal(15_000, indeterminate);
    }

    [Theory]
    [InlineData(PlaybackState.Paused)]
    [InlineData(PlaybackState.Stopped)]
    [InlineData(PlaybackState.Unknown)]
    public void ProjectPositionDoesNotAdvanceWhenNotPlaying(string playbackState)
    {
        var updated = new DateTimeOffset(2026, 11, 30, 18, 0, 0, TimeSpan.Zero);
        var sampled = updated.AddSeconds(10);

        long? projected = MediaTimelineHelper.ProjectPositionMs(
            rawPositionMs: 40_000,
            durationMs: 200_000,
            rate: 1.0,
            lastUpdatedTime: updated,
            sampledAt: sampled,
            playback: playbackState);
        Assert.Equal(40_000, projected);
    }

    [Theory]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
    [InlineData("msedge.exe", "Microsoft Edge")]
    [InlineData("Chrome", "Google Chrome")]
    [InlineData("vlc.exe", "VLC")]
    [InlineData("CustomPlayer.exe", "CustomPlayer")]
    public void FormatSourceAppNameResolvesFriendlyLabels(string rawId, string expected)
    {
        Assert.Equal(expected, MediaTimelineHelper.FormatSourceAppName(rawId));
    }

    [Fact]
    public void NoSessionAndUnavailableStatesDisableAllControlsAndClearMetadata()
    {
        Assert.Equal(MediaAvailability.NoSession, MediaTimelineHelper.NoSessionData.Availability);
        Assert.Null(MediaTimelineHelper.NoSessionData.SessionId);
        Assert.Null(MediaTimelineHelper.NoSessionData.Title);
        Assert.False(MediaTimelineHelper.NoSessionData.CanPrevious);
        Assert.False(MediaTimelineHelper.NoSessionData.CanPlay);
        Assert.False(MediaTimelineHelper.NoSessionData.CanPause);
        Assert.False(MediaTimelineHelper.NoSessionData.CanNext);

        Assert.Equal(MediaAvailability.Unavailable, MediaTimelineHelper.UnavailableData.Availability);
        Assert.False(MediaTimelineHelper.UnavailableData.CanPlay);
    }
}
