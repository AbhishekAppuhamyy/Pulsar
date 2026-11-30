using Pulsar.Core;
using Xunit;

namespace Pulsar.Tests;

public sealed class AudioDspTests
{
    private static float[] GenerateInterleavedSine(
        int sampleRate,
        int frames,
        double freqHz,
        float leftAmp,
        float rightAmp)
    {
        float[] buffer = new float[frames * 2];
        for (int n = 0; n < frames; n++)
        {
            double s = Math.Sin(2.0 * Math.PI * freqHz * n / sampleRate);
            buffer[n * 2] = (float)(s * leftAmp);
            buffer[n * 2 + 1] = (float)(s * rightAmp);
        }

        return buffer;
    }

    private static int FindExpectedBand(IReadOnlyList<FrequencyBandDefinition> defs, double freqHz)
    {
        for (int i = 0; i < defs.Count; i++)
        {
            if (freqHz >= defs[i].LowHz && freqHz <= defs[i].HighHz)
                return i;
        }

        return defs.Count - 1;
    }

    [Theory]
    [InlineData(48_000, 100.0)]
    [InlineData(48_000, 1_000.0)]
    [InlineData(48_000, 8_000.0)]
    [InlineData(44_100, 1_000.0)]
    [InlineData(96_000, 1_000.0)]
    public void SyntheticSinePeaksInExpectedFrequencyBandAcrossSampleRates(int sampleRate, double freqHz)
    {
        var dsp = new AudioSpectrumProcessor(sampleRate, channels: 2);
        float[] pcm = GenerateInterleavedSine(sampleRate, AudioSpectrumProcessor.FftSize, freqHz, 0.5f, 0.5f);
        dsp.PushInterleavedFloat(pcm, channels: 2);

        SpectrumFrameData frame = dsp.ProcessFrame();

        Assert.Equal(SpectrumState.Active, frame.State);
        Assert.Equal(24, frame.Bands.Length);
        Assert.All(frame.Bands, b => Assert.InRange(b, 0, 255));

        int peakBand = Array.IndexOf(frame.Bands, frame.Bands.Max());
        int expectedBand = FindExpectedBand(dsp.BandDefinitions, freqHz);
        Assert.InRange(Math.Abs(peakBand - expectedBand), 0, 1);
        Assert.True(frame.Bands[peakBand] > 150);
    }

    [Fact]
    public void SilenceAndDrainingReturnZeroLevelsAndSilenceState()
    {
        var dsp = new AudioSpectrumProcessor(48_000, channels: 2);
        float[] tone = GenerateInterleavedSine(48_000, AudioSpectrumProcessor.FftSize, 1000.0, 0.5f, 0.5f);
        dsp.PushInterleavedFloat(tone, channels: 2);
        Assert.Equal(SpectrumState.Active, dsp.ProcessFrame().State);

        // Drain full ring buffer with silence
        dsp.PushSilenceFrames(AudioSpectrumProcessor.FftSize);
        SpectrumFrameData silent = dsp.ProcessFrame();

        Assert.Equal(SpectrumState.Silence, silent.State);
        Assert.All(silent.Bands, b => Assert.Equal(0, b));
        Assert.NotNull(silent.Stereo);
        Assert.Equal(0.0, silent.Stereo!.LeftLevel);
        Assert.Equal(0.0, silent.Stereo.RightLevel);
    }

    [Fact]
    public void InvalidSamplesAndClippingAreSafelyBounded()
    {
        var dsp = new AudioSpectrumProcessor(48_000, channels: 2);
        float[] bad = new float[AudioSpectrumProcessor.FftSize * 2];
        for (int i = 0; i < bad.Length; i += 4)
        {
            bad[i] = float.NaN;
            bad[i + 1] = float.PositiveInfinity;
            bad[i + 2] = 5.0f;   // clipped positive
            bad[i + 3] = -5.0f;  // clipped negative
        }

        dsp.PushInterleavedFloat(bad, channels: 2);
        SpectrumFrameData frame = dsp.ProcessFrame();

        Assert.Equal(24, frame.Bands.Length);
        Assert.All(frame.Bands, b => Assert.InRange(b, 0, 255));
        Assert.NotNull(frame.Stereo);
        Assert.InRange(frame.Stereo!.LeftLevel, 0.0, 1.0);
        Assert.InRange(frame.Stereo.RightLevel, 0.0, 1.0);
        Assert.True(frame.Stereo.LeftRmsDbfs <= 0.0);
        Assert.True(frame.Stereo.RightRmsDbfs <= 0.0);
    }

    [Fact]
    public void LeftAndRightStereoChannelsAreMeasuredIndependently()
    {
        var dsp = new AudioSpectrumProcessor(48_000, channels: 2);

        // Left-only 1 kHz sine
        float[] leftOnly = GenerateInterleavedSine(48_000, AudioSpectrumProcessor.FftSize, 1000.0, leftAmp: 0.8f, rightAmp: 0.0f);
        dsp.PushInterleavedFloat(leftOnly, channels: 2);
        SpectrumFrameData leftFrame = dsp.ProcessFrame();

        Assert.NotNull(leftFrame.Stereo);
        Assert.Equal(StereoChannelLayout.Stereo, leftFrame.Stereo!.ChannelLayout);
        Assert.True(leftFrame.Stereo.LeftLevel > 0.7);
        Assert.Equal(0.0, leftFrame.Stereo.RightLevel);
        Assert.True(leftFrame.Stereo.LeftRmsDbfs > -10.0);
        Assert.Equal(AudioSpectrumProcessor.SpectrumFloorDbfs, leftFrame.Stereo.RightRmsDbfs);

        // Right-only 1 kHz sine
        float[] rightOnly = GenerateInterleavedSine(48_000, AudioSpectrumProcessor.FftSize, 1000.0, leftAmp: 0.0f, rightAmp: 0.8f);
        dsp.PushInterleavedFloat(rightOnly, channels: 2);
        SpectrumFrameData rightFrame = dsp.ProcessFrame();

        Assert.Equal(0.0, rightFrame.Stereo!.LeftLevel);
        Assert.True(rightFrame.Stereo.RightLevel > 0.7);
    }

    [Fact]
    public void MonoInputReportsMonoLayoutAndEqualChannelLevels()
    {
        var dsp = new AudioSpectrumProcessor(48_000, channels: 1);
        float[] mono = new float[AudioSpectrumProcessor.FftSize];
        for (int n = 0; n < mono.Length; n++)
            mono[n] = (float)(0.5 * Math.Sin(2.0 * Math.PI * 1000.0 * n / 48_000));

        dsp.PushInterleavedFloat(mono, channels: 1);
        SpectrumFrameData frame = dsp.ProcessFrame();

        Assert.Equal(SpectrumState.Active, frame.State);
        Assert.Equal(StereoChannelLayout.Mono, frame.Stereo!.ChannelLayout);
        Assert.Equal(frame.Stereo.LeftLevel, frame.Stereo.RightLevel);
        Assert.True(frame.Stereo.LeftLevel > 0.5);
    }

    [Fact]
    public void Pcm16IngestionAndUnavailableFrameContractWork()
    {
        var dsp = new AudioSpectrumProcessor(48_000, channels: 2);
        short[] pcm16 = new short[AudioSpectrumProcessor.FftSize * 2];
        for (int n = 0; n < AudioSpectrumProcessor.FftSize; n++)
        {
            short val = (short)(Math.Sin(2.0 * Math.PI * 1000.0 * n / 48_000) * 16_000);
            pcm16[n * 2] = val;
            pcm16[n * 2 + 1] = 0;
        }

        dsp.PushInterleavedPcm16(pcm16, channels: 2);
        SpectrumFrameData frame = dsp.ProcessFrame();
        Assert.Equal(SpectrumState.Active, frame.State);
        Assert.True(frame.Stereo!.LeftLevel > 0.5);
        Assert.Equal(0.0, frame.Stereo.RightLevel);

        SpectrumFrameData unavail = AudioSpectrumProcessor.CreateUnavailableFrame();
        Assert.Equal(SpectrumState.Unavailable, unavail.State);
        Assert.Equal(24, unavail.Bands.Length);
        Assert.All(unavail.Bands, b => Assert.Equal(0, b));
        Assert.Equal(StereoChannelLayout.Unsupported, unavail.Stereo!.ChannelLayout);
    }
}
