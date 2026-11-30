namespace Pulsar.Core;

public sealed class DeterministicFixtureProvider : IPulsarDataProvider
{
    private readonly Lock _gate = new();
    private readonly TimeProvider _timeProvider;
    private readonly (string Title, string Artist, long DurationMs)[] _tracks =
    [
        ("Midnight Frequency", "Signal Archive", 248_000),
        ("Blue Hours", "Relay Station", 213_000)
    ];

    private long _metricsSeq;
    private long _mediaSeq;
    private long _spectrumSeq;
    private int _trackIndex;
    private string _playback = PlaybackState.Playing;
    private long _positionMs = 42_000;
    private string _sessionId = "fixture-session-1";
    private bool _hasSpectrumSubscribers;

    private StreamEnvelope<MetricsData> _latestMetrics;
    private StreamEnvelope<MediaData> _latestMedia;
    private StreamEnvelope<SpectrumFrameData> _latestSpectrum;

    public DeterministicFixtureProvider(TimeProvider? timeProvider = null, string? computerName = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        Epoch = Guid.NewGuid().ToString("D");
        ComputerName = string.IsNullOrWhiteSpace(computerName) ? Environment.MachineName : computerName;

        DateTimeOffset now = _timeProvider.GetUtcNow();
        _latestMetrics = BuildMetricsEnvelope(now);
        _latestMedia = BuildMediaEnvelope(now);
        _latestSpectrum = BuildSpectrumEnvelope(now, SpectrumState.Silence, active: false);
    }

    public string Epoch { get; }
    public string ComputerName { get; }

    public StreamEnvelope<MetricsData>? LatestMetrics
    {
        get { lock (_gate) return _latestMetrics; }
    }

    public StreamEnvelope<MediaData>? LatestMedia
    {
        get { lock (_gate) return _latestMedia; }
    }

    public StreamEnvelope<SpectrumFrameData> LatestSpectrum
    {
        get { lock (_gate) return _latestSpectrum; }
    }

    public bool HasSpectrumSubscribers
    {
        get { lock (_gate) return _hasSpectrumSubscribers; }
    }

    public event Action<StreamEnvelope<MetricsData>>? MetricsPublished;
    public event Action<StreamEnvelope<MediaData>>? MediaPublished;
    public event Action<StreamEnvelope<SpectrumFrameData>>? SpectrumPublished;

    public Snapshot GetSnapshot()
    {
        lock (_gate)
        {
            return new Snapshot(
                ProtocolConstants.ProtocolVersion,
                Epoch,
                ComputerName,
                _latestMetrics,
                _latestMedia);
        }
    }

    public void SetSpectrumInterest(bool hasSubscribers)
    {
        lock (_gate)
        {
            _hasSpectrumSubscribers = hasSubscribers;
        }
    }

    public StreamEnvelope<MetricsData> PublishNextMetrics()
    {
        StreamEnvelope<MetricsData> envelope;
        lock (_gate)
        {
            envelope = BuildMetricsEnvelope(_timeProvider.GetUtcNow());
            _latestMetrics = envelope;
        }

        MetricsPublished?.Invoke(envelope);
        return envelope;
    }

    public StreamEnvelope<SpectrumFrameData> PublishNextSpectrum()
    {
        StreamEnvelope<SpectrumFrameData> envelope;
        lock (_gate)
        {
            bool active = _hasSpectrumSubscribers && _playback == PlaybackState.Playing;
            string state = active ? SpectrumState.Active : SpectrumState.Silence;
            envelope = BuildSpectrumEnvelope(_timeProvider.GetUtcNow(), state, active);
            _latestSpectrum = envelope;
        }

        SpectrumPublished?.Invoke(envelope);
        return envelope;
    }

    public Task<string> ExecuteMediaCommandAsync(ControlMediaRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        StreamEnvelope<MediaData>? updated = null;
        string status;

        lock (_gate)
        {
            if (!string.Equals(request.Epoch, Epoch, StringComparison.Ordinal))
            {
                return Task.FromResult(MediaCommandStatus.SessionChanged);
            }

            if (!string.Equals(request.SessionId, _sessionId, StringComparison.Ordinal))
            {
                return Task.FromResult(MediaCommandStatus.SessionChanged);
            }

            switch (request.Action)
            {
                case MediaAction.Play:
                    _playback = PlaybackState.Playing;
                    status = MediaCommandStatus.Applied;
                    break;
                case MediaAction.Pause:
                    _playback = PlaybackState.Paused;
                    status = MediaCommandStatus.Applied;
                    break;
                case MediaAction.Next:
                    _trackIndex = (_trackIndex + 1) % _tracks.Length;
                    _positionMs = 0;
                    status = MediaCommandStatus.Applied;
                    break;
                case MediaAction.Previous:
                    _trackIndex = (_trackIndex - 1 + _tracks.Length) % _tracks.Length;
                    _positionMs = 0;
                    status = MediaCommandStatus.Applied;
                    break;
                default:
                    return Task.FromResult(MediaCommandStatus.InvalidRequest);
            }

            updated = BuildMediaEnvelope(_timeProvider.GetUtcNow());
            _latestMedia = updated;
        }

        if (updated is not null)
            MediaPublished?.Invoke(updated);

        return Task.FromResult(status);
    }

    private StreamEnvelope<MetricsData> BuildMetricsEnvelope(DateTimeOffset now)
    {
        long seq = ++_metricsSeq;
        double cpuLoad = Math.Round(42 + 14 * Math.Sin(seq * 0.37) + 10 * Math.Cos(seq * 0.81), 1);
        double gpuLoad = Math.Round(28 + 12 * Math.Sin(seq * 0.29 + 1.1), 1);
        const long totalBytes = 16L * 1024 * 1024 * 1024;
        long usedBytes = (long)((7.2 + (seq % 10) * 0.08) * 1024 * 1024 * 1024);

        var data = new MetricsData(
            new CpuMetrics(cpuLoad, Math.Round(48 + cpuLoad / 5.0, 1)),
            new GpuMetrics("Fixture GPU", gpuLoad, Math.Round(42 + gpuLoad / 5.0, 1)),
            new RamMetrics(usedBytes, totalBytes),
            new NetworkMetrics("Fixture LAN", 1_600_000, 320_000),
            new Dictionary<string, string>());

        return new StreamEnvelope<MetricsData>(Epoch, seq, now, data);
    }

    private StreamEnvelope<MediaData> BuildMediaEnvelope(DateTimeOffset now)
    {
        long seq = ++_mediaSeq;
        var track = _tracks[_trackIndex];
        var data = new MediaData(
            MediaAvailability.Available,
            _sessionId,
            track.Title,
            track.Artist,
            "Fixture Player",
            _playback,
            _positionMs,
            track.DurationMs,
            _playback == PlaybackState.Playing ? 1.0 : 0.0,
            CanPrevious: true,
            CanPlay: _playback != PlaybackState.Playing,
            CanPause: _playback == PlaybackState.Playing,
            CanNext: true);

        return new StreamEnvelope<MediaData>(Epoch, seq, now, data);
    }

    private StreamEnvelope<SpectrumFrameData> BuildSpectrumEnvelope(DateTimeOffset now, string state, bool active)
    {
        long seq = ++_spectrumSeq;
        int[] bands = new int[ProtocolConstants.SpectrumBandCount];
        if (active)
        {
            for (int i = 0; i < bands.Length; i++)
            {
                double envelope = 0.54 + 0.21 * Math.Cos(i * 0.32) - i * 0.009;
                double wave = 0.16 * Math.Sin(i * 1.3 + seq * 0.14) + 0.15 * Math.Cos(i * 0.71 - seq * 0.09);
                bands[i] = (int)Math.Round(255.0 * Math.Clamp(envelope + wave, 0.0, 1.0));
            }
        }

        return new StreamEnvelope<SpectrumFrameData>(Epoch, seq, now, new SpectrumFrameData(state, bands));
    }
}
