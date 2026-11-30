# V1 delivery plan

**Phase numbering reconciliation.** The original V1 plan listed Secure connection as Phase 2. Following owner approval of the fixture dashboard and multi-style theme engine milestones (Phase 2, Phase 2.1 and Phase 2.2), the delivery phases are renumbered below so production milestones proceed sequentially from Phase 3 through Phase 9.

**Completed milestones.**
- **Phase 0 · Plan** — Planning documents, architecture, API, security and test specifications.
- **Phase 1 · Toolchain and integration evidence** — Monorepo scaffold, locked builds, provider probe and loopback pinned TLS probe ([Phase 1 results](PHASE1.md)).
- **Phase 2 / 2.1 / 2.2 · Fixture dashboard, cockpit/VFD redesign and multi-style theme engine** — Loopback fixture dashboard with 6 Performance styles, 5 Now Playing styles and persistent appearance controls ([Phase 2.2 report](PHASE2.2.md)).
- **Phase 3 · Secure connection infrastructure** — Desktop-side embedded ASP.NET Core / SignalR host, TLS certificate lifecycle, single-use QR pairing, desktop confirmation, DPAPI grant storage, access tickets, rate limiting and live revocation ([Phase 3 report](PHASE3.md)). Physical Android pairing and certificate-pinning gates remain open until Phase 8.
- **Phase 4 / 4.1 · Real hardware telemetry & sensor compatibility** — Live 1 Hz Windows CPU (including read-only ASUS `ATKACPI` standard-user CPU temperature fallback), multi-GPU (LibreHardwareMonitor + NVML fallback), `GlobalMemoryStatusEx` physical RAM and physical LAN throughput providers connected to SignalR, WPF Live Telemetry and the loopback-only live graphical preview ([Phase 4 report](PHASE4.md), [Phase 4.1 report](PHASE4.1.md)).
- **Phase 5 · Windows media integration** — Live Windows GSMTC session discovery, metadata/album/timeline projection, capability-aware Play/Pause/Prev/Next controls and multi-session selection connected to SignalR and the Now Playing live preview across all 5 music styles ([Phase 5 report](PHASE5.md)).
- **Phase 6 · Real audio visualization** — Live Windows WASAPI render loopback capture (`NAudio.Wasapi`), 4,096-sample Hann-windowed 24-band logarithmic FFT and independent L/R stereo dBFS RMS/peak meters driving all 5 music styles over SignalR and the loopback-only live SSE preview ([Phase 6 report](PHASE6.md)).

| Phase | Work | Exit criteria |
| --- | --- | --- |
| 0 · Plan | Inventory the repository and environment. Decide ownership, wire contracts, pairing, UX and tests. | Nine planning documents present, original README preserved, compatibility gaps recorded, owner can review the full scope. |
| 1 · Toolchain and integration evidence | Create the monorepo skeleton and lock dependency versions. Build WPF and a fixture dashboard. Make a Windows provider probe and loopback pinned transport probe. | Reproducible frontend build and type check, xUnit and Vitest run, WPF loads WinRT/NAudio/LHM, pinned HTTPS/WSS verified on loopback. |
| 2 / 2.1 / 2.2 · Animated fixture dashboard and theme engine | Build Performance and Now Playing screens on deterministic fixtures with automotive cockpit, retro VFD and multi-style theme engine. | All 11 presets pass viewport, reduced-motion, persistence, missing-sensor and disconnected-state checks on loopback preview. |
| 3 · Secure connection infrastructure | Implement embedded ASP.NET Core/SignalR host in WPF, private-LAN interface selection, non-exportable TLS leaf management, single-use QR pairing, desktop confirmation, DPAPI grant storage, access tickets, rate limiting and live revocation using deterministic providers. | Two clients can pair independently. Replayed, expired or concurrent QR claims fail. Unapproved clients receive no data. Revocation closes live streams within 1 s and survives restart. Restart retains approved grants and requires a new ticket. Desktop-side automated tests pass; Android handset proof deferred to Phase 8. |
| 4 · Real hardware telemetry | Replace fixture metrics with real CPU, GPU, RAM and network providers. Investigate unavailable CPU temperature without requiring administrator privileges. | Reference run delivers 55–65 metrics events per minute. Missing sensors carry explicit reasons. Counter resets avoid spikes. |
| 5 · Windows media integration | Follow active GSMTC sessions (Spotify, YouTube Music and other supported players), implement capability-aware controls and position correction. | Titles and advertised commands work on supported sessions. Session changes cannot redirect an old request. |
| 6 · Real audio visualization | Implement WASAPI loopback capture, FFT processing, 24 frequency bands and approved independent stereo amplitude measurements. | Known tone lights expected band, silence decays, multiple clients share 24-band stream at 20–30 Hz without persisting or transmitting raw PCM. |
| 7 · Windows desktop application | Finalize WPF desktop management, system tray persistence, reversible opt-in startup and Windows installer. | Closing and reopening the WPF window keeps clients live. Quit releases port and capture device. Opt-in startup is reversible. |
| 8 · Android application | Upgrade Android Studio/SDK for Capacitor 8, implement native secure transport bridge with certificate pinning, QR scanner, Android Keystore storage, immersive fullscreen and APK packaging. | Pinned HTTPS/WSS interoperate on physical private LAN and reject mismatched cert/SAN before sending credentials. |
| 9 · Testing, optimization and release | Run clean-install, long-session, negative-auth, accessibility and resource benchmarks with locked release builds. Package Windows and Android release artifacts. | Record full [release matrix](TESTING.md) results on named PC and handset hardware with WAN disconnected. |

## Blockers and decisions

| Issue | Effect and resolution |
| --- | --- |
| Capacitor 8 toolchain | The observed Android Studio and platform SDK fall below the chosen baseline. Update to Studio 2025.2.1+ with platform 36 for the native build after approval (Phase 8). Windows and browser-fixture work proceed independently. |
| Secure native transport | Handset proof must cover first scan, IP SAN validation, both transports, token expiry and live revocation. Keep the same pin and on-link policy for every network path. Desktop-side server and loopback verification completed in Phase 3; physical Android verification deferred to Phase 8. |
| Windows sensors and hybrid graphics | Establish which readings are available as a standard user on the Intel/NVIDIA reference PC. A documented unavailable reading is an expected device state. Never relax driver or OS security to meet a demo target. |
| Windows media and audio | Prove access from the chosen desktop deployment and test two real apps, endpoint switching and silence. If deployment identity blocks GSMTC, evaluate an MSIX manifest with globalMediaControl and record the decision before release packaging. |
| Phone and LAN | A compatible physical Android phone, sufficiently recent WebView and a reachable private LAN are needed for latency, trust and lifecycle evidence. Their status was not established by toolchain inventory. |

Package versions and timing/resource budgets are proposals until measured. The desktop target is Windows 11 x64. V1 networking targets a shared private IPv4 subnet. This keeps the first release's pairing, routing and device test matrix explicit.
