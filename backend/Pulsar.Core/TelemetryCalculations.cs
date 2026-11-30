namespace Pulsar.Core;

public static class TelemetryCalculations
{
    public static double? CpuUsageFromSystemTimes(
        ulong prevIdle,
        ulong prevKernel,
        ulong prevUser,
        ulong currIdle,
        ulong currKernel,
        ulong currUser)
    {
        if (currIdle < prevIdle || currKernel < prevKernel || currUser < prevUser)
            return null;

        ulong idleDelta = currIdle - prevIdle;
        ulong kernelDelta = currKernel - prevKernel;
        ulong userDelta = currUser - prevUser;
        ulong totalDelta = kernelDelta + userDelta;
        if (totalDelta == 0 || idleDelta > totalDelta)
            return null;

        double busy = (double)(totalDelta - idleDelta) / totalDelta * 100.0;
        return Math.Round(Math.Clamp(busy, 0.0, 100.0), 1);
    }

    public static double? RamUsagePercent(long? usedBytes, long? totalBytes)
    {
        if (usedBytes is null or < 0 || totalBytes is null or <= 0)
            return null;

        double pct = (double)usedBytes.Value / totalBytes.Value * 100.0;
        return Math.Round(Math.Clamp(pct, 0.0, 100.0), 1);
    }

    public static double? SanitizeFinite(double? value, double min, double max, int decimals = 1)
    {
        if (value is null || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
            return null;

        return Math.Round(Math.Clamp(value.Value, min, max), decimals);
    }

    public static double? SanitizeNonNegativeRate(double? value)
    {
        if (value is null || double.IsNaN(value.Value) || double.IsInfinity(value.Value) || value.Value < 0)
            return null;

        return Math.Round(value.Value, 1);
    }

    public static GpuAdapterInfo? SelectPreferredGpu(
        IReadOnlyList<GpuAdapterInfo> gpus,
        string? preferredGpuId)
    {
        if (gpus.Count == 0)
            return null;

        if (!string.IsNullOrWhiteSpace(preferredGpuId))
        {
            GpuAdapterInfo? matched = gpus.FirstOrDefault(g =>
                string.Equals(g.Id, preferredGpuId, StringComparison.Ordinal));
            if (matched is not null)
                return matched;
        }

        return gpus.FirstOrDefault(g => g.IsDiscrete) ?? gpus[0];
    }

    public static MetricsData BuildMetricsData(
        double? cpuUsagePct,
        string? cpuUsageUnavailableReason,
        double? cpuTempC,
        string? cpuTempUnavailableReason,
        string? gpuName,
        double? gpuUsagePct,
        string? gpuUsageUnavailableReason,
        double? gpuTempC,
        string? gpuTempUnavailableReason,
        long? ramUsedBytes,
        long? ramTotalBytes,
        string? ramUnavailableReason,
        string? networkAdapterName,
        double? rxBytesPerSec,
        double? txBytesPerSec,
        string? networkUnavailableReason)
    {
        var unavailable = new Dictionary<string, string>(StringComparer.Ordinal);

        double? safeCpuUsage = SanitizeFinite(cpuUsagePct, 0.0, 100.0);
        if (safeCpuUsage is null)
            unavailable["cpu.usagePct"] = cpuUsageUnavailableReason ?? UnavailableReason.NoReading;

        double? safeCpuTemp = SanitizeFinite(cpuTempC, -50.0, 150.0);
        if (safeCpuTemp is null)
            unavailable["cpu.tempC"] = cpuTempUnavailableReason ?? UnavailableReason.NoReading;

        double? safeGpuUsage = SanitizeFinite(gpuUsagePct, 0.0, 100.0);
        if (safeGpuUsage is null)
            unavailable["gpu.usagePct"] = gpuUsageUnavailableReason ?? UnavailableReason.NoReading;

        double? safeGpuTemp = SanitizeFinite(gpuTempC, -50.0, 150.0);
        if (safeGpuTemp is null)
            unavailable["gpu.tempC"] = gpuTempUnavailableReason ?? UnavailableReason.NoReading;

        long? safeRamUsed = ramUsedBytes is >= 0 ? ramUsedBytes : null;
        long? safeRamTotal = ramTotalBytes is > 0 ? ramTotalBytes : null;
        if (safeRamUsed is null)
            unavailable["ram.usedBytes"] = ramUnavailableReason ?? UnavailableReason.NoReading;
        if (safeRamTotal is null)
            unavailable["ram.totalBytes"] = ramUnavailableReason ?? UnavailableReason.NoReading;

        double? safeRx = SanitizeNonNegativeRate(rxBytesPerSec);
        double? safeTx = SanitizeNonNegativeRate(txBytesPerSec);
        if (safeRx is null)
            unavailable["network.rxBytesPerSec"] = networkUnavailableReason ?? UnavailableReason.NoReading;
        if (safeTx is null)
            unavailable["network.txBytesPerSec"] = networkUnavailableReason ?? UnavailableReason.NoReading;

        return new MetricsData(
            new CpuMetrics(safeCpuUsage, safeCpuTemp),
            new GpuMetrics(string.IsNullOrWhiteSpace(gpuName) ? null : gpuName, safeGpuUsage, safeGpuTemp),
            new RamMetrics(safeRamUsed, safeRamTotal),
            new NetworkMetrics(string.IsNullOrWhiteSpace(networkAdapterName) ? null : networkAdapterName, safeRx, safeTx),
            unavailable);
    }
}
