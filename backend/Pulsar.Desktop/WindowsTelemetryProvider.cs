using Pulsar.Core;

namespace Pulsar.Desktop;

public sealed class WindowsTelemetryProvider : IPulsarDataProvider, IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly WindowsHardwareMonitor _monitor;
    private readonly WindowsMediaProvider _mediaProvider;
    private readonly TimeProvider _timeProvider;

    private long _metricsSeq;
    private long _mediaSeq;
    private long _spectrumSeq;
    private StreamEnvelope<MetricsData>? _latestMetrics;
    private StreamEnvelope<MediaData>? _latestMedia;
    private StreamEnvelope<SpectrumFrameData> _latestSpectrum;
    private HardwareTelemetrySample? _latestHardwareSample;
    private MediaStateSnapshot _latestMediaState;
    private CancellationTokenSource? _cts;
    private Task? _metricsLoopTask;

    public WindowsTelemetryProvider(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _monitor = new WindowsHardwareMonitor(_timeProvider);
        _mediaProvider = new WindowsMediaProvider(_timeProvider);
        Epoch = Guid.NewGuid().ToString("D");
        ComputerName = Environment.MachineName;

        DateTimeOffset now = _timeProvider.GetUtcNow();
        _latestMediaState = _mediaProvider.Latest;
        _latestMedia = new StreamEnvelope<MediaData>(Epoch, ++_mediaSeq, now, _latestMediaState.Media);
        // Phase 6 will implement real WASAPI FFT; never emit simulated spectrum in live mode.
        _latestSpectrum = new StreamEnvelope<SpectrumFrameData>(
            Epoch,
            ++_spectrumSeq,
            now,
            new SpectrumFrameData(SpectrumState.Unavailable, new int[ProtocolConstants.SpectrumBandCount]));

        _mediaProvider.MediaStateChanged += OnMediaStateChanged;

        // Capture initial hardware sample so snapshot is immediately populated.
        PublishHardwareSample();
    }

    public string Epoch { get; }
    public string ComputerName { get; }
    public bool IsNvmlAvailable => _monitor.IsNvmlAvailable;

    public StreamEnvelope<MetricsData>? LatestMetrics
    {
        get { lock (_gate) return _latestMetrics; }
    }

    public HardwareTelemetrySample? LatestHardwareSample
    {
        get { lock (_gate) return _latestHardwareSample; }
    }

    public StreamEnvelope<MediaData>? LatestMedia
    {
        get { lock (_gate) return _latestMedia; }
    }

    public MediaStateSnapshot LatestMediaState
    {
        get { lock (_gate) return _latestMediaState; }
    }

    public StreamEnvelope<SpectrumFrameData> LatestSpectrum
    {
        get { lock (_gate) return _latestSpectrum; }
    }

    public event Action<StreamEnvelope<MetricsData>>? MetricsPublished;
    public event Action<StreamEnvelope<MediaData>>? MediaPublished;
    public event Action<StreamEnvelope<SpectrumFrameData>>? SpectrumPublished;
    public event Action<HardwareTelemetrySample>? HardwareSampleUpdated;
    public event Action<MediaStateSnapshot>? MediaStateUpdated;

    public void Start()
    {
        lock (_gate)
        {
            if (_cts is not null)
                return;

            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;
            _metricsLoopTask = Task.Run(() => RunMetricsLoopAsync(token), CancellationToken.None);
        }

        _ = Task.Run(() => _mediaProvider.InitializeAsync(CancellationToken.None));
    }

    public async Task InitializeMediaAsync(CancellationToken cancellationToken = default)
    {
        await _mediaProvider.InitializeAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? cts;
        Task? metricsTask;

        lock (_gate)
        {
            cts = _cts;
            _cts = null;
            metricsTask = _metricsLoopTask;
            _metricsLoopTask = null;
        }

        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            if (metricsTask is not null)
            {
                try { await metricsTask.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            }

            cts.Dispose();
        }
    }

    public void SelectGpu(string? gpuId) => _monitor.SelectGpu(gpuId);

    public void SelectNetworkAdapter(string? adapterId) => _monitor.SelectNetworkAdapter(adapterId);

    public void SelectMediaSession(string? sessionId) => _mediaProvider.SelectSession(sessionId);

    public Task<MediaStateSnapshot> RefreshMediaAsync(CancellationToken cancellationToken = default) =>
        _mediaProvider.RefreshAsync(cancellationToken);

    public Snapshot GetSnapshot()
    {
        StreamEnvelope<MetricsData>? metrics;
        StreamEnvelope<MediaData>? media;
        lock (_gate)
        {
            metrics = _latestMetrics;
            media = _latestMedia;
        }

        return new Snapshot(
            ProtocolConstants.ProtocolVersion,
            Epoch,
            ComputerName,
            metrics,
            media);
    }

    public void SetSpectrumInterest(bool hasSubscribers)
    {
        if (!hasSubscribers)
            return;

        // Emit explicit unavailable zero frame on subscription until Phase 6 WASAPI FFT is implemented.
        StreamEnvelope<SpectrumFrameData> unavailableFrame;
        lock (_gate)
        {
            unavailableFrame = new StreamEnvelope<SpectrumFrameData>(
                Epoch,
                ++_spectrumSeq,
                _timeProvider.GetUtcNow(),
                new SpectrumFrameData(SpectrumState.Unavailable, new int[ProtocolConstants.SpectrumBandCount]));
            _latestSpectrum = unavailableFrame;
        }

        SpectrumPublished?.Invoke(unavailableFrame);
    }

    public Task<string> ExecuteMediaCommandAsync(ControlMediaRequest request, CancellationToken cancellationToken)
    {
        return _mediaProvider.ExecuteCommandAsync(request, Epoch, cancellationToken);
    }

    public HardwareTelemetrySample PublishHardwareSample()
    {
        HardwareTelemetrySample sample = _monitor.Sample();
        StreamEnvelope<MetricsData> envelope;
        lock (_gate)
        {
            long seq = ++_metricsSeq;
            envelope = new StreamEnvelope<MetricsData>(Epoch, seq, sample.SampledAt, sample.Metrics);
            _latestMetrics = envelope;
            _latestHardwareSample = sample;
        }

        MetricsPublished?.Invoke(envelope);
        HardwareSampleUpdated?.Invoke(sample);
        return sample;
    }

    private void OnMediaStateChanged(MediaStateSnapshot state)
    {
        StreamEnvelope<MediaData> envelope;
        lock (_gate)
        {
            long seq = ++_mediaSeq;
            envelope = new StreamEnvelope<MediaData>(Epoch, seq, state.SampledAt, state.Media);
            _latestMedia = envelope;
            _latestMediaState = state;
        }

        MediaPublished?.Invoke(envelope);
        MediaStateUpdated?.Invoke(state);
    }

    private async Task RunMetricsLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                PublishHardwareSample();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        _mediaProvider.MediaStateChanged -= OnMediaStateChanged;
        await StopAsync().ConfigureAwait(false);
        await _mediaProvider.DisposeAsync().ConfigureAwait(false);
        _monitor.Dispose();
    }
}
