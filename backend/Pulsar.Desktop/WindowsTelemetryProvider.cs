using Pulsar.Core;

namespace Pulsar.Desktop;

public sealed class WindowsTelemetryProvider : IPulsarDataProvider, IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly WindowsHardwareMonitor _monitor;
    private readonly WindowsMediaProvider _mediaProvider;
    private readonly WindowsAudioCaptureProvider _audioProvider;
    private readonly TimeProvider _timeProvider;

    private long _metricsSeq;
    private long _mediaSeq;
    private long _spectrumSeq;
    private StreamEnvelope<MetricsData>? _latestMetrics;
    private StreamEnvelope<MediaData>? _latestMedia;
    private StreamEnvelope<SpectrumFrameData> _latestSpectrum;
    private HardwareTelemetrySample? _latestHardwareSample;
    private MediaStateSnapshot _latestMediaState;
    private bool _hasSignalRSpectrumSubscribers;
    private int _diagnosticAudioSubscribers;
    private CancellationTokenSource? _cts;
    private Task? _metricsLoopTask;

    public WindowsTelemetryProvider(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _monitor = new WindowsHardwareMonitor(_timeProvider);
        _mediaProvider = new WindowsMediaProvider(_timeProvider);
        _audioProvider = new WindowsAudioCaptureProvider(_timeProvider);
        Epoch = Guid.NewGuid().ToString("D");
        ComputerName = Environment.MachineName;

        DateTimeOffset now = _timeProvider.GetUtcNow();
        _latestMediaState = _mediaProvider.Latest;
        _latestMedia = new StreamEnvelope<MediaData>(Epoch, ++_mediaSeq, now, _latestMediaState.Media);
        _latestSpectrum = new StreamEnvelope<SpectrumFrameData>(
            Epoch,
            ++_spectrumSeq,
            now,
            AudioSpectrumProcessor.CreateUnavailableFrame());

        _mediaProvider.MediaStateChanged += OnMediaStateChanged;
        _audioProvider.FrameProduced += OnAudioFrameProduced;

        // Capture initial hardware sample so snapshot is immediately populated.
        PublishHardwareSample();
    }

    public string Epoch { get; }
    public string ComputerName { get; }
    public bool IsNvmlAvailable => _monitor.IsNvmlAvailable;
    public AudioEndpointStatus GetAudioStatus() => _audioProvider.GetStatus();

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
            _hasSignalRSpectrumSubscribers = false;
            _diagnosticAudioSubscribers = 0;
        }

        _audioProvider.SetInterest(false);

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
        bool anyInterest;
        lock (_gate)
        {
            _hasSignalRSpectrumSubscribers = hasSubscribers;
            anyInterest = _hasSignalRSpectrumSubscribers || _diagnosticAudioSubscribers > 0;
        }

        _audioProvider.SetInterest(anyInterest);
    }

    public void AddDiagnosticAudioSubscriber()
    {
        bool anyInterest;
        lock (_gate)
        {
            _diagnosticAudioSubscribers++;
            anyInterest = _hasSignalRSpectrumSubscribers || _diagnosticAudioSubscribers > 0;
        }

        _audioProvider.SetInterest(anyInterest);
    }

    public void RemoveDiagnosticAudioSubscriber()
    {
        bool anyInterest;
        lock (_gate)
        {
            if (_diagnosticAudioSubscribers > 0)
                _diagnosticAudioSubscribers--;
            anyInterest = _hasSignalRSpectrumSubscribers || _diagnosticAudioSubscribers > 0;
        }

        _audioProvider.SetInterest(anyInterest);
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

    private void OnAudioFrameProduced(SpectrumFrameData data)
    {
        StreamEnvelope<SpectrumFrameData> envelope;
        lock (_gate)
        {
            long seq = ++_spectrumSeq;
            envelope = new StreamEnvelope<SpectrumFrameData>(Epoch, seq, _timeProvider.GetUtcNow(), data);
            _latestSpectrum = envelope;
        }

        SpectrumPublished?.Invoke(envelope);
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
        _audioProvider.FrameProduced -= OnAudioFrameProduced;
        await StopAsync().ConfigureAwait(false);
        await _audioProvider.DisposeAsync().ConfigureAwait(false);
        await _mediaProvider.DisposeAsync().ConfigureAwait(false);
        _monitor.Dispose();
    }
}
