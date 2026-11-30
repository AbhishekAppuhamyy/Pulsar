using System.Numerics;

namespace Pulsar.Core;

public static class StereoChannelLayout
{
    public const string Stereo = "stereo";
    public const string Mono = "mono";
    public const string Unsupported = "unsupported";
}

public sealed record FrequencyBandDefinition(int Index, double LowHz, double HighHz);

/// <summary>
/// Deterministic 4,096-sample Hann-windowed FFT (24 log-spaced bands) and independent
/// L/R stereo RMS/peak dBFS meter. Pre-allocates all working buffers so audio callbacks
/// perform zero heap allocations.
/// </summary>
public sealed class AudioSpectrumProcessor
{
    public const int FftSize = 4096;
    public const int BandCount = ProtocolConstants.SpectrumBandCount;
    public const double MinFrequencyHz = 30.0;
    public const double MaxFrequencyHz = 18_000.0;
    public const double SpectrumFloorDbfs = -72.0;
    public const double StereoSilenceFloorDbfs = -60.0;

    private readonly Lock _ringGate = new();
    private readonly float[] _monoRing = new float[FftSize];
    private readonly float[] _leftRing = new float[FftSize];
    private readonly float[] _rightRing = new float[FftSize];
    private readonly float[] _monoWindowed = new float[FftSize];
    private readonly float[] _leftSnapshot = new float[FftSize];
    private readonly float[] _rightSnapshot = new float[FftSize];
    private readonly double[] _hannWindow = new double[FftSize];
    private readonly double[] _fftReal = new double[FftSize];
    private readonly double[] _fftImag = new double[FftSize];
    private readonly double[] _powerSpectrum = new double[FftSize / 2 + 1];

    private int _writeIndex;
    private int _sampleRate;
    private int _channels;
    private FrequencyBandDefinition[] _bandDefinitions;

    public AudioSpectrumProcessor(int sampleRate = 48_000, int channels = 2)
    {
        for (int n = 0; n < FftSize; n++)
        {
            _hannWindow[n] = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * n / (FftSize - 1)));
        }

        _sampleRate = Math.Max(8000, sampleRate);
        _channels = Math.Max(0, channels);
        _bandDefinitions = BuildBandDefinitions(_sampleRate);
    }

    public int SampleRate
    {
        get { lock (_ringGate) return _sampleRate; }
    }

    public int Channels
    {
        get { lock (_ringGate) return _channels; }
    }

    public IReadOnlyList<FrequencyBandDefinition> BandDefinitions
    {
        get { lock (_ringGate) return _bandDefinitions; }
    }

    public static FrequencyBandDefinition[] BuildBandDefinitions(int sampleRate)
    {
        double nyquist = Math.Max(MinFrequencyHz * 2.0, sampleRate * 0.5);
        double maxHz = Math.Min(MaxFrequencyHz, nyquist);
        double ratio = Math.Pow(maxHz / MinFrequencyHz, 1.0 / BandCount);

        var defs = new FrequencyBandDefinition[BandCount];
        double low = MinFrequencyHz;
        for (int i = 0; i < BandCount; i++)
        {
            double high = i == BandCount - 1 ? maxHz : low * ratio;
            defs[i] = new FrequencyBandDefinition(i, Math.Round(low, 2), Math.Round(high, 2));
            low = high;
        }

        return defs;
    }

    public void ConfigureFormat(int sampleRate, int channels)
    {
        lock (_ringGate)
        {
            _sampleRate = Math.Max(8000, sampleRate);
            _channels = Math.Max(0, channels);
            _bandDefinitions = BuildBandDefinitions(_sampleRate);
            ClearLocked();
        }
    }

    public void Clear()
    {
        lock (_ringGate) ClearLocked();
    }

    /// <summary>
    /// Zero-allocation ingestion of interleaved IEEE float32 frames from a WASAPI loopback callback.
    /// </summary>
    public void PushInterleavedFloat(ReadOnlySpan<float> interleaved, int channels)
    {
        if (channels <= 0 || interleaved.Length < channels)
            return;

        int frameCount = interleaved.Length / channels;
        lock (_ringGate)
        {
            for (int f = 0; f < frameCount; f++)
            {
                int offset = f * channels;
                float left = SanitizeSample(interleaved[offset]);
                float right = channels >= 2 ? SanitizeSample(interleaved[offset + 1]) : left;

                float mono;
                if (channels == 1)
                {
                    mono = left;
                }
                else if (channels == 2)
                {
                    mono = 0.5f * (left + right);
                }
                else
                {
                    float sum = 0f;
                    for (int ch = 0; ch < channels; ch++)
                        sum += SanitizeSample(interleaved[offset + ch]);
                    mono = sum / channels;
                }

                _monoRing[_writeIndex] = mono;
                _leftRing[_writeIndex] = left;
                _rightRing[_writeIndex] = right;
                _writeIndex = (_writeIndex + 1) & (FftSize - 1);
            }
        }
    }

    /// <summary>
    /// Zero-allocation ingestion of interleaved signed 16-bit PCM frames.
    /// </summary>
    public void PushInterleavedPcm16(ReadOnlySpan<short> interleaved, int channels)
    {
        if (channels <= 0 || interleaved.Length < channels)
            return;

        const float invScale = 1.0f / 32768.0f;
        int frameCount = interleaved.Length / channels;
        lock (_ringGate)
        {
            for (int f = 0; f < frameCount; f++)
            {
                int offset = f * channels;
                float left = Math.Clamp(interleaved[offset] * invScale, -1.0f, 1.0f);
                float right = channels >= 2 ? Math.Clamp(interleaved[offset + 1] * invScale, -1.0f, 1.0f) : left;

                float mono;
                if (channels == 1)
                {
                    mono = left;
                }
                else if (channels == 2)
                {
                    mono = 0.5f * (left + right);
                }
                else
                {
                    float sum = 0f;
                    for (int ch = 0; ch < channels; ch++)
                        sum += Math.Clamp(interleaved[offset + ch] * invScale, -1.0f, 1.0f);
                    mono = sum / channels;
                }

                _monoRing[_writeIndex] = mono;
                _leftRing[_writeIndex] = left;
                _rightRing[_writeIndex] = right;
                _writeIndex = (_writeIndex + 1) & (FftSize - 1);
            }
        }
    }

    /// <summary>
    /// Advances the ring buffer with silent samples when WASAPI delivers no callbacks during silence,
    /// allowing spectrum bars and stereo needles to drain cleanly to silence.
    /// </summary>
    public void PushSilenceFrames(int frameCount)
    {
        if (frameCount <= 0)
            return;

        lock (_ringGate)
        {
            int count = Math.Min(frameCount, FftSize);
            for (int i = 0; i < count; i++)
            {
                _monoRing[_writeIndex] = 0f;
                _leftRing[_writeIndex] = 0f;
                _rightRing[_writeIndex] = 0f;
                _writeIndex = (_writeIndex + 1) & (FftSize - 1);
            }
        }
    }

    public SpectrumFrameData ProcessFrame()
    {
        int sampleRate;
        int channels;
        FrequencyBandDefinition[] bands;

        lock (_ringGate)
        {
            sampleRate = _sampleRate;
            channels = _channels;
            bands = _bandDefinitions;

            int head = _writeIndex;
            int tailCount = FftSize - head;
            Array.Copy(_monoRing, head, _monoWindowed, 0, tailCount);
            Array.Copy(_monoRing, 0, _monoWindowed, tailCount, head);
            Array.Copy(_leftRing, head, _leftSnapshot, 0, tailCount);
            Array.Copy(_leftRing, 0, _leftSnapshot, tailCount, head);
            Array.Copy(_rightRing, head, _rightSnapshot, 0, tailCount);
            Array.Copy(_rightRing, 0, _rightSnapshot, tailCount, head);
        }

        // 1. Compute independent L/R stereo RMS and peak measurements directly from channel buffers.
        StereoMeterData stereo = ComputeStereoMeter(sampleRate, channels);

        // 2. Apply Hann window to mono downmix and run radix-2 FFT.
        for (int i = 0; i < FftSize; i++)
        {
            _fftReal[i] = _monoWindowed[i] * _hannWindow[i];
            _fftImag[i] = 0.0;
        }

        ComputeRadix2Fft(_fftReal, _fftImag);

        // Hann window coherent gain = 0.5; single-sided scale = 2 / (N * 0.5) = 4 / N.
        // For RMS-equivalent full-scale sine wave (peak 1.0 -> 0 dBFS), amplitude scale is 4.0 / FftSize.
        double scale = 4.0 / FftSize;
        int halfBins = FftSize / 2;
        for (int k = 0; k <= halfBins; k++)
        {
            double re = _fftReal[k] * scale;
            double im = _fftImag[k] * scale;
            _powerSpectrum[k] = re * re + im * im;
        }

        // 3. Aggregate power into 24 log-spaced bands using fractional bin overlap.
        double binHz = (double)sampleRate / FftSize;
        int[] levels = new int[BandCount];
        bool anyActive = false;

        for (int b = 0; b < BandCount; b++)
        {
            double lowBin = bands[b].LowHz / binHz;
            double highBin = bands[b].HighHz / binHz;
            int firstIdx = Math.Clamp((int)Math.Floor(lowBin), 1, halfBins);
            int lastIdx = Math.Clamp((int)Math.Ceiling(highBin), firstIdx, halfBins);

            double bandPower = 0.0;
            for (int k = firstIdx; k <= lastIdx; k++)
            {
                double binStart = k - 0.5;
                double binEnd = k + 0.5;
                double overlap = Math.Min(binEnd, highBin) - Math.Max(binStart, lowBin);
                if (overlap > 0.0)
                {
                    bandPower += _powerSpectrum[k] * overlap;
                }
            }

            double amplitude = Math.Sqrt(Math.Max(0.0, bandPower));
            if (amplitude <= 1e-6)
            {
                levels[b] = 0;
                continue;
            }

            double dbfs = 20.0 * Math.Log10(amplitude);
            if (dbfs <= SpectrumFloorDbfs)
            {
                levels[b] = 0;
                continue;
            }

            double normalized = Math.Clamp((dbfs - SpectrumFloorDbfs) / (0.0 - SpectrumFloorDbfs), 0.0, 1.0);
            int level = (int)Math.Round(normalized * 255.0);
            levels[b] = Math.Clamp(level, 0, 255);
            if (levels[b] > 0)
                anyActive = true;
        }

        bool stereoAudible = stereo.LeftLevel > 0.0 || stereo.RightLevel > 0.0;
        string state = (anyActive || stereoAudible) ? SpectrumState.Active : SpectrumState.Silence;
        return new SpectrumFrameData(state, levels, stereo);
    }

    public static SpectrumFrameData CreateUnavailableFrame()
    {
        return new SpectrumFrameData(
            SpectrumState.Unavailable,
            new int[BandCount],
            new StereoMeterData(
                StereoChannelLayout.Unsupported,
                LeftRmsDbfs: null,
                RightRmsDbfs: null,
                LeftPeakDbfs: null,
                RightPeakDbfs: null,
                LeftLevel: 0.0,
                RightLevel: 0.0,
                IntegrationWindowMs: 0,
                SilenceFloorDbfs: StereoSilenceFloorDbfs));
    }

    private StereoMeterData ComputeStereoMeter(int sampleRate, int channels)
    {
        int windowMs = (int)Math.Round((double)FftSize / sampleRate * 1000.0);
        if (channels <= 0)
        {
            return new StereoMeterData(
                StereoChannelLayout.Unsupported,
                null, null, null, null, 0.0, 0.0, windowMs, StereoSilenceFloorDbfs);
        }

        double leftSumSq = 0.0;
        double rightSumSq = 0.0;
        double leftPeak = 0.0;
        double rightPeak = 0.0;

        for (int i = 0; i < FftSize; i++)
        {
            double l = _leftSnapshot[i];
            double r = _rightSnapshot[i];
            leftSumSq += l * l;
            rightSumSq += r * r;
            double absL = Math.Abs(l);
            double absR = Math.Abs(r);
            if (absL > leftPeak) leftPeak = absL;
            if (absR > rightPeak) rightPeak = absR;
        }

        double leftRms = Math.Sqrt(leftSumSq / FftSize);
        double rightRms = Math.Sqrt(rightSumSq / FftSize);

        double leftRmsDb = AmplitudeToDbfs(leftRms, SpectrumFloorDbfs);
        double rightRmsDb = AmplitudeToDbfs(rightRms, SpectrumFloorDbfs);
        double leftPeakDb = AmplitudeToDbfs(leftPeak, SpectrumFloorDbfs);
        double rightPeakDb = AmplitudeToDbfs(rightPeak, SpectrumFloorDbfs);

        double leftLevel = DbfsToMeterLevel(leftRmsDb);
        double rightLevel = DbfsToMeterLevel(rightRmsDb);

        string layout = channels == 1 ? StereoChannelLayout.Mono : StereoChannelLayout.Stereo;
        return new StereoMeterData(
            layout,
            Math.Round(leftRmsDb, 1),
            Math.Round(rightRmsDb, 1),
            Math.Round(leftPeakDb, 1),
            Math.Round(rightPeakDb, 1),
            Math.Round(leftLevel, 4),
            Math.Round(rightLevel, 4),
            windowMs,
            StereoSilenceFloorDbfs);
    }

    private static double AmplitudeToDbfs(double amplitude, double floorDb)
    {
        if (amplitude <= 1e-6 || double.IsNaN(amplitude) || double.IsInfinity(amplitude))
            return floorDb;

        return Math.Clamp(20.0 * Math.Log10(amplitude), floorDb, 0.0);
    }

    private static double DbfsToMeterLevel(double dbfs)
    {
        if (dbfs <= StereoSilenceFloorDbfs)
            return 0.0;

        return Math.Clamp((dbfs - StereoSilenceFloorDbfs) / (0.0 - StereoSilenceFloorDbfs), 0.0, 1.0);
    }

    private static float SanitizeSample(float sample)
    {
        if (float.IsNaN(sample) || float.IsInfinity(sample))
            return 0f;

        return Math.Clamp(sample, -1.0f, 1.0f);
    }

    private void ClearLocked()
    {
        Array.Clear(_monoRing);
        Array.Clear(_leftRing);
        Array.Clear(_rightRing);
        _writeIndex = 0;
    }

    private static void ComputeRadix2Fft(double[] real, double[] imag)
    {
        int n = real.Length;
        int bits = BitOperations.Log2((uint)n);

        // Bit-reversal permutation
        for (int i = 0; i < n; i++)
        {
            int j = ReverseBits(i, bits);
            if (j > i)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }
        }

        // Iterative Cooley-Tukey butterfly stages
        for (int size = 2; size <= n; size <<= 1)
        {
            int half = size >> 1;
            double angleStep = -2.0 * Math.PI / size;
            double wStepRe = Math.Cos(angleStep);
            double wStepIm = Math.Sin(angleStep);

            for (int start = 0; start < n; start += size)
            {
                double wRe = 1.0;
                double wIm = 0.0;

                for (int k = 0; k < half; k++)
                {
                    int even = start + k;
                    int odd = even + half;

                    double tRe = wRe * real[odd] - wIm * imag[odd];
                    double tIm = wRe * imag[odd] + wIm * real[odd];

                    real[odd] = real[even] - tRe;
                    imag[odd] = imag[even] - tIm;
                    real[even] += tRe;
                    imag[even] += tIm;

                    double nextWRe = wRe * wStepRe - wIm * wStepIm;
                    wIm = wRe * wStepIm + wIm * wStepRe;
                    wRe = nextWRe;
                }
            }
        }
    }

    private static int ReverseBits(int value, int bitCount)
    {
        int reversed = 0;
        for (int i = 0; i < bitCount; i++)
        {
            reversed = (reversed << 1) | (value & 1);
            value >>= 1;
        }

        return reversed;
    }
}
