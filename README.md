# Pulsar-
 A futuristic, real-time PC monitoring and media control dashboard that transforms your Android phone into a secondary display, featuring animated hardware metrics, swipeable screens, and a retro audio-reactive LED spectrum visualizer.

**Feel Your System.**

## V1 planning status

Pulsar is at the architecture review stage. This repository contains the V1 plan. Implementation starts after owner approval.

A WPF desktop application will sample the PC, follow the current Windows media session and process audio from the playback endpoint. Its embedded ASP.NET Core server will send hardware snapshots at about 1 Hz and 24 processed audio levels at about 25 Hz over SignalR. The Android app will package a React dashboard with Capacitor, with two swipeable screens, Performance and Now Playing.

Pairing begins with a QR on the PC and confirmation on the desktop. A native Android bridge will validate the PC's certificate, store the device credential and carry HTTPS/WSS traffic on the private LAN. Media controls will use Windows' active session, including compatible Spotify and YouTube Music sessions.

## Planning documents

| Document | What to review |
| --- | --- |
| [Requirements and compatibility](docs/REQUIREMENTS.md) | V1 scope, installed versions, dependency choices and Android build blocker |
| [Architecture](docs/ARCHITECTURE.md) | Monorepo layout, Windows integration limits, processing and application lifetime |
| [Dashboard design](docs/DESIGN.md) | Both screens, visual system, accessibility and desktop interactions |
| [API and events](docs/API.md) | Pairing routes, snapshot types, SignalR messages and media command behavior |
| [Security](docs/SECURITY.md) | LAN binding, certificate trust, enrollment, credential storage and revocation |
| [Roadmap](docs/ROADMAP.md) | Phases, blockers and approval gates |
| [Testing](docs/TESTING.md) | Automated and physical-device checks, timing and resource budgets |
| [Contributor guidance](AGENTS.md) | Working agreements and project boundaries |

## Environment summary

Node 22.13.0, npm 11.6.2 and .NET SDK 10.0.404 are present. The selected Capacitor 8 Android build needs Studio Otter 2025.2.1 or newer and Android platform 36. This workstation has Studio Meerkat and platforms 34 and 35. Dependencies, sensor coverage, media controls and pinned transport will receive their first build or live verification after approval. [Capacitor Android requirements](https://capacitorjs.com/docs/updating/8-0)
