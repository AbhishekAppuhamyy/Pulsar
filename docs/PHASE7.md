# Phase 7 — Windows Desktop Application

## 1. Implementation Summary

Phase 7 replaces the basic Phase 3–6 WPF diagnostic window (`ConnectionWindow`) with a polished, lightweight, installable **Pulsar Windows Control Center** (`Pulsar.Desktop.exe`) and a reproducible self-contained Windows x64 installer (`artifacts/installer/Pulsar-Setup.exe`), while preserving the entire approved Codex Canvas frontend (`7539bb7`), hardware/media/audio providers, and Phase 3 security architecture unchanged.

### Key Deliverables
- **Branded Dark Control Center**: Deep charcoal WPF shell (`#0B1017` / `#0E141D` / `#131D28` / `#38BDF8`) with compact left sidebar and 6 dedicated sections: **Overview**, **Pair Device**, **Connected Devices**, **Diagnostics**, **Settings**, and **About**.
- **Original Application Icon**: Multi-resolution `backend/Pulsar.Desktop/Assets/Pulsar.ico` (`16×16`..`256×256`) and `pulsar-icon-256.png` used consistently across the executable, window, system tray, Start Menu, Desktop shortcut, installer, uninstaller, and About screen.
- **Native Windows System Tray**: `TrayIconService` (`System.Windows.Forms.NotifyIcon`) with live server status tooltip, double-click restore, full context menu (`Open Pulsar`, `Start Server`, `Stop Server`, `Pair New Device`, `Open Live Dashboard`, `Exit Pulsar`), minimize-to-tray, optional close-to-tray, and clean icon disposal on exit.
- **Single-Instance Coordination**: Standard-user per-session `SingleInstanceCoordinator` (`Local\Pulsar.Desktop.SingleInstance.V1` mutex + `Local\Pulsar.Desktop.ActivateWindow.V1` event) that restores the existing window instead of spawning duplicate providers or servers, while keeping CLI diagnostic modes (`--probe`, `--live-preview`, `--audio-check`, etc.) independently runnable.
- **Optional Start with Windows**: Disabled by default, standard-user `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`Pulsar`), supporting `--minimized` independently of opt-in LAN server startup.
- **Device Management**: Dedicated Connected Devices screen with `Rename`, `Disconnect`, and confirmation-gated `Revoke Access` backed by `DeviceSecurityService` (`RenameDevice`, `DisconnectDevice`, `RevokeDevice`).
- **Scannable QR Pairing**: Zero-dependency ISO/IEC 18004 `QrCodeEncoder` in `Pulsar.Core` rendering live 120-second single-use pairing QR codes directly in WPF, with countdown, regenerate/cancel controls, and inline Pending Approval confirmation.
- **Sanitized Diagnostics & Export**: 5 structured sections (`Hardware`, `Media`, `Audio`, `Transport`, `Application`) + JSON export filtered through `DiagnosticSanitizer` (redacting bearer tokens, `inviteSecret`, `deviceSecret`, `#live-preview=` fragments, `X-Pulsar-Preview-Token`, and PEM private keys).
- **Self-Contained Release Packaging & Installer**: `scripts/package-windows.ps1` + `packaging/Pulsar.iss` (Inno Setup 6, per-user `PrivilegesRequired=lowest`) producing `artifacts/installer/Pulsar-Setup.exe`.

---

## 2. Desktop Architecture & File Layout

- **`Pulsar.Core`** (pure, unit-tested contracts & logic):
  - `DesktopSettings.cs` — `DesktopSettings`, `DesktopSettingsValidator`, `DesktopSettingsStore` (atomic `%LocalAppData%\Pulsar\settings.json`).
  - `DesktopDiagnosticsAndAssets.cs` — `DiagnosticSanitizer`, `DiagnosticReportSerializer`, `FrontendAssetLocator`, `TrayLifecyclePolicy`.
  - `QrCodeEncoder.cs` — Deterministic zero-dependency QR encoder (Byte mode, ECC Level L, versions 1–15).
- **`Pulsar.Server`**:
  - `DeviceSecurityService.cs` — Added `RenameDevice` and `DisconnectDevice`.
  - `ConnectionRegistry.cs` — Added `TotalActiveConnections`.
- **`Pulsar.Desktop`**:
  - `Services/DesktopController.cs` — Central coordinator for server lifecycle, loopback live dashboard host, settings, startup registry sync, network profile enforcement, process metrics, and sanitized error ring buffer.
  - `Services/SingleInstanceCoordinator.cs` — Named mutex + activation event listener.
  - `Services/WindowsStartupManager.cs` — Standard-user `HKCU\...\Run` integration.
  - `Services/TrayIconService.cs` — Native Windows tray icon & context menu.
  - `UI/ThemePalette.cs` — Dark desktop tokens, custom dark button template (readable disabled states), QR bitmap renderer, icon loaders.
  - `UI/MainShellWindow.cs` — Sidebar shell with active-view-only 1 Hz refresh (paused when minimized/hidden).
  - `UI/Views/{OverviewView,PairDeviceView,ConnectedDevicesView,DiagnosticsView,SettingsView,AboutView}.cs`.

---

## 3. Frontend Asset Integration

`FrontendAssetLocator.Resolve(AppContext.BaseDirectory, devDistOverride)` resolves frontend assets in strict production-first order:
1. **Installed/Published**: `<AppDir>\frontend\dist\` (validated for `index.html` and `assets/*.js`, reading non-sensitive `build-info.json`).
2. **Development fallback**: `DiagnosticFrontendDist` assembly metadata path (`frontend/dist`).

`scripts/package-windows.ps1` builds the latest approved frontend bundle, writes `build-info.json`, publishes `Pulsar.Desktop` as self-contained `win-x64` (`PublishSingleFile=false` for native hardware/audio/asset reliability), clears any stale `frontend/dist` folder in the publish directory, copies the fresh bundle, and compiles `artifacts/installer/Pulsar-Setup.exe`.

---

## 4. Actual Screenshots (Standalone Published Build)

Captured from an isolated standalone copy of `artifacts/publish/win-x64` running outside the development repository:
- Overview: [desktop-overview.png](phase7/desktop-overview.png)
- Pair Device: [desktop-pairdevice.png](phase7/desktop-pairdevice.png)
- Connected Devices: [desktop-connecteddevices.png](phase7/desktop-connecteddevices.png)
- Diagnostics: [desktop-diagnostics.png](phase7/desktop-diagnostics.png)
- Settings: [desktop-settings.png](phase7/desktop-settings.png)
- About: [desktop-about.png](phase7/desktop-about.png)

---

## 5. Measured Resource Consumption & Out-of-Repo Verification

Measured on the reference PC (`LAPTOP-VK4BQD08`, Intel Core i7-13650HX, NVIDIA RTX 4060 Laptop GPU, Windows 11 x64) running the standalone published binary from `%TEMP%`:

| Scenario | Mean Host CPU | Private Memory | Working Set | Notes |
| --- | --- | --- | --- | --- |
| **Standalone Active WASAPI Audio + Hardware Telemetry (5 s)** | **0.37%** | **99.0 MiB** | **130.3 MiB** | 48 kHz 2 ch WASAPI loopback, 24-band FFT + stereo dBFS |
| **Standalone `--live-preview` Asset Serving (outside repo)** | — | — | — | Verified `index.html` + `assets/index-*.js` + `build-info.json` (`Installed`) |

Both CPU (`0.37%` vs ~1% target) and Private Memory (`99.0 MiB` vs ~150 MiB target) remain well within the Phase 7 resource budget.

---

## 6. Automated Verification Results

- `.\scripts\verify.ps1`:
  - `npm --prefix frontend ci`, `eslint src`, `tsc --noEmit`, `vite build`, `vitest run`: **27 / 27 passed** across 7 test suites.
  - `dotnet restore Pulsar.slnx --locked-mode` & `dotnet build Pulsar.slnx -c Release --no-restore -warnaserror`: **0 warnings, 0 errors**.
  - `dotnet test backend/Pulsar.Tests -c Release --no-build`: **89 / 89 passed** (including 8 new `DesktopPhase7Tests` covering settings validation/persistence, tray/startup policy, diagnostic sanitization, production-first frontend asset resolution, QR code encoding, and device rename/disconnect).
- `.\scripts\package-windows.ps1`:
  - Self-contained `win-x64` publish: `artifacts/publish/win-x64/`
  - Windows x64 installer: **`artifacts/installer/Pulsar-Setup.exe`** (`~66 MiB`, Inno Setup 6.7.3)

---

## 7. Installation, Uninstallation & Startup Instructions

### End-User Installation (No Dev Tools Required)
1. Run `artifacts\installer\Pulsar-Setup.exe`.
2. Installs per-user into `%LocalAppData%\Programs\Pulsar` (no administrator elevation required) with a Start Menu shortcut and optional Desktop shortcut.
3. Launch **Pulsar** from the Start Menu. Click **Open Live Dashboard** for local loopback telemetry, or **Start Server** on a Private LAN to pair an Android device.
4. **Upgrades & Uninstallation**: Upgrades automatically close a running `Pulsar.Desktop.exe` and preserve `%LocalAppData%\Pulsar\settings.json`, `host-id.json`, and DPAPI-encrypted `grants.dpapi`. Uninstalling via Windows Settings → Installed Apps prompts explicitly before removing personal data.

### Development Startup
```powershell
dotnet run --project backend\Pulsar.Desktop\Pulsar.Desktop.csproj -c Release
```
To rebuild the release package and installer:
```powershell
.\scripts\package-windows.ps1
```

---

## 8. Known Limitations & Remaining Phase 8 Scope

- **Unsigned Executables**: `Pulsar.Desktop.exe` and `Pulsar-Setup.exe` are currently unsigned local builds; Windows SmartScreen may display an unrecognized-publisher prompt until code signing is configured.
- **Windows Firewall**: No silent firewall rules are added during installation; if Windows Defender Firewall prompts on first LAN server start, allow Private networks explicitly.
- **Physical Android Pairing (Phase 8)**: End-to-end Android QR scanning, Capacitor APK packaging, and handset testing remain part of Phase 8.
