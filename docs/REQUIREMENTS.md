# Pulsar V1 requirements

**Feel Your System.** A person pairs an Android phone with their Windows PC, sees live system activity, then swipes to control the current Windows media session. The PC and phone can operate together with Internet access disconnected.

## Product acceptance

| Area | Observable behavior |
| --- | --- |
| Performance | Show computer name and connection state, CPU and selected GPU usage (%) and temperature (°C), physical RAM used/total and percentage, and separate download/upload rates. Animate the circular load gauges and numerals, scroll live activity graphs and fill a segmented RAM bar. |
| Now Playing | Show title, artist, source application, elapsed time and duration when available. Previous, play/pause and next reflect the session's capabilities. The central visual is a real 24-band retro LED spectrum with peak hold and smooth decay. |
| Navigation | Exactly two horizontal swipe destinations, also reachable by accessible controls. Both work in portrait, landscape and fullscreen. Honor reduced motion and system insets. Pairing and settings are dialogs or desktop views. |
| Windows | One WPF application samples in the background, hosts the local server, displays pairing QR codes, lists paired and connected devices, revokes access, minimizes to tray and exits cleanly. Startup at user sign-in is opt-in and reversible. |
| Local operation | Support multiple independently approved devices. Authenticate pairing, telemetry and commands. Package dashboard assets and fonts with the phone. Media providers can have their own Internet needs. |
| Data and timing | Sample hardware at about 1 Hz and deliver processed spectrum at 20–30 Hz while viewed. Use Windows audio output, including other audible apps on that endpoint. Keep raw audio in short-lived PC memory. |
| Failure handling | Identify missing sensors, absent sessions, incomplete metadata, unavailable output, silence and stale connections. Disable actions that cannot succeed. Reconnect with a fresh snapshot. |

## Compatibility baseline and evidence

Inventory on **2026-11-29** used read-only Git, CLI, registry and SDK-directory inspection. At entry, `main` tracked `origin/main` and Git reported a clean tree at `e7c9605`. The only tracked file was the introductory README. Remote state is the local tracking reference.

| Local component | Observed | Planning consequence |
| --- | --- | --- |
| Windows | x64, build 26300.10075, display version 26H2 | Windows 11 x64 is the V1 desktop target. The build number identifies this machine more reliably than the legacy registry product name. |
| Node / npm | 22.13.0 / 11.6.2, both returned versions together | Meets the Vite 8 Node 22.12 floor and Capacitor 8 Node 22 floor. |
| .NET | SDK 10.0.404, MSBuild 18.9.15, ASP.NET Core and Windows Desktop runtimes 10.0.15. Both reference packs present. No optional .NET workloads installed. | Use the .NET 10 SDK, shared framework and WPF SDK support. Android is built by Gradle through Capacitor. |
| Editor and CLI | Git 2.53.0.windows.1, VS Code 1.147.0 x64, Codex CLI 0.171.0-alpha.13 | All reported versions. |
| Android Studio / Java | Meerkat 2024.3.1 Patch 1, build 243.24978.46.2431.13208083. Bundled JBR 21.0.5 includes javac. PATH Java reports 21.0.9. | Use the Gradle JDK associated with the supported Studio installation and record it with the wrapper build. [Studio build mapping](https://plugins.jetbrains.com/docs/intellij/android-studio-releases-list.html) |
| Local Android SDK | Platforms 34 and 35, Build Tools 34.0.0 and 35.0.0, adb 35.0.2 in platform-tools | **Android packaging blocker for the selected baseline.** Capacitor 8 requires Studio Otter 2025.2.1+ and compile/target SDK 36. Plan the missing platform and IDE update after approval. Build Tools and platform SDK numbers are separate. [Capacitor upgrade guide](https://capacitorjs.com/docs/updating/8-0) |
| Reference PC hardware | Intel Core i7-13650HX, Intel UHD Graphics and NVIDIA GeForce RTX 4060 Laptop GPU in the registry | A hybrid-GPU test host. Registry enumeration establishes device presence only. Sensor visibility, media sessions, audio and a handset connection still need live tests. |

## Dependency decisions

These are proposed compatible lines. Published engine ranges, peer metadata and target frameworks support selection. Exact patches, transitive packages and native assets need a clean restore and build after approval.

| Packages | Selected baseline and compatibility |
| --- | --- |
| React, React DOM, TypeScript, Vite | React/DOM 19.x with aligned types, TypeScript 5.9.x, Vite 8.x and React plugin 6.x. Node 22.13.0 meets Vite's 22.12 floor and TypeScript 5.9.3's Node 14.17 floor. Run a separate type check. [Vite 8 and React plugin](https://vite.dev/blog/announcing-vite8) · [TypeScript package engines](https://github.com/microsoft/TypeScript/blob/v5.9.3/package.json) |
| Tailwind CSS | Match Tailwind and its Vite plugin at 4.2.2 or later in 4.x for Vite 8 peer support. Target Chromium WebView 111+ and test the oldest supported renderer with the production bundle. [Vite 8 support](https://github.com/tailwindlabs/tailwindcss/releases/tag/v4.2.2) · [CSS browser floor](https://tailwindcss.com/docs/compatibility) |
| Motion, Recharts | Motion 12 via `motion/react` supports React 18.2+. Recharts 3 supports React 19. Match `react-is` to the installed React version. [Motion](https://motion.dev/docs/react-installation) · [Recharts](https://github.com/recharts/recharts) |
| Swiper, Lucide, Canvas | Use Swiper's React entry point and a Lucide React release declaring the React 19 peer. Canvas 2D is a WebView API. Check gesture handling, icon rendering and canvas scaling on a phone. [Swiper React](https://swiperjs.com/react) · [Lucide peer declaration](https://github.com/lucide-icons/lucide/blob/main/packages/lucide-react/package.json) |
| Vitest | 4.1.x supports Vite 8. Use a Node-22-compatible test environment for component tests. [Vitest 4.1 release](https://vitest.dev/blog/vitest-4-1) |
| Capacitor, Android | Align core, CLI and Android at 8.x. API 24 minimum, API 36 compile/target and a compatible WebView. Reference toolchain is AGP 8.13, Gradle wrapper 8.14.3 and JDK 21. Keep the matching template's patch versions together. [Capacitor environment](https://capacitorjs.com/docs/getting-started/environment-setup) · [Android build settings](https://capacitorjs.com/docs/updating/8-0) |
| WPF, ASP.NET Core, SignalR | .NET 10 LTS, in-process Kestrel and the SignalR server from the ASP.NET shared framework. Use Microsoft's matching 10.x Java client in the Capacitor bridge. Verify pinned HTTPS and WSS on a handset. [Microsoft support lifecycle](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) · [Java client](https://learn.microsoft.com/en-us/aspnet/core/signalr/java-client?view=aspnetcore-10.0) |
| LibreHardwareMonitor | `LibreHardwareMonitorLib` 0.9.6 includes a net10.0 asset. Sensor access depends on the device, privileges and driver. [Published targets](https://www.nuget.org/packages/LibreHardwareMonitorLib/0.9.6) · [Driver release notes](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/tag/v0.9.6) |
| NAudio, FFT | `NAudio.Wasapi` 3.3.0 targets .NET 9 and is consumable by .NET 10. Use the accompanying Core DSP primitives for FFT. Confirm API shape and sample formats in the Windows spike. [NAudio.Wasapi](https://www.nuget.org/packages/NAudio.Wasapi/3.3.0) |
| GSMTC, xUnit | Versioned Windows TFM supplies the WinRT projection. xUnit v3 supports .NET 8 and later. Use a stable v3 runner compatible with `dotnet test`. [Windows desktop API targeting](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/desktop-to-uwp-enhance) · [xUnit target frameworks](https://xunit.net/docs/getting-started/v3/getting-started) |

V1 needs neither an external database nor a hosted service. Electron, Express.js, Socket.IO, a separate Node backend, provider API credentials and raw-audio transmission are outside the project scope.
