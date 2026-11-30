using Pulsar.Core;
using Windows.Media.Control;

namespace Pulsar.Desktop;

public sealed class WindowsMediaProvider : IAsyncDisposable
{
    private readonly Lock _stateGate = new();
    private readonly SemaphoreSlim _operationLock = new(1, 1);
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<GlobalSystemMediaTransportControlsSession, string> _sessionIds =
        new(ReferenceEqualityComparer.Instance);

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _subscribedSession;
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

            PruneClosedSessions(sessions);

            var summaries = new List<MediaSessionSummary>(sessions.Count);
            GlobalSystemMediaTransportControlsSession? selected = null;
            string? preferredId;
            lock (_stateGate) preferredId = _preferredSessionId;

            foreach (GlobalSystemMediaTransportControlsSession session in sessions)
            {
                string id = GetOrCreateSessionId(session);
                bool isCurrent = currentSession is not null && ReferenceEquals(session, currentSession);

                (string? title, string? artist, string? _) = await ReadPropertiesSafeAsync(session).ConfigureAwait(false);
                string playback = MapPlaybackStatus(ReadPlaybackInfoSafe(session));
                string appId = SafeSourceAppId(session);
                string appLabel = MediaTimelineHelper.FormatSourceAppName(appId) ?? "Unknown app";

                summaries.Add(new MediaSessionSummary(id, appId, appLabel, title, artist, playback, isCurrent));

                if (!string.IsNullOrEmpty(preferredId) && string.Equals(id, preferredId, StringComparison.Ordinal))
                    selected = session;
            }

            // If a manually selected session closed, fall back cleanly to Windows' active session.
            if (selected is null)
            {
                if (!string.IsNullOrEmpty(preferredId))
                {
                    lock (_stateGate) _preferredSessionId = null;
                }

                selected = currentSession ?? sessions.FirstOrDefault();
            }

            UpdateSubscribedSession(selected);

            DateTimeOffset sampledAt = _timeProvider.GetUtcNow();
            MediaData mediaData;
            string? selectedId = null;

            if (selected is null)
            {
                mediaData = MediaTimelineHelper.NoSessionData;
            }
            else
            {
                selectedId = GetOrCreateSessionId(selected);
                mediaData = await BuildMediaDataAsync(selected, selectedId, sampledAt).ConfigureAwait(false);
            }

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
                            applied = await target.TryPlayAsync().AsTask(cancellationToken).ConfigureAwait(false);
                        else if (controls.IsPlayPauseToggleEnabled && playback != PlaybackState.Playing)
                            applied = await target.TryTogglePlayPauseAsync().AsTask(cancellationToken).ConfigureAwait(false);
                        else
                            return MediaCommandStatus.Unsupported;
                        break;

                    case MediaAction.Pause:
                        if (controls.IsPauseEnabled)
                            applied = await target.TryPauseAsync().AsTask(cancellationToken).ConfigureAwait(false);
                        else if (controls.IsPlayPauseToggleEnabled && playback == PlaybackState.Playing)
                            applied = await target.TryTogglePlayPauseAsync().AsTask(cancellationToken).ConfigureAwait(false);
                        else
                            return MediaCommandStatus.Unsupported;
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

                if (applied)
                {
                    status = MediaCommandStatus.Applied;
                }
                else
                {
                    status = ClassifyFailure(request.SessionId, request.Action);
                }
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

        PruneClosedSessions(sessions);
        foreach (GlobalSystemMediaTransportControlsSession session in sessions)
        {
            if (_sessionIds.TryGetValue(session, out string? id)
                && string.Equals(id, sessionId, StringComparison.Ordinal))
            {
                return session;
            }
        }

        return null;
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

    private void UpdateSubscribedSession(GlobalSystemMediaTransportControlsSession? next)
    {
        if (ReferenceEquals(_subscribedSession, next))
            return;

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

    private string GetOrCreateSessionId(GlobalSystemMediaTransportControlsSession session)
    {
        if (!_sessionIds.TryGetValue(session, out string? id))
        {
            id = Guid.NewGuid().ToString("D");
            _sessionIds[session] = id;
        }

        return id;
    }

    private void PruneClosedSessions(IReadOnlyList<GlobalSystemMediaTransportControlsSession> live)
    {
        var liveSet = new HashSet<GlobalSystemMediaTransportControlsSession>(live, ReferenceEqualityComparer.Instance);
        List<GlobalSystemMediaTransportControlsSession>? stale = null;
        foreach (GlobalSystemMediaTransportControlsSession key in _sessionIds.Keys)
        {
            if (!liveSet.Contains(key))
            {
                stale ??= new List<GlobalSystemMediaTransportControlsSession>();
                stale.Add(key);
            }
        }

        if (stale is not null)
        {
            foreach (GlobalSystemMediaTransportControlsSession s in stale)
                _sessionIds.Remove(s);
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
            UpdateSubscribedSession(null);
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

            _sessionIds.Clear();
        }
        finally
        {
            _operationLock.Release();
            _operationLock.Dispose();
        }
    }
}
