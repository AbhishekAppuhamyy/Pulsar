# Phase 4 · Real Hardware Telemetry

Phase 4 replaces fixture hardware metrics in Pulsar Desktop with real-time 1 Hz Windows hardware telemetry connected directly to the approved SignalR transport (`MetricsUpdated` / `Snapshot`) and exposed in an explicitly labeled local WPF diagnostic view. All 11 existing dashboard presets, appearance controls, fixture browser preview isolation and Phase 3 security controls are preserved untouched.

## Implemented hardware providers

- **Core models & deterministic calculations (`backend/Pulsar.Core/`)**:
  - `HardwareModels.cs`: `GpuAdapterInfo`, `NetworkAdapterInfo` and `HardwareTelemetrySample` (carrying real `MetricsData`, `AvailableRamBytes`, `RamUsagePct` and dynamically detected GPU/network adapter lists).
  - `TelemetryCalculations.cs`: `CpuUsageFromSystemTimes`, `RamUsagePercent`, `SelectPreferredGpu` (prefers discrete GPU over integrated by default while honoring explicit selection), finite-value clamping and `BuildMetricsData` (distinguishes exact `0` from `null` and populates the V1 `unavailable` reason map).
- **Windows native & LibreHardwareMonitor providers (`backend/Pulsar.Desktop/`)**:
  - `WindowsMemoryProvider.cs`: atomic physical memory reads (`TotalBytes`, `AvailableBytes`, `UsedBytes`) via `GlobalMemoryStatusEx` (`kernel32.dll`).
  - `WindowsCpuTimesProvider.cs`: standard-user aggregate CPU utilization fallback via `GetSystemTimes` (`kernel32.dll`) with baseline reset support.
  - `NvmlGpuProvider.cs`: optional native P/Invoke fallback to `nvml.dll` (`nvmlInit_v2`, `nvmlDeviceGetCount_v2`, `nvmlDeviceGetHandleByIndex_v2`, `nvmlDeviceGetName`, `nvmlDeviceGetUtilizationRates`, `nvmlDeviceGetTemperature`, `nvmlShutdown`) for NVIDIA GPUs.
  - `WindowsNetworkThroughputProvider.cs`: physical adapter byte-counter delta calculation using `GetIPStatistics()` and monotonic `Stopwatch.GetTimestamp()` via `NetworkRate.BytesPerSecond`, excluding VPN, loopback and virtual adapters via `LanInterfacePolicy.IsExcludedAdapter`, and emitting `null` + `warmingUp` on first read, adapter switch, counter reset or resume.
  - `WindowsHardwareMonitor.cs`: opens `LibreHardwareMonitor.Hardware.Computer` with only `IsCpuEnabled = true` and `IsGpuEnabled = true` to avoid unnecessary hardware polling, combines LHM + NVML fallback + `WindowsCpuTimesProvider` + `WindowsMemoryProvider` + `WindowsNetworkThroughputProvider`, supports multi-GPU discovery/selection (always reading load and temperature from the same selected GPU), and subscribes to `SystemEvents.PowerModeChanged` (`Resume`) to reset baselines without spikes.
  - `WindowsTelemetryProvider.cs`: implements `IPulsarDataProvider` with a single 1 Hz `PeriodicTimer` background loop off the WPF UI dispatcher, feeding real `MetricsUpdated` events into `PulsarServerHost` / `StreamBroadcaster` while keeping Phase 5 media and Phase 6 audio spectrum on deterministic fixtures.
  - `ConnectionWindow.cs` & `Program.cs`: adds a **Live Telemetry** tab (explicitly labeled **Live Hardware Telemetry · Local Desktop Diagnostic**) with live 1 Hz metrics, runtime GPU and physical network adapter selectors, explicit unavailable-sensor diagnostics and the live V1 `MetricsUpdated` wire envelope, plus a read-only `--telemetry-check <seconds> <output>` CLI diagnostic.
- **Frontend V1 telemetry contract (`frontend/src/transport/`)**:
  - `protocol.ts`: typed V1 `MetricsData` and `StreamEnvelope` definitions plus `metricsDataToSample()` mapping real wire telemetry (including nullable `cpu.tempC`, nullable GPU readings and exact zeros) into the shared `Sample` contract used by all 6 Performance presets without ever substituting fixture data.
  - `Performance.tsx`: formats non-integer GiB totals cleanly (`15.6 GiB total`) and handles nullable RAM readings safely. The browser entry point (`http://127.0.0.1:4173/`) remains strictly fixture-only.

## Actual hardware detection & reference comparison

Verified on this Windows 11 x64 workstation (`LAPTOP-VK4BQD08`) as a **standard user** (no administrator privileges, no kernel drivers installed, no Windows security changes):

| Metric | Reference tool | Pulsar Desktop (`--telemetry-check 5`) | Status |
| --- | --- | --- | --- |
| Computer name | `LAPTOP-VK4BQD08` | `LAPTOP-VK4BQD08` | Exact match |
| CPU utilization | Windows Task Manager / load job | `15.7%` under load burst, `7.2%–10.4%` at idle | Verified |
| CPU package temp | LHM / WMI / ACPI thermal zone | `null` (`unavailable["cpu.tempC"] = "accessDenied"`), UI displays `N/A` | Expected (see below) |
| Discrete GPU | `nvidia-smi`: `NVIDIA GeForce RTX 4060 Laptop GPU, 31 %, 46 °C` | `NVIDIA GeForce RTX 4060 Laptop GPU`, Load `31.0%`, Temp `46.0 °C` (`NvmlAvailable: True`) | Exact match |
| Integrated GPU | Windows Device Manager / LHM | `Intel(R) UHD Graphics (Integrated)` dynamically detected alongside RTX 4060; selectable at runtime | Verified (2 GPUs detected) |
| Physical RAM | `Win32_OperatingSystem`: `13.30 GiB used / 15.63 GiB total` | `13.48–13.43 GiB used / 2.15–2.20 GiB avail / 15.63 GiB total (85.9%–86.3%)` | Verified |
| Physical Network | `Wi-Fi` (`192.168.1.6/24`) | `Wi-Fi` selected; real RX/TX throughput (`80 B/s` to `21.4 KB/s`); `Radmin VPN`, WSL, VirtualBox, Loopback and Teredo excluded | Verified |

## CPU temperature investigation

- **LibreHardwareMonitor**: enumerates `13th Gen Intel Core i7-13650HX` CPU temperature sensors (`CPU Package`, `Core Average`, `Core Max`, P-Core #1–#6, E-Core #1–#8), but every temperature sensor value returns `null` under a standard user account because reading Intel thermal MSRs (`IA32_PACKAGE_THERM_STATUS` / `IA32_THERM_STATUS`) requires ring-0 kernel driver access (e.g., PawnIO) and Administrator privileges.
- **WMI `root/wmi` `MSAcpi_ThermalZoneTemperature`**: returns `Access Denied` for standard users.
- **WMI `Win32_PerfFormattedData_Counters_ThermalZoneInformation`**: exposes only `\_TZ.TZ00` at a static `301 K` (`27.85 °C`), which is a motherboard/ambient ACPI stub rather than CPU package temperature and must not be misrepresented as CPU temperature.
- **Decision**: Pulsar remains a standard-user process without installing kernel drivers or requesting elevation. When CPU temperature sensors exist but return `null`, Pulsar emits `cpu.tempC = null` with `unavailable["cpu.tempC"] = "accessDenied"` and displays `N/A`.

## Resource consumption measurements

Measured during the 5-second live 1 Hz `WindowsTelemetryProvider` run on `LAPTOP-VK4BQD08` (Intel Core i7-13650HX, 20 logical processors, Release build):

- **Mean host CPU**: `0.48%–0.55%` (within the `≤ 1%` budget in `docs/TESTING.md`).
- **Private memory**: `99.2 MiB` (within the `≤ 150 MiB` budget in `docs/TESTING.md`).
- **Working set**: `130.8–131.1 MiB`.

## Build and test results

Verified via `.\scripts\verify.ps1` (locked restore, Release `-warnaserror`, xUnit, locked `npm ci`, ESLint, strict `tsc --noEmit`, Vite production build, Vitest):

- **Backend build**: all 4 `.NET 10` projects (`Pulsar.Core`, `Pulsar.Server`, `Pulsar.Desktop`, `Pulsar.Tests`) built in Release with **0 warnings, 0 errors** and zero new NuGet packages.
- **xUnit**: **50 / 50 passed** (including new `TelemetryCalculationsTests` covering `GetSystemTimes` deltas/resets, RAM percentage validation, multi-GPU selection and zero-vs-unavailable mapping).
- **Frontend**: ESLint, strict TypeScript (`tsc --noEmit`), Vite production build and **15 / 15 Vitest tests** passed (including new `protocol.test.tsx` verifying V1 `MetricsData` mapping and all 6 Performance presets rendering real telemetry with unavailable CPU temperature).

## Commands to launch and view live telemetry

```powershell
# Full repository verification
.\scripts\verify.ps1

# Launch Pulsar Desktop (open the "Live Telemetry" tab to inspect live 1 Hz readings,
# switch between detected GPUs, and inspect the V1 SignalR MetricsUpdated envelope)
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
dotnet run --project backend/Pulsar.Desktop -c Release

# Capture a 5-second read-only live hardware telemetry & resource report
dotnet run --project backend/Pulsar.Desktop -c Release -- --telemetry-check 5 telemetry-report.txt
```

## Remaining limitations

- **CPU temperature as standard user**: Unavailable (`N/A`, `accessDenied`) on Intel 13th Gen / Windows 11 without a kernel MSR driver and Administrator privileges.
- **Media and audio spectrum**: Still driven by deterministic fixtures until Phase 5 (Windows GSMTC media integration) and Phase 6 (WASAPI loopback FFT).
- **Android handset display**: Real hardware telemetry flows over the authenticated SignalR hub, while native Android app rendering and physical-LAN handset verification remain scheduled for Phase 8.
