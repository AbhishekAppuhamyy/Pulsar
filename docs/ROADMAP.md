# V1 delivery plan

**Phase 1 review.** The Windows scaffold, provider probe, browser preview and locked builds are available. The Android APK and physical handset transport gates remain open until the deferred Android implementation. See the [Phase 1 results](PHASE1.md).

**Fixture UI milestones.** The owner approved the Phase 2 dashboard design and authorized the Phase 2.2 theme engine. The [theme engine report](PHASE2.2.md) records the implementation and browser evidence for review. Secure connection in the original delivery plan below has its own approval gate.

| Phase | Work | Exit criteria |
| --- | --- | --- |
| 0 · Plan | Inventory the repository and environment. Decide ownership, wire contracts, pairing, UX and tests. | Nine planning documents present, original README preserved, compatibility gaps recorded, owner can review the full scope. Owner approval opens phase 1. |
| 1 · Toolchain and integration evidence | Create the monorepo skeleton and lock dependency versions. Build WPF and a fixture dashboard. Make a small Windows provider probe and a real Android transport probe. Provision the selected Android toolchain when authorized. | Reproducible frontend build and type check, xUnit and Vitest run, WPF can load WinRT/NAudio/LHM, APK launches on a phone. Record sensor matrix, Spotify and YouTube Music session exposure, and real endpoint behavior. Pinned HTTPS and WSS interoperate and reject a mismatched certificate. Resolve any deployment-identity issue before depending on GSMTC. |
| 2 · Secure connection | Implement local listener, QR enrollment, desktop confirmation, protected grant storage, tickets, subscription and revocation. Use deterministic data providers for this gate. | Two phones can pair independently. Replayed or expired QR fails. Unapproved phone receives no data. Revocation terminates that phone's open stream within 1 s on the reference LAN. Restart retains approved grants and requires a new access ticket. |
| 3 · Performance dashboard | Connect real CPU, GPU, RAM and network providers. Build gauges, graphs, number transitions and segmented RAM. | Reference run delivers 55–65 metrics events per minute. Missing sensors have reasons. A counter reset avoids spikes. 60-second graphs and real readings work on a handset in both orientations. |
| 4 · Media and spectrum | Follow the active GSMTC session, implement capability-aware controls and position correction. Capture endpoint audio and fan out processed bands. Build the LED display. | On supported Spotify and YouTube Music sessions, titles and advertised commands work. Session changes cannot redirect an old request. A known tone lights the expected band, silence decays and two phones can consume the same 24-band stream at 20–30 Hz. |
| 5 · Desktop lifecycle and mobile polish | Finish tray, startup, device management, accessibility, fullscreen, Android pause/resume and reduced motion. | Closing and reopening the WPF window keeps clients live. Quit releases the port and capture device. Opt-in startup is reversible. Fullscreen, text scaling, both orientations, accessible navigation and reduced motion pass the handset matrix. |
| 6 · Release validation | Run clean-install, long-session, negative-auth and resource tests with locked release builds. Package the Windows and Android artifacts and notices. | Record results for the [release matrix](TESTING.md), including resource measurements on named hardware. Verify operation with Internet access disconnected and verify the telemetry schema contains only processed bands. Identify any residual device-specific limitations in release notes. |

## Blockers and decisions

| Issue | Effect and resolution |
| --- | --- |
| Capacitor 8 toolchain | The observed Android Studio and platform SDK fall below the chosen baseline. Update to Studio 2025.2.1+ with platform 36 for the native build after approval. Windows and browser-fixture work can proceed independently. |
| Secure native transport | Handset proof must cover first scan, IP SAN validation, both transports, token expiry and live revocation. Keep the same pin and on-link policy for every network path. |
| Windows sensors and hybrid graphics | Establish which readings are available as a standard user on the Intel/NVIDIA reference PC. A documented unavailable reading is an expected device state. Never relax driver or OS security to meet a demo target. |
| Windows media and audio | Prove access from the chosen desktop deployment and test two real apps, endpoint switching and silence. If deployment identity blocks GSMTC, evaluate an MSIX manifest with globalMediaControl and record the decision before release packaging. |
| Phone and LAN | A compatible physical Android phone, sufficiently recent WebView and a reachable private LAN are needed for latency, trust and lifecycle evidence. Their status was not established by toolchain inventory. |

Package versions and timing/resource budgets are proposals until measured. The desktop target is Windows 11 x64. V1 networking targets a shared private IPv4 subnet. This keeps the first release's pairing, routing and device test matrix explicit.
