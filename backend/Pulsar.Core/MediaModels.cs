namespace Pulsar.Core;

public sealed record MediaSessionSummary(
    string SessionId,
    string SourceAppId,
    string SourceAppLabel,
    string? Title,
    string? Artist,
    string Playback,
    bool IsCurrent)
{
    public string DisplayLabel
    {
        get
        {
            string track = string.IsNullOrWhiteSpace(Title) ? "No title" : Title;
            string activeTag = IsCurrent ? " [Active]" : string.Empty;
            return $"{SourceAppLabel} · {track} ({Playback}){activeTag}";
        }
    }
}

public sealed record MediaStateSnapshot(
    MediaData Media,
    IReadOnlyList<MediaSessionSummary> AvailableSessions,
    string? SelectedSessionId,
    DateTimeOffset SampledAt);

public static class MediaTimelineHelper
{
    public static readonly MediaData NoSessionData = new(
        MediaAvailability.NoSession,
        SessionId: null,
        Title: null,
        Artist: null,
        SourceApp: null,
        PlaybackState.Unknown,
        PositionMs: null,
        DurationMs: null,
        Rate: null,
        CanPrevious: false,
        CanPlay: false,
        CanPause: false,
        CanNext: false,
        Album: null);

    public static readonly MediaData UnavailableData = new(
        MediaAvailability.Unavailable,
        SessionId: null,
        Title: null,
        Artist: null,
        SourceApp: null,
        PlaybackState.Unknown,
        PositionMs: null,
        DurationMs: null,
        Rate: null,
        CanPrevious: false,
        CanPlay: false,
        CanPause: false,
        CanNext: false,
        Album: null);

    public static long? ProjectPositionMs(
        long? rawPositionMs,
        long? durationMs,
        double? rate,
        DateTimeOffset? lastUpdatedTime,
        DateTimeOffset sampledAt,
        string playback)
    {
        if (rawPositionMs is null || rawPositionMs.Value < 0)
            return null;

        double projected = rawPositionMs.Value;

        if (string.Equals(playback, PlaybackState.Playing, StringComparison.Ordinal)
            && lastUpdatedTime.HasValue
            && lastUpdatedTime.Value > DateTimeOffset.MinValue
            && rate.HasValue
            && double.IsFinite(rate.Value)
            && rate.Value > 0)
        {
            double elapsedMs = (sampledAt - lastUpdatedTime.Value).TotalMilliseconds;
            if (elapsedMs > 0 && elapsedMs < TimeSpan.FromHours(12).TotalMilliseconds)
            {
                projected += elapsedMs * rate.Value;
            }
        }

        if (durationMs.HasValue && durationMs.Value > 0)
        {
            projected = Math.Clamp(projected, 0.0, durationMs.Value);
        }
        else if (projected < 0)
        {
            projected = 0;
        }

        return (long)Math.Round(projected);
    }

    public static string? NormalizeOptionalText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return value.Trim();
    }

    public static string? FormatSourceAppName(string? sourceAppUserModelId)
    {
        if (string.IsNullOrWhiteSpace(sourceAppUserModelId))
            return null;

        string raw = sourceAppUserModelId.Trim();
        string lower = raw.ToLowerInvariant();

        if (lower.Contains("spotify", StringComparison.Ordinal))
            return "Spotify";
        if (lower.Contains("msedge", StringComparison.Ordinal) || lower.Contains("microsoftedge", StringComparison.Ordinal))
            return "Microsoft Edge";
        if (lower.Contains("chrome", StringComparison.Ordinal))
            return "Google Chrome";
        if (lower.Contains("firefox", StringComparison.Ordinal))
            return "Mozilla Firefox";
        if (lower.Contains("brave", StringComparison.Ordinal))
            return "Brave";
        if (lower.Contains("opera", StringComparison.Ordinal))
            return "Opera";
        if (lower.Contains("zunemusic", StringComparison.Ordinal))
            return "Windows Media Player";
        if (lower.Contains("vlc", StringComparison.Ordinal))
            return "VLC";
        if (lower.Contains("foobar2000", StringComparison.Ordinal))
            return "foobar2000";
        if (lower.Contains("itunes", StringComparison.Ordinal) || lower.Contains("applemusic", StringComparison.Ordinal))
            return "Apple Music";
        if (lower.Contains("tidal", StringComparison.Ordinal))
            return "TIDAL";
        if (lower.Contains("youtubemusic", StringComparison.Ordinal))
            return "YouTube Music";

        if (raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return raw[..^4];

        int bang = raw.IndexOf('!');
        if (bang > 0)
        {
            string family = raw[..bang];
            int underscore = family.IndexOf('_');
            if (underscore > 0)
                return family[..underscore];
            return family;
        }

        return raw;
    }
}
