using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Pulsar.Core;

namespace Pulsar.Desktop;

public sealed record AudioEndpointStatus(
    bool IsCapturing,
    string? EndpointName,
    string? FormatDescription,
    int SampleRate,
    int Channels,
    long CallbacksReceived);

public sealed class WindowsAudioCaptureProvider : IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly AudioSpectrumProcessor _dsp = new();
    private readonly TimeProvider _timeProvider;

    private MMDeviceEnumerator? _enumerator;
    private WasapiRecorder? _capture;
    private MMDevice? _activeDevice;
    private WaveFormat? _activeFormat;
    private string? _activeDeviceId;
    private string? _activeEndpointName;
    private int _sampleRate = 48_000;
    private int _channels = 2;
    private bool _isIeeeFloat = true;
    private int _bitsPerSample = 32;

    private bool _hasInterest;
    private volatile bool _reopenRequested;
    private long _callbacksReceived;
    private long _lastCallbackTimestamp;
    private DateTimeOffset _nextRetryUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _nextEndpointCheckUtc = DateTimeOffset.MinValue;
    private int _retryBackoffSeconds = 1;
    private bool _disposed;

    private CancellationTokenSource? _cts;
    private Task? _dspLoopTask;

    public WindowsAudioCaptureProvider(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        try
        {
            _enumerator = new MMDeviceEnumerator();
        }
        catch
        {
            _enumerator = null;
        }
    }

    public event Action<SpectrumFrameData>? FrameProduced;

    public AudioEndpointStatus GetStatus()
    {
        lock (_gate)
        {
            return new AudioEndpointStatus(
                IsCapturing: _capture is not null,
                EndpointName: _activeEndpointName,
                FormatDescription: _activeFormat?.ToString(),
                SampleRate: _sampleRate,
                Channels: _channels,
                CallbacksReceived: Volatile.Read(ref _callbacksReceived));
        }
    }

    public void SetInterest(bool hasConsumers)
    {
        bool startLoop = false;
        lock (_gate)
        {
            if (_disposed)
                return;

            if (_hasInterest == hasConsumers)
                return;

            _hasInterest = hasConsumers;
            if (hasConsumers)
            {
                _reopenRequested = true;
                _nextRetryUtc = DateTimeOffset.MinValue;
                _retryBackoffSeconds = 1;
                if (_cts is null)
                {
                    _cts = new CancellationTokenSource();
                    startLoop = true;
                }
            }
            else
            {
                StopCaptureLocked();
            }
        }

        if (startLoop)
        {
            CancellationToken token;
            lock (_gate) token = _cts!.Token;
            _dspLoopTask = Task.Run(() => RunDspLoopAsync(token), CancellationToken.None);
        }
    }

    private async Task RunDspLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(40)); // 25 Hz target
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                bool interested;
                lock (_gate) interested = _hasInterest && !_disposed;
                if (!interested)
                    continue;

                DateTimeOffset now = _timeProvider.GetUtcNow();

                // Detect default playback device changes (speakers <-> headphones <-> Bluetooth) once per second.
                if (_capture is not null && now >= _nextEndpointCheckUtc)
                {
                    _nextEndpointCheckUtc = now.AddSeconds(1);
                    CheckDefaultEndpointChanged();
                }

                if (_reopenRequested || _capture is null)
                {
                    if (now >= _nextRetryUtc)
                    {
                        TryOpenDefaultRenderEndpoint(now);
                    }
                }

                SpectrumFrameData frame;
                lock (_gate)
                {
                    if (_capture is null)
                    {
                        frame = AudioSpectrumProcessor.CreateUnavailableFrame();
                    }
                    else
                    {
                        // WASAPI loopback stops firing callbacks when no audio is playing;
                        // drain the ring buffer cleanly with silence so bars/needles settle to 0.
                        long lastCb = Volatile.Read(ref _lastCallbackTimestamp);
                        if (lastCb == 0 || Stopwatch.GetElapsedTime(lastCb) > TimeSpan.FromMilliseconds(60))
                        {
                            _dsp.PushSilenceFrames(Math.Max(1, _sampleRate / 25));
                        }

                        frame = _dsp.ProcessFrame();
                    }
                }

                FrameProduced?.Invoke(frame);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void CheckDefaultEndpointChanged()
    {
        if (_enumerator is null || _disposed)
            return;

        try
        {
            using MMDevice current = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            lock (_gate)
            {
                if (!string.Equals(current.ID, _activeDeviceId, StringComparison.Ordinal))
                {
                    _reopenRequested = true;
                    _nextRetryUtc = DateTimeOffset.MinValue;
                    _retryBackoffSeconds = 1;
                }
            }
        }
        catch
        {
            _reopenRequested = true;
        }
    }

    private void TryOpenDefaultRenderEndpoint(DateTimeOffset now)
    {
        lock (_gate)
        {
            _reopenRequested = false;
            StopCaptureLocked();

            if (_enumerator is null || _disposed || !_hasInterest)
                return;

            try
            {
                MMDevice device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                WasapiRecorder capture = new WasapiRecorderBuilder()
                    .WithDevice(device)
                    .WithLoopbackCapture()
                    .Build();

                WaveFormat format;
                using (AudioClient audioClient = device.CreateAudioClient())
                {
                    format = audioClient.MixFormat;
                }

                _sampleRate = Math.Max(8000, format.SampleRate);
                _channels = Math.Max(1, format.Channels);
                _bitsPerSample = format.BitsPerSample;
                _isIeeeFloat = IsFloatFormat(format);
                _activeFormat = format;
                _activeDeviceId = device.ID;
                _activeEndpointName = device.FriendlyName;
                _activeDevice = device;
                _capture = capture;

                _dsp.ConfigureFormat(_sampleRate, _channels);
                Volatile.Write(ref _lastCallbackTimestamp, 0);

                capture.DataAvailable += OnDataAvailable;
                capture.RecordingStopped += OnRecordingStopped;
                capture.StartRecording();

                _retryBackoffSeconds = 1;
                _nextRetryUtc = DateTimeOffset.MinValue;
                _nextEndpointCheckUtc = now.AddSeconds(1);
            }
            catch
            {
                StopCaptureLocked();
                _nextRetryUtc = now.AddSeconds(_retryBackoffSeconds);
                _retryBackoffSeconds = Math.Min(5, _retryBackoffSeconds * 2);
            }
        }
    }

    private void OnDataAvailable(
        ReadOnlySpan<byte> buffer,
        AudioClientBufferFlags flags,
        long devicePosition,
        long qpcPosition)
    {
        if (buffer.IsEmpty || _disposed)
            return;

        Interlocked.Increment(ref _callbacksReceived);
        Volatile.Write(ref _lastCallbackTimestamp, Stopwatch.GetTimestamp());

        int channels = _channels;
        if ((flags & AudioClientBufferFlags.Silent) != 0)
        {
            int bytesPerFrame = Math.Max(1, channels * (_bitsPerSample / 8));
            _dsp.PushSilenceFrames(buffer.Length / bytesPerFrame);
            return;
        }

        if (_isIeeeFloat && _bitsPerSample == 32)
        {
            int floatBytes = buffer.Length - (buffer.Length % 4);
            if (floatBytes <= 0)
                return;

            ReadOnlySpan<float> samples = MemoryMarshal.Cast<byte, float>(buffer[..floatBytes]);
            _dsp.PushInterleavedFloat(samples, channels);
        }
        else if (_bitsPerSample == 16)
        {
            int pcmBytes = buffer.Length - (buffer.Length % 2);
            if (pcmBytes <= 0)
                return;

            ReadOnlySpan<short> samples = MemoryMarshal.Cast<byte, short>(buffer[..pcmBytes]);
            _dsp.PushInterleavedPcm16(samples, channels);
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (!_disposed && _hasInterest)
        {
            _reopenRequested = true;
        }
    }

    private void StopCaptureLocked()
    {
        if (_capture is not null)
        {
            try
            {
                _capture.DataAvailable -= OnDataAvailable;
                _capture.RecordingStopped -= OnRecordingStopped;
                _capture.StopRecording();
            }
            catch
            {
            }

            try { _capture.Dispose(); }
            catch { }
            _capture = null;
        }

        if (_activeDevice is not null)
        {
            try { _activeDevice.Dispose(); }
            catch { }
            _activeDevice = null;
        }

        _activeFormat = null;
        _activeDeviceId = null;
        _activeEndpointName = null;
        _dsp.Clear();
    }

    private static bool IsFloatFormat(WaveFormat format)
    {
        if (format.Encoding == WaveFormatEncoding.IeeeFloat)
            return true;

        if (format is WaveFormatExtensible ext)
        {
            return ext.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71");
        }

        return format.BitsPerSample == 32;
    }

    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource? cts;
        Task? loopTask;

        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _hasInterest = false;
            cts = _cts;
            _cts = null;
            loopTask = _dspLoopTask;
            _dspLoopTask = null;
        }

        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            if (loopTask is not null)
            {
                try { await loopTask.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            }

            cts.Dispose();
        }

        lock (_gate)
        {
            StopCaptureLocked();
            if (_enumerator is not null)
            {
                try { _enumerator.Dispose(); }
                catch { }
                _enumerator = null;
            }
        }
    }
}
