# Verification plan

Phase 0 establishes the plan from local inspection and upstream documentation. Application test results begin after implementation approval. Automate deterministic behavior and reserve physical-device runs for Windows providers, Android trust, audio routing and UI rendering.

## Automated coverage

| Layer and runner | Cases | Pass condition |
| --- | --- | --- |
| Core · xUnit | Clock-controlled byte deltas, adapter reset, physical memory percentage, null vs zero, sensor selection and sample timestamps | No negative rates or invalid floats. A baseline reset emits one unknown interval. GPU load and temperature share an adapter. |
| DSP · xUnit | Synthetic PCM at 44.1/48 kHz, mono/stereo, silence, tones at band centers, multiple tones, clipping, partial windows and endpoint changes | Always 24 integers in 0–255. A mid-band tone peaks in the expected band within one neighbor. Higher amplitude increases energy until clipping. Silence reaches zero after the buffered tail. |
| Server · xUnit | Fake clock, mock providers and test host for pairing limits, concurrent claims, approval, expiry, ID collisions, credentials, subscriptions, epoch changes and revocation races | At most one claim succeeds per invite. No telemetry or command succeeds before approval. Revocation disables tickets, closes all live streams for that device and survives restart. |
| Protocol · xUnit and Vitest | Shared JSON fixtures for full, partial and empty snapshots, unknown optional fields, stale events, bad band arrays, null media timeline and reconnect during subscribe | Both sides agree on units, enums and array length. Out-of-order messages never overwrite newer state. A different epoch clears old samples. A duplicate skip ID cannot execute twice. |
| Phone UI · Vitest | Fixture transport, fake time, gauge targets, stale-state age, RAM segments, progress interpolation, command enablement, spectrum peak hold and reduced motion | Exact zero remains distinguishable from missing data. Controls follow capabilities. Progress stops when paused. Hidden pages stop drawing and changing screen updates its subscription. |
| Android · instrumented | Scan a test QR, persist a grant, exercise pinned HTTPS and WSS over a physical LAN, interrupt the app during enrollment, expire a ticket and resume | Untrusted/mismatched cert, wrong IP SAN, stale QR and revoked grant fail. No credentials reach JavaScript or URLs. Retry recovers safely after a lost response. |

Use fixed synthetic audio for FFT tests in process. Store only example metadata and processed band fixtures for transport tests. Drive the real Kestrel endpoint during TLS and WebSocket integration tests. An in-memory test server cannot establish Android certificate or network behavior.

## Physical test matrix

| Scenario | Evidence to capture |
| --- | --- |
| Hardware and network | On the reference Intel/NVIDIA laptop compare CPU, RAM, GPU and adapter trends with Windows tools over idle/load transitions. Record source, adapter, units and available sensors. Exercise a sleeping GPU and unavailable temperature under the normal user account. Switch interface, disconnect, sleep and resume. |
| Media | Exercise Spotify desktop, YouTube Music in a browser or installed PWA and another SMTC-capable player. Record source label and capabilities. Test no session, multiple sessions, track changes, unknown duration, paused, disabled previous/next and an app closing mid-command. Distinguish provider limitations from application failures. |
| Audio | Play a known 1 kHz tone on the monitored endpoint, then silence it. Mix a second source, switch speakers/headphones (include Bluetooth when available), remove the device and resume. Protected or exclusive playback may produce silence or unavailable input. Verify peak hold and recovery on real output. |
| Android UX | On a phone at the supported API/WebView floor and on a current handset or emulator, test 360 dp width, large text, portrait, landscape, cutouts, fullscreen, TalkBack, reduced motion, camera denial and switching apps. Verify no clipped controls or gesture-only action. |
| Local security | Pair on a private LAN with WAN disconnected. Test an unpaired phone, invalid/expired credentials, QR reuse, denial, simultaneous claims, pin change, incorrect SAN, two approved phones, live revocation and restart. Simulate public profile and unreachable subnet in a controlled test setup. Verify fail-closed behavior. |
| Desktop lifecycle | Hide and restore the window. Quit while streaming, check port release and restart. Enable/disable startup on a test user and verify each next sign-in. Device names and permissions survive a normal restart. |
| Privacy | Inspect serialized frames at the authenticated test client before display. Allow-list protocol fields and confirm 24 integer bands. Inspect logs, app storage, backup rules and QR dismissal. Verify capture stays on the render endpoint and no PCM or track history is persisted. |

## Proposed release budgets

Use Release builds, the standard-user reference PC, a named physical handset on the same Wi-Fi LAN, and a second client for fan-out. Record Windows build, driver versions, audio format, phone OS/WebView, connection type and power mode. Run five minutes idle for a baseline and at least 30 minutes streaming. Measure per-process CPU as a percentage of total host capacity and Windows private working set.

| Measure | Target and measurement |
| --- | --- |
| Metric rate | Each complete steady-state minute contains 55–65 metrics frames at the handset. Mark the UI stale within 3 s of missing telemetry. |
| Spectrum rate and delay | Each steady-state 10 s interval averages 20–30 received frames/s while the analyzer is visible and input is active. Measure tone onset to visible LED response with synchronized observation or a camera recording both reference signal and screen. Aim for p95 ≤250 ms over 30 onsets. |
| Control latency | Measure phone tap to hub completion using one phone's monotonic clock. Aim for p95 ≤500 ms over 30 accepted commands on the reference LAN. Record media-provider update delay separately. |
| Isolation and recovery | Slow one consumer. The other stays inside both rate budgets. Skipped spectrum sequence numbers are allowed. Confirm buffered frame counts stay bounded. With valid credentials, regain a fresh snapshot within 10 s of a stable LAN becoming reachable again. |
| Host footprint | Initial budgets are ≤1% mean host CPU with no phone viewing spectrum, ≤3% with two spectrum clients, and ≤150 MiB private working set after warm-up. Compare the beginning and end of the run for sustained growth. Record measured values and explain any budget revision. |

Include the commit, exact package/tool versions, pass/fail, measured values, reproduction conditions and outstanding limitations with each release run. A missing test device or inaccessible provider is recorded as an unverified case until the applicable gate has evidence.

## Phase 3 automated coverage status

- **Core & Crypto · xUnit (`NetworkRateTests`, `CryptoHelpersTests`)**: Byte-rate edge cases, Base64Url round-trips, 8-hex confirmation code formatting, RFC 1918 private IPv4 detection, on-link subnet prefix enforcement and device-name validation.
- **Server & Transport · xUnit (`PinnedTransportTests`, `SecureConnectionTests`)**: Real Kestrel loopback TLS 1.2/1.3 startup/shutdown, valid vs invalid certificate pin acceptance/rejection on HTTPS and WSS, single-use/expired/reused/concurrent pairing invitations, `deviceIdInUse` 409 collision handling, 60s pending claim expiry and penalty-free 202 polling, authenticated SignalR `Subscribe` and `ControlMedia` (with idempotent deduplication, `conflict`, `invalidRequest` and `sessionChanged`), unauthenticated/browser-origin/oversized-body rejection, auth and command rate limiting (429 with `Retry-After` and `rateLimited`), live revocation closing open streams in under 1 s and surviving restart, idle session expiry sweep, two independent phones pairing, host identity reset and restart grant recovery.
- **Deferred physical-device gates**: Native Android certificate pinning, IP SAN validation on handset, Android Keystore persistence, camera QR scan and physical private-LAN latency/revocation tests remain unverified until Phase 8.

## Phase 8 automated coverage status

- **Android JVM · Gradle (`PulsarSecurityAndPairingTest`)**: 7/7 tests passing (8/8 total Android JVM unit tests) covering V1 compact and C# QR payloads, expired invitation rejection, non-RFC1918 IP rejection, unsupported version and malformed JSON rejection, RFC 1918 subnet boundary checks, and SHA-256 `XXXX-XXXX` confirmation code formatting.
- **Frontend Android Bridge · Vitest (`androidBridge.test.ts`)**: 4/4 tests passing (31/31 total Vitest tests) covering `isAndroidNative()`, `normalizeMobilePrefs()`, `(epoch, stream, seq)` monotonic envelope filtering, and `AndroidConnectOverlay` states (empty, saved PCs, pending confirmation code, revoked alert).
- **Backend & Workspace · `scripts/verify.ps1`**: `.NET 10` Release build (0 warnings, 0 errors), **89/89** xUnit tests, ESLint clean, **31/31** Vitest tests.
- **Pending physical-device verification**: No physical Android handset was connected over ADB during the Phase 8 automated build (`adb devices -l` returned 0 devices). Physical-phone QR scanning, pinned TLS over Wi-Fi LAN, live 1 Hz/25 Hz streaming, remote GSMTC control, display controls, and live revocation await manual handset testing with `artifacts/android/Pulsar.apk`.
