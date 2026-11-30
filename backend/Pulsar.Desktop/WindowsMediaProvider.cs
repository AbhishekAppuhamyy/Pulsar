using Pulsar.Core;
using Windows.Media.Control;

namespace Pulsar.Desktop;

public sealed class WindowsMediaProvider : IAsyncDisposable
{
    private readonly Lock _stateGate = new();
    private readonly SemaphoreSlim _operationLock = new(1, 1);
    private readonly TimeProvider _timeProvider;
    private readonly MediaSessionIdentityTracker _identityTracker = new();

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _subscribedSession;
    private string? _subscribedSessionId;
    private string? _preferredSessionId;
    private MediaStateSnapshot _latest;
    private CancellationTokenSource? _cts;
    private Task? _positionCorrectionTask;
    private bool _initialized;
    private bool _disposed;

    public WindowsMediaProvider(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _latest = new MediaStateSnapshot(
            MediaTimelineHelper.NoSessionData,
            Array.Empty<MediaSessionSummary>(),
            SelectedSessionId: null,
            _timeProvider.GetUtcNow());
    }

    public event Action<MediaStateSnapshot>? MediaStateChanged;

    public MediaStateSnapshot Latest
    {
        get { lock (_stateGate) return _latest; }
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _operationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized || _disposed)
                return;

            try
            {
                _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync()
                    .AsTask(cancellationToken)
                    .ConfigureAwait(false);
                _manager.CurrentSessionChanged += OnManagerSessionsChanged;
                _manager.SessionsChanged += OnManagerSessionsChanged;
                _initialized = true;
            }
            catch
            {
                UpdateLatest(new MediaStateSnapshot(
                    MediaTimelineHelper.UnavailableData,
                    Array.Empty<MediaSessionSummary>(),
                    SelectedSessionId: null,
                    _timeProvider.GetUtcNow()));
                return;
            }
        }
        finally
        {
            _operationLock.Release();
        }

        await RefreshAsync(cancellationToken).ConfigureAwait(false);

        lock (_stateGate)
        {
            if (!_disposed && _cts is null)
            {
                _cts = new CancellationTokenSource();
                _positionCorrectionTask = Task.Run(() => RunPositionCorrectionLoopAsync(_cts.Token), CancellationToken.None);
            }
        }
    }

    public void SelectSession(string? sessionId)
    {
        lock (_stateGate)
        {
            _preferredSessionId = string.IsNullOrWhiteSpace(sessionId) || string.Equals(sessionId, "auto", StringComparison.OrdinalIgnoreCase)
                ? null
                : sessionId;
        }

        _ = Task.Run(() => RefreshAsync(CancellationToken.None));
    }

    public async Task<MediaStateSnapshot> RefreshAsync(CancellationToken cancellationToken = default)
    {
        await _operationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed)
                return Latest;

            if (_manager is null)
            {
                var unavailable = new MediaStateSnapshot(
                    MediaTimelineHelper.UnavailableData,
                    Array.Empty<MediaSessionSummary>(),
                    SelectedSessionId: null,
                    _timeProvider.GetUtcNow());
                UpdateLatest(unavailable);
                return unavailable;
            }

            IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions;
            GlobalSystemMediaTransportControlsSession? currentSession;
            try
            {
                sessions = _manager.GetSessions();
                currentSession = _manager.GetCurrentSession();
            }
            catch
            {
                var unavailable = new MediaStateSnapshot(
                    MediaTimelineHelper.UnavailableData,
                    Array.Empty<MediaSessionSummary>(),
                    SelectedSessionId: null,
                    _timeProvider.GetUtcNow());
                UpdateLatest(unavailable);
                return unavailable;
            }

            string[] appIds = new string[sessions.Count];
            for (int i = 0; i < sessions.Count; i++)
                appIds[i] = SafeSourceAppId(sessions[i]);

            IReadOnlyList<string> sessionIds = _identityTracker.SyncAndAssignIds(appIds);

            int currentIndex = await ResolveCurrentSessionIndexAsync(sessions, appIds, currentSession).ConfigureAwait(false);

            var summaries = new List<MediaSessionSummary>(sessions.Count);
            int selectedIndex = -1;
            string? preferredId;
            lock (_stateGate) preferredId = _preferredSessionId;

            for (int i = 0; i < sessions.Count; i++)
            {
                GlobalSystemMediaTransportControlsSession session = sessions[i];
                string id = sessionIds[i];
                bool isCurrent = i == currentIndex;

                (string? title, string? artist, string? _) = await ReadPropertiesSafeAsync(session).ConfigureAwait(false);
                string playback = MapPlaybackStatus(ReadPlaybackInfoSafe(session));
                string appLabel = MediaTimelineHelper.FormatSourceAppName(appIds[i]) ?? "Unknown app";

                summaries.Add(new MediaSessionSummary(id, appIds[i], appLabel, title, artist, playback, isCurrent));

                if (!string.IsNullOrEmpty(preferredId) && string.Equals(id, preferredId, StringComparison.Ordinal))
                    selectedIndex = i;
            }

            // If a manually selected session closed, fall back cleanly to Windows' active session.
            if (selectedIndex < 0)
            {
                if (!string.IsNullOrEmpty(preferredId))
                {
                    lock (_stateGate) _preferredSessionId = null;
                }

                selectedIndex = currentIndex >= 0 ? currentIndex : (sessions.Count > 0 ? 0 : -1);
            }

            GlobalSystemMediaTransportControlsSession? selected = selectedIndex >= 0 ? sessions[selectedIndex] : null;
            string? selectedId = selectedIndex >= 0 ? sessionIds[selectedIndex] : null;
            UpdateSubscribedSession(selected, selectedId);

            DateTimeOffset sampledAt = _timeProvider.GetUtcNow();
            MediaData mediaData = selected is null || selectedId is null
                ? MediaTimelineHelper.NoSessionData
                : await BuildMediaDataAsync(selected, selectedId, sampledAt).ConfigureAwait(false);

            var snapshot = new MediaStateSnapshot(mediaData, summaries, selectedId, sampledAt);
            UpdateLatest(snapshot);
            return snapshot;
        }
        finally
        {
            _operationLock.Release();
        }
    }

    public async Task<string> ExecuteCommandAsync(
        ControlMediaRequest request,
        string expectedEpoch,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(request.Epoch, expectedEpoch, StringComparison.Ordinal))
            return MediaCommandStatus.SessionChanged;

        if (!MediaAction.IsValid(request.Action))
            return MediaCommandStatus.InvalidRequest;

        bool applied = false;
        string status;

        await _operationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed || _manager is null)
                return MediaCommandStatus.Unavailable;

            GlobalSystemMediaTransportControlsSession? target = FindLiveSessionById(request.SessionId);
            if (target is null)
                return MediaCommandStatus.SessionChanged;

            GlobalSystemMediaTransportControlsSessionPlaybackInfo? info = ReadPlaybackInfoSafe(target);
            GlobalSystemMediaTransportControlsSessionPlaybackControls? controls = info?.Controls;
            if (controls is null)
                return MediaCommandStatus.Unavailable;

            string playback = MapPlaybackStatus(info);

            try
            {
                switch (request.Action)
                {
                    case MediaAction.Play:
                        if (controls.IsPlayEnabled)
                        {
                            applied = await target.TryPlayAsync().AsTask(cancellationToken).ConfigureAwait(false);
                            if (!applied && controls.IsPlayPauseToggleEnabled && playback != PlaybackState.Playing)
                                applied = await target.TryTogglePlayPauseAsync().AsTask(cancellationToken).ConfigureAwait(false);
                        }
                        else if (controls.IsPlayPauseToggleEnabled && playback != PlaybackState.Playing)
                        {
                            applied = await target.TryTogglePlayPauseAsync().AsTask(cancellationToken).ConfigureAwait(false);
                        }
                        else
                        {
                            return MediaCommandStatus.Unsupported;
                        }
                        break;

                    case MediaAction.Pause:
                        if (controls.IsPauseEnabled)
                        {
                            applied = await target.TryPauseAsync().AsTask(cancellationToken).ConfigureAwait(false);
                            if (!applied && controls.IsPlayPauseToggleEnabled && playback == PlaybackState.Playing)
                                applied = await target.TryTogglePlayPauseAsync().AsTask(cancellationToken).ConfigureAwait(false);
                        }
                        else if (controls.IsPlayPauseToggleEnabled && playback == PlaybackState.Playing)
                        {
                            applied = await target.TryTogglePlayPauseAsync().AsTask(cancellationToken).ConfigureAwait(false);
                        }
                        else
                        {
                            return MediaCommandStatus.Unsupported;
                        }
                        break;

                    case MediaAction.Previous:
                        if (!controls.IsPreviousEnabled)
                            return MediaCommandStatus.Unsupported;
                        applied = await target.TrySkipPreviousAsync().AsTask(cancellationToken).ConfigureAwait(false);
                        break;

                    case MediaAction.Next:
                        if (!controls.IsNextEnabled)
                            return MediaCommandStatus.Unsupported;
                        applied = await target.TrySkipNextAsync().AsTask(cancellationToken).ConfigureAwait(false);
                        break;

                    default:
                        return MediaCommandStatus.InvalidRequest;
                }

                status = applied
                    ? MediaCommandStatus.Applied
                    : ClassifyFailure(request.SessionId, request.Action);
            }
            catch (OperationCanceledException)
            {
                status = MediaCommandStatus.Unavailable;
            }
            catch
            {
                status = ClassifyFailure(request.SessionId, request.Action);
            }
        }
        finally
        {
            _operationLock.Release();
        }

        if (applied)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(150, CancellationToken.None).ConfigureAwait(false);
                    await RefreshAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                }
            });
        }

        return status;
    }

    private static async Task<int> ResolveCurrentSessionIndexAsync(
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions,
        string[] appIds,
        GlobalSystemMediaTransportControlsSession? current)
    {
        if (current is null || sessions.Count == 0)
            return -1;

        string currentAppId = SafeSourceAppId(current);
        var matchingIndices = new List<int>();
        for (int i = 0; i < sessions.Count; i++)
        {
            if (string.Equals(appIds[i], currentAppId, StringComparison.OrdinalIgnoreCase))
                matchingIndices.Add(i);
        }

        if (matchingIndices.Count == 1)
            return matchingIndices[0];

        if (matchingIndices.Count > 1)
        {
            (string? curTitle, string? curArtist, _) = await ReadPropertiesSafeAsync(current).ConfigureAwait(false);
            foreach (int idx in matchingIndices)
            {
                (string? title, string? artist, _) = await ReadPropertiesSafeAsync(sessions[idx]).ConfigureAwait(false);
                if (string.Equals(title, curTitle, StringComparison.Ordinal)
                    && string.Equals(artist, curArtist, StringComparison.Ordinal))
                {
                    return idx;
                }
            }

            return matchingIndices[0];
        }

        return -1;
    }

    private string ClassifyFailure(string sessionId, string action)
    {
        GlobalSystemMediaTransportControlsSession? target = FindLiveSessionById(sessionId);
        if (target is null)
            return MediaCommandStatus.SessionChanged;

        GlobalSystemMediaTransportControlsSessionPlaybackInfo? info = ReadPlaybackInfoSafe(target);
        GlobalSystemMediaTransportControlsSessionPlaybackControls? controls = info?.Controls;
        if (controls is null)
            return MediaCommandStatus.Unavailable;

        string playback = MapPlaybackStatus(info);
        bool supported = action switch
        {
            MediaAction.Play => controls.IsPlayEnabled || (controls.IsPlayPauseToggleEnabled && playback != PlaybackState.Playing),
            MediaAction.Pause => controls.IsPauseEnabled || (controls.IsPlayPauseToggleEnabled && playback == PlaybackState.Playing),
            MediaAction.Previous => controls.IsPreviousEnabled,
            MediaAction.Next => controls.IsNextEnabled,
            _ => false
        };

        return supported ? MediaCommandStatus.Unavailable : MediaCommandStatus.Unsupported;
    }

    private GlobalSystemMediaTransportControlsSession? FindLiveSessionById(string sessionId)
    {
        if (_manager is null || string.IsNullOrWhiteSpace(sessionId))
            return null;

        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions;
        try
        {
            sessions = _manager.GetSessions();
        }
        catch
        {
            return null;
        }

        string[] appIds = new string[sessions.Count];
        for (int i = 0; i < sessions.Count; i++)
            appIds[i] = SafeSourceAppId(sessions[i]);

        int index = _identityTracker.FindIndexBySessionId(appIds, sessionId);
        return index >= 0 ? sessions[index] : null;
    }

    private async Task<MediaData> BuildMediaDataAsync(
        GlobalSystemMediaTransportControlsSession session,
        string sessionId,
        DateTimeOffset sampledAt)
    {
        (string? title, string? artist, string? album) = await ReadPropertiesSafeAsync(session).ConfigureAwait(false);
        GlobalSystemMediaTransportControlsSessionPlaybackInfo? info = ReadPlaybackInfoSafe(session);
        GlobalSystemMediaTransportControlsSessionTimelineProperties? timeline = ReadTimelineSafe(session);

        string playback = MapPlaybackStatus(info);
        double? rate = ResolveRate(info, playback);

        long? durationMs = null;
        long? positionMs = null;
        if (timeline is not null)
        {
            TimeSpan span = timeline.EndTime - timeline.StartTime;
            if (span > TimeSpan.Zero)
                durationMs = (long)Math.Round(span.TotalMilliseconds);

            TimeSpan rawPos = timeline.Position - timeline.StartTime;
            if (rawPos >= TimeSpan.Zero)
            {
                DateTimeOffset? updatedAt = timeline.LastUpdatedTime == DateTimeOffset.MinValue
                    ? null
                    : timeline.LastUpdatedTime.ToUniversalTime();
                positionMs = MediaTimelineHelper.ProjectPositionMs(
                    (long)Math.Round(rawPos.TotalMilliseconds),
                    durationMs,
                    rate,
                    updatedAt,
                    sampledAt,
                    playback);
            }
        }

        GlobalSystemMediaTransportControlsSessionPlaybackControls? controls = info?.Controls;
        bool canPrev = controls?.IsPreviousEnabled ?? false;
        bool canNext = controls?.IsNextEnabled ?? false;
        bool canPlay = controls is not null && (controls.IsPlayEnabled || (controls.IsPlayPauseToggleEnabled && playback != PlaybackState.Playing));
        bool canPause = controls is not null && (controls.IsPauseEnabled || (controls.IsPlayPauseToggleEnabled && playback == PlaybackState.Playing));

        string? sourceApp = MediaTimelineHelper.FormatSourceAppName(SafeSourceAppId(session));

        return new MediaData(
            MediaAvailability.Available,
            sessionId,
            title,
            artist,
            sourceApp,
            playback,
            positionMs,
            durationMs,
            rate,
            canPrev,
            canPlay,
            canPause,
            canNext,
            album);
    }

    private async Task RunPositionCorrectionLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (Latest.Media.Playback == PlaybackState.Playing)
                {
                    await RefreshAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void OnManagerSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args)
    {
        _ = Task.Run(() => RefreshAsync(CancellationToken.None));
    }

    private void OnSessionUpdated(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        _ = Task.Run(() => RefreshAsync(CancellationToken.None));
    }

    private void UpdateSubscribedSession(GlobalSystemMediaTransportControlsSession? next, string? nextSessionId)
    {
        if (string.Equals(_subscribedSessionId, nextSessionId, StringComparison.Ordinal)
            && (_subscribedSession is null) == (next is null))
        {
            return;
        }

        if (_subscribedSession is not null)
        {
            try
            {
                _subscribedSession.MediaPropertiesChanged -= OnSessionUpdated;
                _subscribedSession.PlaybackInfoChanged -= OnSessionUpdated;
                _subscribedSession.TimelinePropertiesChanged -= OnSessionUpdated;
            }
            catch
            {
            }
        }

        _subscribedSession = next;
        _subscribedSessionId = nextSessionId;
        if (_subscribedSession is not null)
        {
            try
            {
                _subscribedSession.MediaPropertiesChanged += OnSessionUpdated;
                _subscribedSession.PlaybackInfoChanged += OnSessionUpdated;
                _subscribedSession.TimelinePropertiesChanged += OnSessionUpdated;
            }
            catch
            {
            }
        }
    }

    private void UpdateLatest(MediaStateSnapshot snapshot)
    {
        lock (_stateGate)
        {
            _latest = snapshot;
        }

        MediaStateChanged?.Invoke(snapshot);
    }

    private static async Task<(string? Title, string? Artist, string? Album)> ReadPropertiesSafeAsync(
        GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            GlobalSystemMediaTransportControlsSessionMediaProperties? props =
                await session.TryGetMediaPropertiesAsync().AsTask().ConfigureAwait(false);
            if (props is null)
                return (null, null, null);

            return (
                MediaTimelineHelper.NormalizeOptionalText(props.Title),
                MediaTimelineHelper.NormalizeOptionalText(props.Artist),
                MediaTimelineHelper.NormalizeOptionalText(props.AlbumTitle));
        }
        catch
        {
            return (null, null, null);
        }
    }

    private static GlobalSystemMediaTransportControlsSessionPlaybackInfo? ReadPlaybackInfoSafe(
        GlobalSystemMediaTransportControlsSession session)
    {
        try { return session.GetPlaybackInfo(); }
        catch { return null; }
    }

    private static GlobalSystemMediaTransportControlsSessionTimelineProperties? ReadTimelineSafe(
        GlobalSystemMediaTransportControlsSession session)
    {
        try { return session.GetTimelineProperties(); }
        catch { return null; }
    }

    private static string SafeSourceAppId(GlobalSystemMediaTransportControlsSession session)
    {
        try { return session.SourceAppUserModelId ?? string.Empty; }
        catch { return string.Empty; }
    }

    private static string MapPlaybackStatus(GlobalSystemMediaTransportControlsSessionPlaybackInfo? info)
    {
        if (info is null)
            return PlaybackState.Unknown;

        return info.PlaybackStatus switch
        {
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => PlaybackState.Playing,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => PlaybackState.Paused,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped => PlaybackState.Stopped,
            _ => PlaybackState.Unknown
        };
    }

    private static double? ResolveRate(
        GlobalSystemMediaTransportControlsSessionPlaybackInfo? info,
        string playback)
    {
        if (info?.PlaybackRate is double r && double.IsFinite(r) && r >= 0)
            return r;

        return playback == PlaybackState.Playing ? 1.0 : 0.0;
    }

    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource? cts;
        Task? posTask;
        lock (_stateGate)
        {
            if (_disposed)
                return;
            _disposed = true;
            cts = _cts;
            _cts = null;
            posTask = _positionCorrectionTask;
            _positionCorrectionTask = null;
        }

        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            if (posTask is not null)
            {
                try { await posTask.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            }

            cts.Dispose();
        }

        await _operationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            UpdateSubscribedSession(null, null);
            if (_manager is not null)
            {
                try
                {
                    _manager.CurrentSessionChanged -= OnManagerSessionsChanged;
                    _manager.SessionsChanged -= OnManagerSessionsChanged;
                }
                catch
                {
                }

                _manager = null;
            }

            _identityTracker.Clear();
        }
        finally
        {
            _operationLock.Release();
            _operationLock.Dispose();
        }
    }
}
