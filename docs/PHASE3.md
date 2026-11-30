# Phase 3 · Secure Connection Infrastructure

Phase 3 establishes the desktop-side production communication and security foundation between Pulsar Desktop and Pulsar Mobile. It runs an embedded ASP.NET Core and SignalR host inside the standard-user WPF application, enforces pinned TLS 1.2/1.3, implements single-use time-limited QR pairing with desktop confirmation, persists approved grants with per-user Windows DPAPI, issues short-lived opaque access tickets, applies sliding-window rate limiting and supports immediate live device revocation.

## Implemented functionality

- **Core wire contracts and deterministic provider (`Pulsar.Core`)**:
  - V1 JSON protocol types (`ProtocolModels.cs`, `ProtocolConstants.cs`) using camelCase and UTC RFC 3339 timestamps with millisecond precision.
  - Cryptographic and validation helpers (`CryptoHelpers.cs`): unpadded Base64Url encoding/decoding, SHA-256 digesting, fixed-time comparison, 8-hex (`XXXX-XXXX`) confirmation code formatting, UUID/secret/device-name validation, RFC 1918 private IPv4 checks and on-link IPv4 subnet prefix validation.
  - `IPulsarDataProvider`, `IDeviceGrantStore` and `IHostIdentityStore` interfaces (`Interfaces.cs`), plus `DeterministicFixtureProvider` for repeatable Phase 3 telemetry, media and 24-band spectrum streams without touching live Windows providers.
- **Embedded ASP.NET Core / SignalR host and security services (`Pulsar.Server`)**:
  - `PulsarServerHost`: embeddable Kestrel host bound strictly to an explicit private RFC 1918 IPv4 address (or loopback in automated tests) with TLS 1.2/1.3, 4 KiB maximum request body size, disabled `Server` header, `Cache-Control: no-store`, browser `Origin` header rejection, on-link IPv4 subnet validation and `application/problem+json` error payloads.
  - `TlsCertificateManager`: generates installation-specific self-signed RSA-2048 server leaf certificates with Server Authentication EKU (`1.3.6.1.5.5.7.3.1`), non-CA Basic Constraints and exact IP SAN; provides `ValidatePinnedCertificate` checking fixed-time SHA-256 pin, validity window, EKU, IP SAN and cryptographic self-signature without trusting certificates in OS stores.
  - `DeviceSecurityService`: manages 120-second single-use pairing invitations (storing only the invite SHA-256 digest in memory), atomic claim lock preventing concurrent enrollment and replay, 60-second pending claims with 8-hex confirmation codes, desktop approval/denial, persistent grant storage, 5-minute opaque bearer access tickets, live revocation and full host identity reset.
  - `PulsarRateLimiter`: sliding-window limits of 5 auth failures/min per source IP and 30/min globally (returning `429 rateLimited` with `Retry-After` while permitting normal `202` pending polling), plus 5 media commands/sec per device.
  - `DashboardHub`, `ConnectionRegistry`, `MediaCommandCoordinator` and `StreamBroadcaster`: WebSockets-only SignalR at `/hubs/v1/dashboard` requiring Bearer auth on all hub requests, synchronized connection registration and revocation, serialized `ControlMedia` with 2-minute `(deviceId, requestId)` idempotency and `conflict` detection, bounded latest-frame (`DropOldest`) spectrum fan-out and periodic idle ticket-expiry sweeping.
- **Windows storage, certificate lifecycle and WPF connection management (`Pulsar.Desktop`)**:
  - `DpapiDeviceGrantStore`: persists device grants atomically in `%LocalAppData%\Pulsar\grants.dpapi` encrypted via Windows `CryptProtectData` (current-user DPAPI) with per-user ACLs.
  - `FileHostIdentityStore`: atomically persists the installation `hostId` in `%LocalAppData%\Pulsar\host-id.json` with per-user ACLs.
  - `WindowsCertificateStore`: creates and loads non-exportable per-user RSA-2048 keys in the Windows CNG Software Key Storage Provider (`CngExportPolicies.None`) paired with local public `.cer` files in `%LocalAppData%\Pulsar\certs\`, supporting explicit certificate rotation without installing any system-wide trusted certificate.
  - `WindowsNetworkInterfaceService`: detects physical, active, RFC 1918 IPv4 interfaces and queries Windows Network List Manager (`INetworkListManager`) to distinguish `Private` from `Public`/`Domain` profiles; automatically suspends the listener if the bound interface loses eligibility.
  - `ConnectionWindow`: explicit **Start LAN Server** / **Stop Server** controls (LAN listener is off at startup), interface and port selector, **Start 120s Pairing Window** / **Cancel Pairing** / **Copy QR Payload**, pending-claim confirmation code with **Approve** / **Deny**, paired devices list with live **Revoke**, **Rotate Certificate & Reset Identity** and the preserved Phase 1 **Provider Diagnostics** tab (plus `--probe` CLI flag).

## Architecture decisions

- **No new NuGet or npm dependencies**: Windows DPAPI is invoked directly via `crypt32.dll` (`CryptProtectData` / `CryptUnprotectData`), Windows network profile inspection uses the built-in `INetworkListManager` COM interface, and TLS certificates use .NET 10 `System.Security.Cryptography.CngKey` and `CertificateRequest`.
- **Phase numbering reconciliation**: Updated `docs/ROADMAP.md` so the completed fixture UI milestones occupy Phases 2 / 2.1 / 2.2 and production milestones proceed sequentially from Phase 3 (Secure connection) through Phase 9 (Testing, optimization and release).
- **Strict desktop vs. Android boundary**: All Phase 3 transport verification uses real Kestrel HTTPS/WSS on loopback with .NET clients. Native Android OkHttp certificate pinning, Android Keystore storage and physical LAN checks remain deferred to Phase 8.

## Created and modified files

| Area | Files |
| --- | --- |
| `backend/Pulsar.Core/` | Created `ProtocolConstants.cs`, `ProtocolModels.cs`, `CryptoHelpers.cs`, `Interfaces.cs`, `DeterministicFixtureProvider.cs` |
| `backend/Pulsar.Server/` | Created `TlsCertificateManager.cs`, `PulsarRateLimiter.cs`, `ConnectionRegistry.cs`, `DeviceSecurityService.cs`, `MediaCommandCoordinator.cs`, `DashboardHub.cs`, `StreamBroadcaster.cs`, `PulsarServerHost.cs`; updated `ServerServices.cs` |
| `backend/Pulsar.Desktop/` | Created `PerUserStorage.cs`, `WindowsCertificateStore.cs`, `WindowsNetworkInterfaceService.cs`, `ConnectionWindow.cs`; updated `Program.cs` |
| `backend/Pulsar.Tests/` | Created `CryptoHelpersTests.cs`, `SecureConnectionTests.cs`; updated `Pulsar.Tests.csproj` and `packages.lock.json` |
| Documentation | Created `docs/PHASE3.md`; updated `AGENTS.md`, `README.md`, `docs/ARCHITECTURE.md`, `docs/API.md`, `docs/SECURITY.md`, `docs/ROADMAP.md`, `docs/TESTING.md` |

## Dependency changes

- **NuGet**: Zero new packages added. `backend/Pulsar.Tests/Pulsar.Tests.csproj` added a project reference to `Pulsar.Server` and updated `backend/Pulsar.Tests/packages.lock.json` accordingly.
- **npm**: Unchanged from Phase 2.2 (`frontend/` untouched).

## Build results

Verified on Windows 11 x64 with `.NET SDK 10.0.404`, `Node.js v22.13.0`, `npm 11.6.2` and `Git 2.53.0.windows.1`:

- `dotnet restore Pulsar.slnx --locked-mode`: succeeded.
- `dotnet build Pulsar.slnx -c Release --no-restore -warnaserror`: all 4 projects (`Pulsar.Core`, `Pulsar.Server`, `Pulsar.Desktop`, `Pulsar.Tests`) built with **0 errors, 0 warnings**.
- Frontend (`frontend/`): `npm ci`, ESLint, strict `tsc --noEmit` and Vite production build all passed.

## Automated test results

- **xUnit (`backend/Pulsar.Tests`)**: **46 / 46 passed** (6 existing Phase 1 tests + 24 initial Phase 3 tests + 16 network-profile and adapter-policy regression tests).
- **Vitest (`frontend/`)**: **13 / 13 passed** across 4 test files (all existing Phase 2.2 tests preserved).

## Bug fix · Windows network profile detection (`Unknown` on Private Wi-Fi)

- **Root cause**: `WindowsNetworkInterfaceService` declared the Windows Network List Manager COM interfaces (`INetworkListManager`, `INetworkConnection`, `INetwork`) with `ComInterfaceType.InterfaceIsIUnknown` instead of `ComInterfaceType.InterfaceIsDual`, and attempted to marshal `GetNetworkConnections()` directly as `System.Collections.IEnumerable` instead of `IEnumNetworkConnections`. Because those NLM interfaces inherit from `IDispatch`, the vtable slot offsets were shifted by four `IDispatch` slots; invoking `GetNetworkConnections()` threw a COM exception that was caught and returned an empty adapter-to-category map, causing every physical adapter to fail closed as `Unknown`.
- **Fix**:
  - Updated `INetworkListManager`, `IEnumNetworkConnections`, `INetworkConnection` and `INetwork` in `backend/Pulsar.Desktop/WindowsNetworkInterfaceService.cs` to `ComInterfaceType.InterfaceIsDual` and enumerated connections cleanly via `IEnumNetworkConnections.Next(...)`.
  - Extracted pure interface-eligibility and category-mapping rules into `backend/Pulsar.Core/LanInterfacePolicy.cs`, preserving fail-closed behavior (`Private` required; `Public`, `Domain` and `Unknown` remain ineligible) and expanding VPN/virtual exclusion to cover `radmin`, `vpn`, `hamachi` and `wintun` alongside existing virtual/tunnel filters.
  - Added read-only `--check-interfaces <output>` diagnostic CLI option in `backend/Pulsar.Desktop/Program.cs` and 16 regression tests in `backend/Pulsar.Tests/LanInterfacePolicyTests.cs`.
  - Hardened the oversized-body 413 test in `backend/Pulsar.Tests/SecureConnectionTests.cs` with `Connection: close` to eliminate an HTTP/1.1 keep-alive write-after-413 race.
- **Live verification on this Windows 11 workstation (standard user, no admin)**:
  - `Get-NetConnectionProfile` reported `Wi-Fi` (`InterfaceIndex: 14`, `NetworkCategory: Private`, `IPv4Connectivity: Internet`) and `Radmin VPN` (`InterfaceIndex: 9`, `NetworkCategory: Public`, `IPv4Connectivity: NoTraffic`).
  - `Pulsar.Desktop --check-interfaces` reported `Wi-Fi · 192.168.1.6/24 (Private) [Eligible]` and excluded `Radmin VPN`, `vEthernet (WSL)`, `VirtualBox Host-Only`, `Loopback` and `Teredo`.
  - Verified explicit LAN server startup and shutdown on `https://192.168.1.6:48721/` using the non-exportable per-user Windows CNG certificate: pinned HTTPS `GET /api/v1/snapshot` completed TLS validation and returned `401` (unauthenticated), and `StopAsync()` cleanly released the listener.

## Security verification results

All desktop-side automated security checks passed against a live loopback Kestrel host:

- Server startup and clean shutdown lifecycle verified.
- Valid certificate pin accepted on HTTPS and WSS; mismatched pin rejected on both before credentials are sent.
- Single-use 120s pairing invitations reject expired, invalid and replayed secrets (`401 invalidCredential`).
- 10 concurrent pairing claims against one valid invite allow at most 1 pending claim.
- Existing `deviceId` collision returns `409 deviceIdInUse` without overwriting the existing grant.
- Pending `202` session polling does not trigger auth failure rate limits; pending claims expire after 60s.
- Unauthenticated HTTP/WSS requests (`401`), browser `Origin` headers (`403`), non-empty `/api/v1/sessions` bodies (`400`) and >4 KiB payloads (`413 tooLarge`) are rejected with `application/problem+json` and `Cache-Control: no-store`.
- Auth failure rate limiting (5/min per source -> `429 rateLimited` + `Retry-After`) and per-device media command rate limiting (5/sec -> `rateLimited`) verified.
- `ControlMedia` enforces idempotent `(deviceId, requestId)` replay, returns `conflict` on argument mismatch, `invalidRequest` on invalid action and `sessionChanged` on stale epoch.
- Live device revocation aborts open SignalR streams in under 1 second, rejects existing tickets, blocks new sessions and persists across server restart.
- Idle connections are closed when their 5-minute access ticket expires; approved grants survive host restart and recover via a fresh `/api/v1/sessions` ticket and new host epoch.
- Two independent devices pair and stream concurrently; revoking one leaves the other live.
- Host identity reset clears grants, tickets and active connections.

## Commands to run and test

```powershell
# Full locked verification (backend + frontend)
.\scripts\verify.ps1

# Launch WPF Connection Manager (LAN listener starts stopped until explicitly started)
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
dotnet run --project backend/Pulsar.Desktop -c Release

# Run Phase 1 provider diagnostics probe
dotnet run --project backend/Pulsar.Desktop -c Release -- --probe provider-report.txt
```

## Remaining limitations and known issues

- **Deterministic providers only**: The Phase 3 server streams deterministic fixture telemetry, media and spectrum frames (`DeterministicFixtureProvider`). Live hardware telemetry, Windows media sessions and WASAPI FFT are scheduled for Phases 4–6.
- **QR display format in WPF**: The Phase 3 Connection Manager displays the versioned QR JSON payload (`{v:1,...}`) with a copy button; graphical QR image rendering and system tray persistence belong to Phase 7 (Windows desktop application finalization).
- **Preview process file lock on Windows**: If the loopback Vite preview (`http://127.0.0.1:4173/`) is running during `.\scripts\verify.ps1`, `npm ci` can fail with `EPERM` unlinking `rolldown-binding-win32-x64-msvc.node` until that preview process is stopped.

## Physical Android verification gates (deferred to Phase 8)

The following checks have **not** been physically verified because the Capacitor 8 Android project and handset toolchain upgrade are deferred until Phase 8:

- Native Android OkHttp certificate pinning and IP SAN validation rejecting mismatched certificates before sending credentials on a physical private LAN.
- Physical handset QR camera scan, confirmation code UX and Android Keystore AES-GCM credential persistence across app restarts.
- Live revocation latency, sleep/resume recovery and public-Wi-Fi/firewall diagnostics on a real Android phone over a physical private IPv4 LAN.

## Recommended next development milestone

**Phase 4 — Real hardware telemetry**: Replace fixture metrics in `Pulsar.Desktop` with real CPU, GPU, RAM and network providers (LibreHardwareMonitor, `GlobalMemoryStatusEx`, physical adapter byte-counter deltas) while remaining a standard user and preserving unavailable-sensor reporting.
