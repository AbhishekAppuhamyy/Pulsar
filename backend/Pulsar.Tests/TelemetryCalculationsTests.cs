using Pulsar.Core;
using Xunit;

namespace Pulsar.Tests;

public sealed class TelemetryCalculationsTests
{
    [Fact]
    public void CpuUsageFromSystemTimesComputesAccurateDeltaAndHandlesReset()
    {
        // Total delta = (200 - 100) + (100 - 50) = 150; idle delta = 130 - 100 = 30 -> busy = 120 / 150 = 80.0%
        double? usage = TelemetryCalculations.CpuUsageFromSystemTimes(
            prevIdle: 100, prevKernel: 100, prevUser: 50,
            currIdle: 130, currKernel: 200, currUser: 100);
        Assert.Equal(80.0, usage);

        // Counter reset returns null instead of negative or spike
        Assert.Null(TelemetryCalculations.CpuUsageFromSystemTimes(
            prevIdle: 200, prevKernel: 300, prevUser: 100,
            currIdle: 50, currKernel: 100, currUser: 20));

        // Zero elapsed returns null
        Assert.Null(TelemetryCalculations.CpuUsageFromSystemTimes(
            prevIdle: 100, prevKernel: 100, prevUser: 50,
            currIdle: 100, currKernel: 100, currUser: 50));
    }

    [Fact]
    public void RamUsagePercentValidatesPositiveTotal()
    {
        Assert.Equal(50.0, TelemetryCalculations.RamUsagePercent(8L * 1024 * 1024 * 1024, 16L * 1024 * 1024 * 1024));
        Assert.Equal(0.0, TelemetryCalculations.RamUsagePercent(0, 16L * 1024 * 1024 * 1024));
        Assert.Null(TelemetryCalculations.RamUsagePercent(100, 0));
        Assert.Null(TelemetryCalculations.RamUsagePercent(100, -1));
        Assert.Null(TelemetryCalculations.RamUsagePercent(null, 100));
    }

    [Fact]
    public void SelectPreferredGpuDefaultsToDiscreteAndHonorsExplicitSelection()
    {
        var intel = new GpuAdapterInfo("/gpu-intel/0", "Intel(R) UHD Graphics", IsDiscrete: false);
        var nvidia = new GpuAdapterInfo("/gpu-nvidia/0", "NVIDIA GeForce RTX 4060 Laptop GPU", IsDiscrete: true);
        var gpus = new[] { intel, nvidia };

        Assert.Equal(nvidia, TelemetryCalculations.SelectPreferredGpu(gpus, preferredGpuId: null));
        Assert.Equal(intel, TelemetryCalculations.SelectPreferredGpu(gpus, preferredGpuId: intel.Id));
        Assert.Equal(nvidia, TelemetryCalculations.SelectPreferredGpu(gpus, preferredGpuId: "/gpu-missing/0"));
        Assert.Null(TelemetryCalculations.SelectPreferredGpu(Array.Empty<GpuAdapterInfo>(), null));
    }

    [Fact]
    public void BuildMetricsDataDistinguishesZeroFromMissingAndRecordsReasons()
    {
        MetricsData data = TelemetryCalculations.BuildMetricsData(
            cpuUsagePct: 0.0,
            cpuUsageUnavailableReason: null,
            cpuTempC: null,
            cpuTempUnavailableReason: UnavailableReason.AccessDenied,
            gpuName: "NVIDIA GeForce RTX 4060 Laptop GPU",
            gpuUsagePct: 0.0,
            gpuUsageUnavailableReason: null,
            gpuTempC: 0.0,
            gpuTempUnavailableReason: null,
            ramUsedBytes: 8_000_000_000,
            ramTotalBytes: 16_000_000_000,
            ramUnavailableReason: null,
            networkAdapterName: "Wi-Fi",
            rxBytesPerSec: 0.0,
            txBytesPerSec: null,
            networkUnavailableReason: UnavailableReason.WarmingUp);

        // Exact zero values remain numeric and are NOT marked unavailable
        Assert.Equal(0.0, data.Cpu.UsagePct);
        Assert.Equal(0.0, data.Gpu.UsagePct);
        Assert.Equal(0.0, data.Gpu.TempC);
        Assert.Equal(0.0, data.Network.RxBytesPerSec);
        Assert.DoesNotContain("cpu.usagePct", data.Unavailable.Keys);
        Assert.DoesNotContain("gpu.usagePct", data.Unavailable.Keys);
        Assert.DoesNotContain("gpu.tempC", data.Unavailable.Keys);
        Assert.DoesNotContain("network.rxBytesPerSec", data.Unavailable.Keys);

        // Missing readings are null and carry explicit reasons
        Assert.Null(data.Cpu.TempC);
        Assert.Equal(UnavailableReason.AccessDenied, data.Unavailable["cpu.tempC"]);
        Assert.Null(data.Network.TxBytesPerSec);
        Assert.Equal(UnavailableReason.WarmingUp, data.Unavailable["network.txBytesPerSec"]);
    }
}
