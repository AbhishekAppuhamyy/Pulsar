# Phase 4 · Real Hardware Telemetry

Phase 4 replaces fixture hardware metrics in Pulsar Desktop with real-time 1 Hz Windows hardware telemetry connected directly to the approved SignalR transport (`MetricsUpdated` / `Snapshot`), exposes a local WPF **Live Telemetry** tab, and provides an explicitly isolated, loopback-only, token-authenticated **Live Graphical Preview** so all six automotive Performance presets can be verified with real PC hardware telemetry before Phase 8 Android packaging.

## Implemented hardware providers & live graphical preview

- **Core models & deterministic calculations (`backend/Pulsar.Core/`)**:
  - `HardwareModels.cs`: `GpuAdapterInfo`, `NetworkAdapterInfo` and `HardwareTelemetrySample` (real `MetricsData`, `AvailableRamBytes`, `RamUsagePct` and dynamically detected GPU/network adapter lists).
  - `TelemetryCalculations.cs`: `CpuUsageFromSystemTimes`, `RamUsagePercent`, `SelectPreferredGpu` (prefers discrete GPU over integrated by default while honoring explicit selection), finite-value clamping and `BuildMetricsData` (distinguishes exact `0` from `null` and populates the V1 `unavailable` reason map).
- **Windows native & LibreHardwareMonitor providers (`backend/Pulsar.Desktop/`)**:
  - `WindowsMemoryProvider.cs`: atomic usable physical memory reads (`TotalBytes`, `AvailableBytes`, `UsedBytes`) via `GlobalMemoryStatusEx` (`kernel32.dll`).
  - `WindowsCpuTimesProvider.cs`: standard-user aggregate CPU utilization fallback via `GetSystemTimes` (`kernel32.dll`) with baseline reset support.
  - `NvmlGpuProvider.cs`: optional native P/Invoke fallback to `nvml.dll` (`nvmlInit_v2`, `nvmlDeviceGetCount_v2`, `nvmlDeviceGetHandleByIndex_v2`, `nvmlDeviceGetName`, `nvmlDeviceGetUtilizationRates`, `nvmlDeviceGetTemperature`, `nvmlShutdown`) for NVIDIA GPUs.
  - `WindowsNetworkThroughputProvider.cs`: physical adapter byte-counter delta calculation using `GetIPStatistics()` and monotonic `Stopwatch.GetTimestamp()` via `NetworkRate.BytesPerSecond`, excluding VPN, loopback and virtual adapters via `LanInterfacePolicy.IsExcludedAdapter`, and emitting `null` + `warmingUp` on first read, adapter switch, counter reset or resume.
  - `WindowsHardwareMonitor.cs` & `WindowsTelemetryProvider.cs`: opens `LibreHardwareMonitor.Hardware.Computer` with only `IsCpuEnabled = true` and `IsGpuEnabled = true`, combines LHM + NVML fallback + `WindowsCpuTimesProvider` + `WindowsMemoryProvider` + `WindowsNetworkThroughputProvider`, supports multi-GPU discovery/selection (always reading load and temperature from the same selected GPU), resets baselines on `SystemEvents.PowerModeChanged` (`Resume`), and runs a single 1 Hz `PeriodicTimer` background loop off the WPF UI dispatcher.
  - `LocalDiagnosticPreviewHost.cs`: strictly **loopback-only** (`127.0.0.1:48722`), opt-in diagnostic preview host completely separate from the Phase 3 production LAN TLS/SignalR server (`PulsarServerHost`). Serves the built `frontend/dist/` bundle on the same loopback origin (no wildcard CORS) and protects `/api/diagnostic/telemetry`, `/api/diagnostic/gpu` and `/api/diagnostic/network` with a per-session random 32-byte token (`X-Pulsar-Preview-Token`) compared in fixed time, `Cache-Control: no-store` and loopback remote-IP enforcement. Never exposes pairing secrets, device grants, certificates or media/terminal commands.
  - `ConnectionWindow.cs` & `Program.cs`: adds the **Live Telemetry** tab with an explicit **Open Live Graphical Preview (Loopback)** / **Stop Preview** control, runtime GPU and physical network adapter selectors, live V1 `MetricsUpdated` wire envelope viewer, plus `--live-preview` and read-only `--telemetry-check <seconds> <output>` CLI options.
- **Frontend live diagnostic & fixture separation (`frontend/src/`)**:
  - `transport/protocol.ts`: typed V1 `MetricsData` and `StreamEnvelope` definitions, `metricsDataToSample()` (never substitutes fixture values for unavailable sensors) and `readLivePreviewToken()` (active only on `127.0.0.1` when launched with `#live-preview=<token>`, immediately stripped from the URL bar into memory/sessionStorage).
  - `main.tsx` & `Performance.tsx`: default browser entry point (`http://127.0.0.1:4173/` or `http://127.0.0.1:5173/`) stays strictly **Fixture data** (`PULSAR-DEMO`). Live loopback diagnostic mode displays **Live PC telemetry**, the actual computer name (`LAPTOP-VK4BQD08`), actual selected GPU model name, live 1 Hz telemetry across all 6 Performance presets (Classic Pulsar, JDM Racing, Sport Chrono, M Digital, Formula Racing, Cyberpunk), and a live **Monitored GPU** / **Network adapter** selector in Settings.

## Actual hardware detection & reference comparison

Verified on this Windows 11 x64 workstation (`LAPTOP-VK4BQD08`) as a **standard user** (no administrator privileges, no kernel drivers installed, no Windows security changes):

| Metric | Reference tool | Pulsar Desktop | Notes |
| --- | --- | --- | --- |
| Computer name | `LAPTOP-VK4BQD08` | `LAPTOP-VK4BQD08` | Exact match |
| CPU utilization | Windows `\Processor(_Total)\% Processor Time`: `21.4%–23.8%` (`% Processor Utility`: `39.5%–42.0%`) | `21.1%–27.0%` (and `7.2%–10.4%` idle, `15.7%` under load burst) | Matches non-idle `% Processor Time`; Windows 11 Task Manager displays turbo-scaled `% Processor Utility` |
| CPU package temp | Armoury Crate (via `LOCAL SYSTEM` services) vs standard-user APIs | `null` (`unavailable["cpu.tempC"] = "accessDenied"`), UI displays `Unavailable` / `N/A` | See CPU temperature investigation below |
| Discrete GPU | `nvidia-smi`: `NVIDIA GeForce RTX 4060 Laptop GPU, 29%–31%, 46–47 °C` | `NVIDIA GeForce RTX 4060 Laptop GPU`, Load `24%–31%`, Temp `46.0 °C` (`NvmlAvailable: True`) | Exact match |
| Integrated GPU | Windows Task Manager / LHM | `Intel(R) UHD Graphics (Integrated)` dynamically detected alongside RTX 4060; selectable live | Load & temp always correspond to the same selected GPU |
| Physical RAM | Task Manager / `Win32_OperatingSystem`: `14.6 GB / 15.6 GB (94%)` | `14.55 GiB used / 1.08 GiB avail / 15.63 GiB usable total (93.1%)` | Uses actual usable physical memory from `GlobalMemoryStatusEx` |
| Physical Network | `Wi-Fi` (`192.168.1.6/24`) | `Wi-Fi` selected; real RX/TX throughput (`38 B/s` to `21.4 KB/s`); `Radmin VPN`, WSL, VirtualBox, Loopback and Teredo excluded | Verified |

## CPU temperature investigation (ASUS Armoury Crate comparison)

- **Why ASUS Armoury Crate can display CPU temperature**: Armoury Crate relies on privileged `LOCAL SYSTEM` Windows services (`ArmouryCrateService`, `ArmouryCrateControlInterface`, `ASUSSystemAnalysis`, `ROG Live Service`) paired with ASUS's signed OEM ACPI/EC kernel driver.
- **Standard-user sources tested on `LAPTOP-VK4BQD08`**:
  - **LibreHardwareMonitor**: detects `13th Gen Intel Core i7-13650HX` thermal sensors (`CPU Package`, `Core Average`, `Core Max`, P-Core #1–#6, E-Core #1–#8), but every sensor returns `null` without ring-0 MSR read privileges (Administrator + kernel driver such as PawnIO).
  - **WMI `root/wmi` `AsusAtkWmi_WMNB`**: returns **`Access denied`** as a standard user.
  - **WMI `root/wmi` `MSAcpi_ThermalZoneTemperature`**: returns **`Access denied`** as a standard user.
  - **WMI `Win32_PerfFormattedData_Counters_ThermalZoneInformation`**: exposes only `\_TZ.TZ00` at a static `301 K` (`27.85 °C`), a motherboard/ambient ACPI stub that is not CPU package temperature.
- **Decision**: Pulsar remains a standard-user process without installing kernel drivers, elevating privileges or weakening Windows security. When CPU temperature sensors cannot be read, Pulsar emits `cpu.tempC: null` with `unavailable["cpu.tempC"] = "accessDenied"` and displays `Unavailable` / `N/A`.

## Resource consumption measurements

Measured during live 1 Hz `WindowsTelemetryProvider` runs on `LAPTOP-VK4BQD08` (Intel Core i7-13650HX, 20 logical processors, Release build):

- **Mean host CPU**: `0.48%–0.78%` (within the `≤ 1%` budget in `docs/TESTING.md`).
- **Private memory**: `99.0–99.2 MiB` (within the `≤ 150 MiB` budget in `docs/TESTING.md`).
- **Working set**: `130.7–131.1 MiB`.

## Build and test results

Verified via `.\scripts\verify.ps1`:

- **Backend build**: locked NuGet restore + all 4 `.NET 10` projects (`Pulsar.Core`, `Pulsar.Server`, `Pulsar.Desktop`, `Pulsar.Tests`) built in Release (`-warnaserror`) with **0 warnings, 0 errors** and zero new NuGet packages.
- **xUnit**: **50 / 50 passed**.
- **Frontend**: `npm ci`, ESLint, strict `tsc --noEmit`, Vite production build and **15 / 15 Vitest tests** passed (5 test files, verifying V1 `MetricsData` mapping and all 6 Performance presets).

## Commands and URLs to view live graphical telemetry vs. fixture preview

### 1. Live Graphical Dashboard (Real PC Telemetry · Loopback-only, Token-protected)

**Option A — One command (prints the exact tokenized URL and opens your browser):**
```powershell
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
dotnet run --project backend/Pulsar.Desktop -c Release -- --live-preview
```
This starts the isolated loopback diagnostic server on **`http://127.0.0.1:48722/`** with a per-session random `#live-preview=<token>` fragment. Open **Settings** (gear icon) in the dashboard to switch between all 6 Performance styles and switch the **Monitored GPU** between `NVIDIA GeForce RTX 4060 Laptop GPU` and `Intel(R) UHD Graphics`.

**Option B — From the Pulsar Desktop WPF app:**
```powershell
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
dotnet run --project backend/Pulsar.Desktop -c Release
```
Open the **Live Telemetry** tab and click **Open Live Graphical Preview (Loopback)**.

### 2. Separate Fixture Preview (Simulated Data Only)
```powershell
npm.cmd --prefix frontend run preview -- --host 127.0.0.1 --port 4173 --strictPort
```
Open `http://127.0.0.1:4173/` (always displays **Fixture data** and `PULSAR-DEMO`).

### 3. Full Verification & Read-only Telemetry Check
```powershell
.\scripts\verify.ps1
dotnet run --project backend/Pulsar.Desktop -c Release -- --telemetry-check 5 telemetry-report.txt
```

## Remaining limitations

- **CPU temperature as standard user**: Unavailable (`Unavailable` / `N/A`, `accessDenied`) on Intel 13th Gen / Windows 11 without Administrator privileges or a kernel MSR driver.
- **Now Playing media and audio spectrum**: Still simulated until Phase 5 (Windows GSMTC media integration) and Phase 6 (WASAPI loopback FFT); labeled `SIMULATED AUDIO (PHASE 5 PENDING)` in live preview mode.
- **Android handset display**: Native Android app packaging and physical-LAN handset verification remain scheduled for Phase 8.
