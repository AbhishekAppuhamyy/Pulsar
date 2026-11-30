using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;
using Pulsar.Core;

namespace Pulsar.Desktop;

public sealed class WindowsHardwareMonitor : IDisposable
{
    private sealed record GpuMeasurement(
        GpuAdapterInfo Info,
        double? UsagePct,
        string? UsageUnavailableReason,
        double? TempC,
        string? TempUnavailableReason);

    private readonly Lock _gate = new();
    private readonly TimeProvider _timeProvider;
    private readonly WindowsCpuTimesProvider _cpuTimes = new();
    private readonly WindowsNetworkThroughputProvider _network = new();
    private readonly NvmlGpuProvider _nvml = new();
    private readonly AsusAcpiCpuTemperatureProvider _asusCpuTemp = new();
    private readonly Computer _computer;

    private bool _lhmOpened;
    private bool _disposed;
    private string? _selectedGpuId;

    public WindowsHardwareMonitor(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = false,
            IsMotherboardEnabled = false,
            IsControllerEnabled = false,
            IsNetworkEnabled = false,
            IsStorageEnabled = false
        };

        TryOpenLhm();
        // Prime GetSystemTimes baseline so fallback is ready immediately if needed.
        _cpuTimes.SampleUsagePercent();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public bool IsNvmlAvailable => _nvml.IsAvailable;

    public void SelectGpu(string? gpuId)
    {
        lock (_gate)
        {
            _selectedGpuId = string.IsNullOrWhiteSpace(gpuId) ? null : gpuId;
        }
    }

    public void SelectNetworkAdapter(string? adapterId)
    {
        _network.SelectAdapter(adapterId);
    }

    public void ResetBaselines()
    {
        _cpuTimes.ResetBaseline();
        _network.ResetBaseline();
    }

    public HardwareTelemetrySample Sample()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();

        double? cpuUsage = null;
        string? cpuUsageReason = null;
        double? cpuTemp = null;
        string? cpuTempReason = null;

        var gpus = new List<GpuMeasurement>();
        IReadOnlyList<NvmlGpuReading> nvmlReadings = Array.Empty<NvmlGpuReading>();
        try
        {
            nvmlReadings = _nvml.ReadAll();
        }
        catch
        {
        }

        lock (_gate)
        {
            if (_disposed)
            {
                MetricsData empty = TelemetryCalculations.BuildMetricsData(
                    null, UnavailableReason.ProviderError,
                    null, UnavailableReason.ProviderError,
                    null, null, UnavailableReason.ProviderError, null, UnavailableReason.ProviderError,
                    null, null, UnavailableReason.ProviderError,
                    null, null, null, UnavailableReason.ProviderError);
                return new HardwareTelemetrySample(
                    empty, null, null, Array.Empty<GpuAdapterInfo>(), null,
                    Array.Empty<NetworkAdapterInfo>(), null, now);
            }

            if (_lhmOpened)
            {
                try
                {
                    ReadLhmSensors(nvmlReadings, out cpuUsage, out cpuUsageReason, out cpuTemp, out cpuTempReason, gpus);
                }
                catch
                {
                    cpuUsageReason = UnavailableReason.ProviderError;
                    cpuTempReason = UnavailableReason.ProviderError;
                }
            }
            else
            {
                cpuTempReason = UnavailableReason.ProviderError;
            }
        }

        // Fallback to Windows GetSystemTimes if LHM did not provide CPU utilization.
        double? systemTimesCpu = _cpuTimes.SampleUsagePercent();
        if (cpuUsage is null)
        {
            cpuUsage = systemTimesCpu;
            cpuUsageReason = cpuUsage is null ? UnavailableReason.WarmingUp : null;
        }

        // Modular CPU temperature provider fallback chain:
        // 1. LibreHardwareMonitor CPU Package / Core temperature
        // 2. Read-only ASUS System Control Interface (ATKACPI DSTS 0x00120094)
        var cpuTempChain = new CompositeCpuTemperatureProvider(
        [
            new DirectCpuTempProvider("LibreHardwareMonitor", cpuTemp, cpuTempReason),
            _asusCpuTemp
        ]);
        CpuTemperatureReading resolvedCpuTemp = cpuTempChain.Read();
        cpuTemp = resolvedCpuTemp.TemperatureC;
        cpuTempReason = resolvedCpuTemp.UnavailableReasonCode;

        // Add any NVML GPUs not already represented by LHM.
        foreach (NvmlGpuReading nv in nvmlReadings)
        {
            bool alreadyPresent = gpus.Any(g =>
                string.Equals(g.Info.Name, nv.Name, StringComparison.OrdinalIgnoreCase)
                || g.Info.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase));
            if (!alreadyPresent)
            {
                var info = new GpuAdapterInfo($"nvml:{nv.Index}", nv.Name, IsDiscrete: true);
                gpus.Add(new GpuMeasurement(
                    info,
                    nv.UsagePct,
                    nv.UsagePct is null ? UnavailableReason.NoReading : null,
                    nv.TempC,
                    nv.TempC is null ? UnavailableReason.NoReading : null));
            }
        }

        IReadOnlyList<GpuAdapterInfo> gpuList = gpus.Select(g => g.Info).ToList();
        string? preferredGpuId;
        lock (_gate) preferredGpuId = _selectedGpuId;

        GpuAdapterInfo? selectedGpuInfo = TelemetryCalculations.SelectPreferredGpu(gpuList, preferredGpuId);
        GpuMeasurement? selectedGpu = selectedGpuInfo is null
            ? null
            : gpus.FirstOrDefault(g => string.Equals(g.Info.Id, selectedGpuInfo.Id, StringComparison.Ordinal));

        long? ramUsed = null;
        long? ramTotal = null;
        long? ramAvail = null;
        string? ramReason = null;
        if (WindowsMemoryProvider.TryRead(out PhysicalMemoryReading? mem) && mem is not null)
        {
            ramUsed = mem.UsedBytes;
            ramTotal = mem.TotalBytes;
            ramAvail = mem.AvailableBytes;
        }
        else
        {
            ramReason = UnavailableReason.ProviderError;
        }

        NetworkThroughputSample net = _network.Sample();

        MetricsData metrics = TelemetryCalculations.BuildMetricsData(
            cpuUsage,
            cpuUsageReason,
            cpuTemp,
            cpuTempReason,
            selectedGpu?.Info.Name,
            selectedGpu?.UsagePct,
            selectedGpu?.UsageUnavailableReason ?? UnavailableReason.NoReading,
            selectedGpu?.TempC,
            selectedGpu?.TempUnavailableReason ?? UnavailableReason.NoReading,
            ramUsed,
            ramTotal,
            ramReason,
            net.AdapterName,
            net.RxBytesPerSec,
            net.TxBytesPerSec,
            net.UnavailableReasonCode);

        double? ramPct = TelemetryCalculations.RamUsagePercent(metrics.Ram.UsedBytes, metrics.Ram.TotalBytes);

        return new HardwareTelemetrySample(
            metrics,
            ramAvail,
            ramPct,
            gpuList,
            selectedGpuInfo?.Id,
            net.AvailableAdapters,
            net.AdapterId,
            now,
            resolvedCpuTemp.SourceName);
    }

    private sealed class DirectCpuTempProvider(
        string sourceName,
        double? value,
        string? unavailableReason) : ICpuTemperatureProvider
    {
        public string SourceName { get; } = sourceName;
        public CpuTemperatureReading TryRead() =>
            new(value, SourceName, value.HasValue ? null : unavailableReason);
    }

    private void ReadLhmSensors(
        IReadOnlyList<NvmlGpuReading> nvmlReadings,
        out double? cpuUsage,
        out string? cpuUsageReason,
        out double? cpuTemp,
        out string? cpuTempReason,
        List<GpuMeasurement> gpus)
    {
        cpuUsage = null;
        cpuUsageReason = null;
        cpuTemp = null;
        cpuTempReason = null;

        bool sawCpuTempSensor = false;

        foreach (IHardware hardware in _computer.Hardware)
        {
            try
            {
                hardware.Update();
            }
            catch
            {
                continue;
            }

            if (hardware.HardwareType == HardwareType.Cpu)
            {
                ISensor? totalLoad = hardware.Sensors.FirstOrDefault(s =>
                    s.SensorType == SensorType.Load &&
                    string.Equals(s.Name, "CPU Total", StringComparison.OrdinalIgnoreCase));
                if (totalLoad?.Value is float cpuVal)
                    cpuUsage = cpuVal;

                var tempSensors = hardware.Sensors
                    .Where(s => s.SensorType == SensorType.Temperature
                        && !s.Name.Contains("Distance to TjMax", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (tempSensors.Count > 0)
                    sawCpuTempSensor = true;

                ISensor? preferredTemp =
                    tempSensors.FirstOrDefault(s => string.Equals(s.Name, "CPU Package", StringComparison.OrdinalIgnoreCase) && s.Value.HasValue)
                    ?? tempSensors.FirstOrDefault(s => string.Equals(s.Name, "Core Average", StringComparison.OrdinalIgnoreCase) && s.Value.HasValue)
                    ?? tempSensors.FirstOrDefault(s => string.Equals(s.Name, "Core Max", StringComparison.OrdinalIgnoreCase) && s.Value.HasValue)
                    ?? tempSensors.FirstOrDefault(s => s.Value.HasValue);

                if (preferredTemp?.Value is float tempVal)
                    cpuTemp = tempVal;
            }
            else if (hardware.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            {
                bool isDiscrete = IsDiscreteGpu(hardware);
                string gpuId = hardware.Identifier.ToString();
                var info = new GpuAdapterInfo(gpuId, hardware.Name, isDiscrete);

                double? gpuUsage = ReadGpuLoad(hardware);
                double? gpuTemp = ReadGpuTemp(hardware);

                // Apply NVML fallback for NVIDIA GPUs if LHM returned null.
                if (hardware.HardwareType == HardwareType.GpuNvidia && nvmlReadings.Count > 0)
                {
                    NvmlGpuReading? matchedNvml = nvmlReadings.FirstOrDefault(n =>
                        string.Equals(n.Name, hardware.Name, StringComparison.OrdinalIgnoreCase))
                        ?? nvmlReadings[0];

                    gpuUsage ??= matchedNvml.UsagePct;
                    gpuTemp ??= matchedNvml.TempC;
                }

                gpus.Add(new GpuMeasurement(
                    info,
                    gpuUsage,
                    gpuUsage is null ? UnavailableReason.NoReading : null,
                    gpuTemp,
                    gpuTemp is null ? UnavailableReason.NoReading : null));
            }
        }

        if (cpuTemp is null)
        {
            // When LHM enumerates Intel/AMD CPU thermal sensors but values are null under a standard user,
            // kernel MSR access is unavailable without elevated/driver privileges.
            cpuTempReason = sawCpuTempSensor ? UnavailableReason.AccessDenied : UnavailableReason.NoReading;
        }
    }

    private static bool IsDiscreteGpu(IHardware hardware)
    {
        if (hardware.HardwareType == HardwareType.GpuNvidia)
            return true;
        if (hardware.HardwareType == HardwareType.GpuIntel)
            return hardware.Name.Contains("Arc", StringComparison.OrdinalIgnoreCase);
        if (hardware.HardwareType == HardwareType.GpuAmd)
            return !hardware.Name.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    private static double? ReadGpuLoad(IHardware hardware)
    {
        ISensor? coreLoad = hardware.Sensors.FirstOrDefault(s =>
            s.SensorType == SensorType.Load &&
            string.Equals(s.Name, "GPU Core", StringComparison.OrdinalIgnoreCase) &&
            s.Value.HasValue);
        if (coreLoad?.Value is float coreVal)
            return coreVal;

        ISensor? d3d3d = hardware.Sensors.FirstOrDefault(s =>
            s.SensorType == SensorType.Load &&
            string.Equals(s.Name, "D3D 3D", StringComparison.OrdinalIgnoreCase) &&
            s.Value.HasValue);
        if (d3d3d?.Value is float d3dVal)
            return d3dVal;

        float? maxD3d = hardware.Sensors
            .Where(s => s.SensorType == SensorType.Load &&
                        s.Name.StartsWith("D3D", StringComparison.OrdinalIgnoreCase) &&
                        s.Value.HasValue)
            .Select(s => s.Value)
            .Max();
        return maxD3d;
    }

    private static double? ReadGpuTemp(IHardware hardware)
    {
        ISensor? coreTemp = hardware.Sensors.FirstOrDefault(s =>
            s.SensorType == SensorType.Temperature &&
            string.Equals(s.Name, "GPU Core", StringComparison.OrdinalIgnoreCase) &&
            s.Value.HasValue);
        if (coreTemp?.Value is float val)
            return val;

        ISensor? anyTemp = hardware.Sensors.FirstOrDefault(s =>
            s.SensorType == SensorType.Temperature && s.Value.HasValue);
        return anyTemp?.Value;
    }

    private void TryOpenLhm()
    {
        try
        {
            _computer.Open();
            _lhmOpened = true;
        }
        catch
        {
            _lhmOpened = false;
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            ResetBaselines();
        }
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_lhmOpened)
            {
                try { _computer.Close(); }
                catch { }
                _lhmOpened = false;
            }
        }

        _nvml.Dispose();
        _asusCpuTemp.Dispose();
    }
}
