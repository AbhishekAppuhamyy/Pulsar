# Phase 4.1 · Hardware Accuracy and Sensor Compatibility

Phase 4.1 resolves standard-user CPU package temperature availability on the ASUS ROG Strix (`Intel Core i7-13650HX`, Windows 11 x64) without requiring Administrator privileges, installing kernel drivers, modifying ASUS performance/fan modes, or relaxing Windows security, and fixes the live browser document title.

## CPU temperature investigation

### 1. Root cause in LibreHardwareMonitor
- LibreHardwareMonitor enumerates `13th Gen Intel Core i7-13650HX` thermal sensors (`CPU Package`, `Core Average`, `Core Max`, P-Core #1–#6, E-Core #1–#8), but every sensor returns `null` under a standard Windows user account because reading Intel thermal MSRs (`IA32_PACKAGE_THERM_STATUS` / `IA32_THERM_STATUS`) requires ring-0 kernel access (e.g., PawnIO + Administrator privileges).
- WMI `root/wmi` queries (`MSAcpi_ThermalZoneTemperature` and `AsusAtkWmi_WMNB`) return `Access denied` under a standard user account.
- WMI `Win32_PerfFormattedData_Counters_ThermalZoneInformation` exposes only `\_TZ.TZ00` at a static `301 K` (`27.85 °C`), which is an unrelated ACPI stub and is explicitly rejected.

### 2. ASUS System Control Interface & G-Helper review
- On this ASUS ROG Strix laptop, **ASUS System Control Interface v3** (`ACPI\ASUS2018\2&DABA3FF&0`, kernel driver `ATKWMIACPIIO`, State: `Running`) is pre-installed by the OEM and exposes the Win32 device `\\.\ATKACPI`.
- Reviewing the open-source [G-Helper](https://github.com/seerge/g-helper) project confirmed that ASUS laptops expose CPU thermal status through the public ATKACPI `DSTS` (read-only Data Status) query for device ID `0x00120094`.
- **Licensing compliance**: G-Helper is licensed under **GNU GPLv3**. No G-Helper source code was copied into Pulsar. Instead, Pulsar implements a minimal, clean-room, strictly **read-only** Win32 P/Invoke client ([AsusAcpiCpuTemperatureProvider.cs](../backend/Pulsar.Desktop/AsusAcpiCpuTemperatureProvider.cs)) using `CreateFile(@"\\.\ATKACPI", GENERIC_READ, ...)` and `DeviceIoControl(IOCTL 0x0022240C)` with `"DSTS"` (`0x53545344`) only. It never requests write access (`GENERIC_WRITE`), never calls `"DEVS"`, and never modifies ASUS fan curves, power profiles, or Armoury Crate settings.

## Modular CPU temperature provider architecture

- **`Pulsar.Core/CpuTemperatureModels.cs`**:
  - `ICpuTemperatureProvider` and `CpuTemperatureReading(TemperatureC, SourceName, UnavailableReasonCode)`.
  - `CpuTemperatureValidator`: validates finite plausible CPU temperatures (`5.0 °C` to `125.0 °C`) and verifies the ATKACPI `0x00010000` presence flag in `TryDecodeAsusDstsTemperature` (rejecting uninitialized `0x00010000` / `0 °C`, missing flags, and out-of-range values).
  - `CompositeCpuTemperatureProvider`: evaluates providers in priority order:
    1. `LibreHardwareMonitor` (`CPU Package` → `Core Average` → `Core Max`)
    2. `ASUS System Control Interface (ATKACPI Read-Only)` (`\\.\ATKACPI` `DSTS 0x00120094`)
  - Reports the active `CpuTemperatureSource` in `HardwareTelemetrySample`, WPF **Live Telemetry**, `--telemetry-check`, and `LocalDiagnosticPreviewHost`. When no provider returns a valid reading, returns `null` (`Unavailable` / `N/A`) without estimating from CPU load or substituting fixture values.

## Live hardware accuracy verification (`LAPTOP-VK4BQD08`, Standard User)

Verified across 6 consecutive 1-second samples covering load burst → cooldown → idle:

| Sample | CPU Usage | CPU Temp (`ATKACPI Read-Only`) | GPU (`RTX 4060`) | RAM (`GlobalMemoryStatusEx`) | Network (`Wi-Fi`) |
| --- | --- | --- | --- | --- | --- |
| 1 (load) | `32.2%` | `88.0 °C` | `29.0%` · `44.0 °C` | `14.58 / 15.63 GiB (93.3%)` | `RX 9.0 KB/s · TX 7.3 KB/s` |
| 2 (peak load) | `28.9%` | `95.0 °C` | `24.0%` · `44.0 °C` | `14.43 / 15.63 GiB (92.3%)` | `RX 584 B/s · TX 9.0 KB/s` |
| 3 (cooling) | `7.7%` | `83.0 °C` | `26.0%` · `44.0 °C` | `14.43 / 15.63 GiB (92.3%)` | `RX 2.5 KB/s · TX 9.3 KB/s` |
| 4 (idle) | `8.8%` | `64.0 °C` | `32.0%` · `44.0 °C` | `14.41 / 15.63 GiB (92.2%)` | `RX 0 B/s · TX 0 B/s` |
| 5 (idle + TX) | `11.0%` | `68.0 °C` | `26.0%` · `44.0 °C` | `14.42 / 15.63 GiB (92.2%)` | `RX 11.8 KB/s · TX 1.07 MB/s` |
| 6 (idle) | `11.8%` | `69.0 °C` | `29.0%` · `44.0 °C` | `14.39 / 15.63 GiB (92.1%)` | `RX 500 B/s · TX 240 B/s` |

- **Reference comparison**: `nvidia-smi` reported `NVIDIA GeForce RTX 4060 Laptop GPU, 21%, 45 °C`; `Win32_OperatingSystem` reported `14.19 / 15.63 GiB`; `Intel(R) UHD Graphics` was dynamically detected alongside RTX 4060; `Unavailable` map was `{}` (all sensors live).
- **Resource footprint**: `MeanHostCpu = 0.39%` (`≤ 1%` budget), `PrivateMem = 99.1 MiB` (`≤ 150 MiB` budget), `WorkingSet = 131.2 MiB`.

## Additional fixes

- **Live browser title**: Updated [main.tsx](../frontend/src/main.tsx) to set `document.title = 'Pulsar · Live telemetry'` in live loopback preview mode and `'Pulsar · Fixture preview'` in fixture mode.
- **Separate fixture preview**: `http://127.0.0.1:4173/` and `http://127.0.0.1:5173/` remain strictly fixture-only (`Fixture data` / `PULSAR-DEMO`).
- **All 11 presets and Phase 3 security**: Preserved unchanged; zero new NuGet or npm packages added.

## Verification results (`.\scripts\verify.ps1`)

- Locked NuGet restore & all 4 `.NET 10` Release builds (`-warnaserror`): **0 warnings, 0 errors**.
- **xUnit**: **59 / 59 passed** (including 9 new cases in [CpuTemperatureProviderTests.cs](../backend/Pulsar.Tests/CpuTemperatureProviderTests.cs)).
- **Frontend**: `npm ci`, ESLint, strict `tsc --noEmit`, Vite production build, and **15 / 15 Vitest tests** passed.

## Exact commands to launch the live graphical dashboard

```powershell
# Launch live graphical dashboard (loopback-only, token-protected on http://127.0.0.1:48722/)
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
dotnet run --project backend/Pulsar.Desktop -c Release -- --live-preview

# Or launch the WPF Desktop app and click "Open Live Graphical Preview (Loopback)" in the Live Telemetry tab
dotnet run --project backend/Pulsar.Desktop -c Release
```

## Remaining limitations

- **Non-ASUS systems without elevated MSR access**: On non-ASUS Windows PCs where LibreHardwareMonitor cannot read CPU MSRs as a standard user and `\\.\ATKACPI` is absent, CPU temperature gracefully reports `null` (`accessDenied` / `Unavailable`) without fabricating readings.
- **Media and audio**: Remain fixture-backed until Phase 5 (Windows GSMTC) and Phase 6 (WASAPI loopback FFT).
