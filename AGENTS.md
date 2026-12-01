# Working on Pulsar

Pulsar pairs a Windows monitor and media controller with a local Android dashboard. Phases 1, 2, 2.1, 2.2 (fixture UI and multi-style theme engine), Phase 3 (desktop-side secure connection infrastructure), Phase 4 / 4.1 (real Windows hardware telemetry and read-only ASUS ATKACPI CPU temperature fallback), Phase 5 (Windows GSMTC media integration), Phase 6–6.8 (real WASAPI loopback FFT, independent stereo dBFS meters, and rebuilt Canvas automotive dashboards), Phase 7 (Windows desktop control center, system tray, single-instance, startup integration, and Inno Setup installer), and Phase 8 (Capacitor 7.6.11 Android mobile app, native Kotlin pinned TLS / Keystore AES-256-GCM / SignalR bridge, offline CameraX + ZXing QR scanner, and debug-signed `artifacts/android/Pulsar.apk`) are implemented. Keep the browser entry point fixture-only. Physical Android handset verification of Phase 8 and any Phase 9 release hardening require separate user approval.

## NON-NEGOTIABLE GIT RULE

- **NEVER** automatically stage, commit or push anything.
- Do **not** run `git commit`, `git add`, `git push`, `git commit --amend`, `git clean`, `git stash`, `git reset`, `git rebase`, automatic checkpoints, or any destructive Git operation.
- Do **not** discard existing user changes.
- Leave all changes in the working tree for manual review by the repository owner, who manages Git commits directly.
- This rule supersedes all previous instructions requesting automatic commits.

## Repository conventions

- Inspect Git status and relevant project files before editing. Preserve existing work and follow the owner's scope.
- Use React, TypeScript and Vite in `frontend/`. Package the Android build with Capacitor. Node and npm are development tools. The only application server is ASP.NET Core in the WPF process.
- Target .NET 10. Keep wire types, interfaces and deterministic calculations in Core. Keep Windows APIs in Desktop and transport/authentication in Server. Desktop composes both. Keep the UI dispatcher and capture callbacks free of blocking work.
- Keep all sensor access, audio sampling and FFT on Windows. A spectrum message contains 24 bounded band levels. PCM, individual FFT bins, media artwork and microphone capture are outside V1.
- Use a standard-user process, a selected private LAN interface and authenticated TLS. Changes to drivers, firewall policy, trust stores and Windows startup require a separate, explicit user action. Device approval and revocation belong to the local desktop UI.
- Use fixtures for repeatable tests. Treat missing values, silence, unsupported commands and disconnection as first-class states. Never substitute fixture data in a live dashboard.

## Changing a contract

Update [the wire contract](docs/API.md), both consumers and the relevant fixtures together. Preserve the meaning and units of existing V1 fields. Review the [security design](docs/SECURITY.md) when changing endpoints, identity or storage. Use [the test matrix](docs/TESTING.md) to distinguish automated checks from physical-device evidence.

## After implementation approval

Pin exact compatible packages and leave the lockfiles for owner review with the first scaffold. Record the reference PC, handset and build versions with performance results. Use [the roadmap](docs/ROADMAP.md) for the acceptance criteria of each phase.
