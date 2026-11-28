# Phase 1 review

The browser preview renders deterministic fixtures on Performance and Now Playing, with touch navigation and simulated playback controls. The Windows executable has a separate read-only provider probe. Run both using the [README commands](../README.md).

## Verification on the reference workstation

| Check | Result |
| --- | --- |
| Node 22.13.0 and npm 11.6.2 | Clean install from package-lock, ESLint, strict TypeScript and Vite production build passed. Vitest passed 2 fixture tests. Headless Edge rendered the fixture badge and physical memory panel through the local development URL. npm audit reported zero advisories for the final lockfile. |
| .NET SDK 10.0.404 | Four projects built in Release. The verification script treats build warnings as errors. xUnit passed 5 rate-calculation cases and one real Kestrel HTTPS/WSS integration test. |
| Transport experiment | A loopback-only fixture host uses a per-run self-signed IP-SAN leaf and random bearer. HTTPS denied a request without a ticket. An authenticated client obtained the fixture, upgraded to WSS and completed the SignalR JSON handshake. Both transports rejected the wrong pin. The test uses .NET clients on Windows. |
| Production boundary | WPF registers SignalR services without mapping or opening any endpoints. Vite binds to loopback. Browser data, playback controls and fonts are local. Production pairing and native Android trust remain specified in SECURITY.md. |

## Provider evidence

| Provider | Observed on Windows 11 x64 |
| --- | --- |
| Core i7-13650HX | CPU load returned values. Package and core temperature readings were unavailable. |
| RTX 4060 Laptop | Core load returned a valid zero while idle. Core temperature returned 44 °C in the first run. |
| Intel UHD | D3D engine loads were exposed. GPU temperature was absent. |
| GSMTC | The unpackaged executable accessed the manager and enumerated paused Edge and Chrome sessions. Source IDs alone cannot identify a YouTube Music tab. Spotify exposure, named-provider metadata and playback commands remain unverified. |
| WASAPI | Opened shared render loopback on Realtek speakers, stereo 48 kHz float32. Zero data callbacks arrived during the one-second observation. Active audio and endpoint switching need a controlled playback run. The probe counts callbacks and discards sample data. |

Use the desktop button to repeat the probe during real playback. For a text report, run `dotnet run --project backend/Pulsar.Desktop -c Release -- --probe provider-report.txt` with a fresh output filename.

## Files and dependencies

| Area | Files created for Phase 1 |
| --- | --- |
| Root | `.gitignore`, `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `Pulsar.slnx` |
| Frontend | `frontend/package.json`, `package-lock.json`, `vite.config.ts`, `tsconfig.json`, `eslint.config.js`, `index.html`, `src/main.tsx`, `src/style.css`, `src/transport/fixtures.ts` and `fixtures.test.ts` |
| Backend | Four matching project files and four NuGet lockfiles. Core contains `NetworkRate.cs`, Server contains `ServerServices.cs`, Desktop contains `Program.cs` and `ProviderProbe.cs`, Tests contains `NetworkRateTests.cs` and `PinnedTransportTests.cs`. |
| Verification and docs | `scripts/verify.ps1` and this report. Updated README.md, AGENTS.md and docs/ROADMAP.md to reflect approval and current gates. |

Exact npm dependencies are recorded in [package.json](../frontend/package.json). The runtime uses React/DOM 19.3.1, Lucide React 0.552.0 and local Fontsource packages. Development uses TypeScript 5.9.3, Vite 8.4.0, React plugin 6.3.0, Vitest 4.1.12, ESLint 10.16.0, typescript-eslint 8.74.0 and React typings. Additional dashboard and Android packages belong to the features that use them.

[Central NuGet versions](../Directory.Packages.props) pin LibreHardwareMonitorLib 0.9.6, NAudio.Wasapi 3.3.0, xUnit v3 3.2.2, its Visual Studio runner 3.1.5 and Microsoft.NET.Test.Sdk 18.0.1. ASP.NET Core and WPF come from the installed .NET shared frameworks.

## Open gates

The owner deferred Android Studio and SDK upgrades. The Capacitor 8 APK, native Java transport probe and physical handset pin checks remain outstanding. Host-side TLS evidence covers the Windows transport only. Repeat the Windows probe with Spotify and YouTube Music playing, and verify callbacks across an output-device change. Phase 2 requires owner approval.

On the first NuGet restore the .NET SDK reported automatic creation of a user development certificate. No trust command was run. Subsequent verification disables SDK development certificate generation. Pulsar does not use that certificate.
