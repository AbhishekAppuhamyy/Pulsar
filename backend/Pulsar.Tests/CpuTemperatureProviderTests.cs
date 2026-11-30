using Pulsar.Core;
using Xunit;

namespace Pulsar.Tests;

public sealed class CpuTemperatureProviderTests
{
    private sealed class StubProvider(string sourceName, Func<CpuTemperatureReading> reader) : ICpuTemperatureProvider
    {
        public string SourceName { get; } = sourceName;
        public CpuTemperatureReading TryRead() => reader();
    }

    [Theory]
    [InlineData(0x0001003D, true, 61.0)]
    [InlineData(0x0001005F, true, 95.0)]
    [InlineData(0x00010028, true, 40.0)]
    [InlineData(0x00010000, false, 0.0)]   // 0 C is implausible / uninitialized
    [InlineData(0x0000003D, false, 0.0)]   // missing 0x00010000 presence flag
    [InlineData(0x000100FF, false, 0.0)]   // 255 C out of plausible range
    [InlineData(unchecked((int)0xFFFFFFFF), false, 0.0)]
    public void AsusDstsTemperatureDecoderValidatesFlagAndRange(int raw, bool expectedOk, double expectedTemp)
    {
        bool ok = CpuTemperatureValidator.TryDecodeAsusDstsTemperature(raw, out double tempC);
        Assert.Equal(expectedOk, ok);
        if (expectedOk)
            Assert.Equal(expectedTemp, tempC);
    }

    [Fact]
    public void CompositeProviderPrefersPrimaryAndFallsBackWhenPrimaryUnavailable()
    {
        var primaryWorking = new StubProvider("LibreHardwareMonitor",
            () => new CpuTemperatureReading(58.4, "LibreHardwareMonitor", null));
        var fallback = new StubProvider("ASUS System Control Interface (ATKACPI Read-Only)",
            () => new CpuTemperatureReading(61.0, "ASUS System Control Interface (ATKACPI Read-Only)", null));

        CpuTemperatureReading primaryResult = new CompositeCpuTemperatureProvider([primaryWorking, fallback]).Read();
        Assert.Equal(58.4, primaryResult.TemperatureC);
        Assert.Equal("LibreHardwareMonitor", primaryResult.SourceName);
        Assert.Null(primaryResult.UnavailableReasonCode);

        var primaryDenied = new StubProvider("LibreHardwareMonitor",
            () => new CpuTemperatureReading(null, "LibreHardwareMonitor", UnavailableReason.AccessDenied));

        CpuTemperatureReading fallbackResult = new CompositeCpuTemperatureProvider([primaryDenied, fallback]).Read();
        Assert.Equal(61.0, fallbackResult.TemperatureC);
        Assert.Equal("ASUS System Control Interface (ATKACPI Read-Only)", fallbackResult.SourceName);
        Assert.Null(fallbackResult.UnavailableReasonCode);
    }

    [Fact]
    public void CompositeProviderReturnsUnavailableWithoutFabricatingWhenAllFail()
    {
        var primaryDenied = new StubProvider("LibreHardwareMonitor",
            () => new CpuTemperatureReading(null, "LibreHardwareMonitor", UnavailableReason.AccessDenied));
        var throwingFallback = new StubProvider("ThrowingFallback",
            () => throw new InvalidOperationException("Simulated provider failure"));
        var implausibleFallback = new StubProvider("BogusSensor",
            () => new CpuTemperatureReading(double.NaN, "BogusSensor", null));

        CpuTemperatureReading result = new CompositeCpuTemperatureProvider(
            [primaryDenied, throwingFallback, implausibleFallback]).Read();

        Assert.Null(result.TemperatureC);
        Assert.Equal("Unavailable", result.SourceName);
        Assert.Equal(UnavailableReason.AccessDenied, result.UnavailableReasonCode);
    }
}
