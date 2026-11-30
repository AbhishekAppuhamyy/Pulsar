using Pulsar.Core;

namespace Pulsar.Desktop;

public sealed class WindowsTelemetryProvider : IPulsarDataProvider, IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly WindowsHardwareMonitor _monitor;
    private readonly DeterministicFixtureProvider _mediaAndSpectrumFixture;
    private readonly TimeProvider _timeProvider;

    private long _metricsSeq;
    private StreamEnvelope<MetricsData>? _latestMetrics;
    private HardwareTelemetrySample? _latestHardwareSample;
    private CancellationTokenSource? _cts;
    private Task? _metricsLoopTask;
    private Task? _spectrumLoopTask;

    public WindowsTelemetryProvider(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _monitor = new WindowsHardwareMonitor(_timeProvider);
        _mediaAndSpectrumFixture = new DeterministicFixtureProvider(_timeProvider, Environment.MachineName);
        Epoch = _mediaAndSpectrumFixture.Epoch;
        ComputerName = Environment.MachineName;

        _mediaAndSpectrumFixture.MediaPublished += env => MediaPublished?.Invoke(env);
        _mediaAndSpectrumFixture.SpectrumPublished += env => SpectrumPublished?.Invoke(env);

        // Capture initial sample so snapshot is immediately populated.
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

    public StreamEnvelope<MediaData>? LatestMedia => _mediaAndSpectrumFixture.LatestMedia;
    public StreamEnvelope<SpectrumFrameData> LatestSpectrum => _mediaAndSpectrumFixture.LatestSpectrum;

    public event Action<StreamEnvelope<MetricsData>>? MetricsPublished;
    public event Action<StreamEnvelope<MediaData>>? MediaPublished;
    public event Action<StreamEnvelope<SpectrumFrameData>>? SpectrumPublished;
    public event Action<HardwareTelemetrySample>? HardwareSampleUpdated;

    public void Start()
    {
        lock (_gate)
        {
            if (_cts is not null)
                return;

            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;

            _metricsLoopTask = Task.Run(() => RunMetricsLoopAsync(token), CancellationToken.None);
            _spectrumLoopTask = Task.Run(() => RunSpectrumLoopAsync(token), CancellationToken.None);
        }
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? cts;
        Task? metricsTask;
        Task? spectrumTask;

        lock (_gate)
        {
            cts = _cts;
            _cts = null;
            metricsTask = _metricsLoopTask;
            _metricsLoopTask = null;
            spectrumTask = _spectrumLoopTask;
            _spectrumLoopTask = null;
        }

        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            if (metricsTask is not null)
            {
                try { await metricsTask.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            }

            if (spectrumTask is not null)
            {
                try { await spectrumTask.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            }

            cts.Dispose();
        }
    }

    public void SelectGpu(string? gpuId) => _monitor.SelectGpu(gpuId);

    public void SelectNetworkAdapter(string? adapterId) => _monitor.SelectNetworkAdapter(adapterId);

    public Snapshot GetSnapshot()
    {
        StreamEnvelope<MetricsData>? metrics;
        lock (_gate) metrics = _latestMetrics;

        return new Snapshot(
            ProtocolConstants.ProtocolVersion,
            Epoch,
            ComputerName,
            metrics,
            _mediaAndSpectrumFixture.LatestMedia);
    }

    public void SetSpectrumInterest(bool hasSubscribers)
    {
        _mediaAndSpectrumFixture.SetSpectrumInterest(hasSubscribers);
    }

    public Task<string> ExecuteMediaCommandAsync(ControlMediaRequest request, CancellationToken cancellationToken)
    {
        return _mediaAndSpectrumFixture.ExecuteMediaCommandAsync(request, cancellationToken);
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

    private async Task RunSpectrumLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(40));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (_mediaAndSpectrumFixture.HasSpectrumSubscribers)
                {
                    _mediaAndSpectrumFixture.PublishNextSpectrum();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _monitor.Dispose();
    }
}
