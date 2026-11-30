namespace Pulsar.Core;

public sealed record GpuAdapterInfo(
    string Id,
    string Name,
    bool IsDiscrete)
{
    public string DisplayLabel => IsDiscrete ? $"{Name} (Discrete)" : $"{Name} (Integrated)";
}

public sealed record NetworkAdapterInfo(
    string Id,
    string Name);

public sealed record HardwareTelemetrySample(
    MetricsData Metrics,
    long? AvailableRamBytes,
    double? RamUsagePct,
    IReadOnlyList<GpuAdapterInfo> AvailableGpus,
    string? SelectedGpuId,
    IReadOnlyList<NetworkAdapterInfo> AvailableNetworkAdapters,
    string? SelectedNetworkAdapterId,
    DateTimeOffset SampledAt,
    string CpuTemperatureSource = "Unavailable");
