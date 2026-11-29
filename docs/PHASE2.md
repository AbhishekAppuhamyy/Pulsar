# Phase 2 · Animated Dashboard UI

The owner accepted the Windows and browser portions of Phase 1 and approved this fixture UI milestone on 2026-11-29. The secure-connection implementation listed as Phase 2 in the original roadmap still requires approval. The dashboard runs entirely in the browser with deterministic inputs. The connection state and computer name describe the fixture workstation.

## Preview

Open [the local production preview](http://127.0.0.1:4173/). To restart it after closing the server, run these commands from the repository root.

```powershell
cd frontend
npm.cmd ci
npm.cmd run build
npm.cmd exec -- vite preview --host 127.0.0.1 --port 4173 --strictPort
```

Use the header buttons, drag or swipe the instruments, or select a page indicator. **Fixture settings** reproduces missing GPU sensors, a connection interruption, unavailable audio output and an absent media session. The local reduced-motion preference persists across reloads. The system preference also takes effect.

## Instruments and rendering

- **Performance.** Circular SVG dials combine major and minor ticks with a 250 ms Motion tween. The numeral and arc use the same interpolated value. The memory strip shows physical GiB and percentage. Two fixed-scale scopes display CPU/GPU utilization and incoming/outgoing byte rates. A bounded 60-sample history advances once per second while viewed. Missed samples break the traces. After three missed seconds, the workstation status shows the age of the last good sample.
- **Now Playing.** The fixture player projects elapsed time from a monotonic clock. Pause freezes the timeline and sends silence to the analyzer. The analyzer subscribes through a callback that accepts the V1 spectrum payload shape. Its module has no fixture import. A future provider can supply low-to-high integer band levels through the same callback. An absent media session disables transport while the independent PC output can still drive the analyzer.
- **Canvas.** A single latest-frame slot feeds 24 columns of 16 segments. Each meter has elapsed-time attack and release constants of 40 and 180 ms. Peak hold lasts 400 ms and then drops one segment per 80 ms. The backing buffer follows the display pixel ratio. Canvas updates run outside React. The render loop sleeps once levels settle, and the screen unsubscribes on navigation or document hiding. Reduced motion displays discrete readings at up to five updates per second.
- **Layout.** Landscape pairs the gauges and memory with the scopes, or the analyzer with the transport. Portrait reorders the same instruments vertically. Local Space Grotesk and JetBrains Mono fonts, the approved palette, close edge glow and shared instrument scales carry across both screens. The production assets include the two font licenses.

## Visual refinement · 2026-11-30

Performance uses a single dark instrument cluster. Each tachometer has a 250-degree sweep, graduations every two percentage points and a pointer driven by the same interpolated value as the central numeral. The pointer disappears when a sensor loses its reading. Slanted RAM segments are grouped in quarters of capacity. Thin dividers join the gauges, memory meter and fixed-scale telemetry plots. Taller portrait layouts give each plot its own horizontal strip.

Now Playing uses a rectangular receiver faceplate around a dark VFD-style display. Spacing between the fluorescent segments makes the individual bands and peak markers legible. The illuminated track title, source and elapsed time share the display with the spectrum. Three labeled transport keys sit below the readout. Both screens use the existing local fonts and blue/cyan palette.

The refinement added no dependencies. The fixture providers, spectrum timing, tests and loopback preview configuration carry forward from the first Phase 2 build.

## Cockpit and receiver detail pass

The paired dials now share a continuous hood. Five sectors divide each 250-degree sweep into equal load ranges. Three tick lengths distinguish the major graduations, midpoints and subdivisions. A spindle-mounted needle follows the existing gauge tween, and the inset percentage sits below its sweep. The RAM meter rises in four capacity groups with a 0–100% scale. Each telemetry strip pairs a solid primary trace with a dashed secondary trace and a matching legend.

The receiver places its spectrum and metadata inside one recessed display. Elapsed time has larger numerals than the total duration. A separate full-width rail holds the PC output indicator and the three transport keys. Raised key edges and recessed key wells separate the controls from the illuminated readouts. The existing fonts, fixtures, animation timing and dependencies serve both screens.

## Instrument and phosphor colors

The cockpit uses cool white for normal dial numerals, blue and ice cyan for the needles, and a neutral gray-blue for unavailable readings. The upper scale ticks mark the caution and critical load ranges even at idle. Temperature and RAM readouts take their color from their own measurements. The RAM strip uses the underlying capacity fraction before display rounding. Solid blue and dashed pale blue identify the two telemetry channels at every rate.

| Fixture reading | Amber begins | Red begins |
| --- | --- | --- |
| CPU or GPU utilization | 80% | 95% |
| Physical memory used | 80% | 95% |
| CPU temperature | 85 °C | 95 °C |
| GPU temperature | 80 °C | 90 °C |

These inclusive thresholds are fixture display conventions. Hardware-specific thermal limits would require provider information in a later milestone.

The receiver uses a dark display well with dim teal inactive segments. Lit segments use phosphor cyan and aqua, with pale cyan reserved for held peaks. The track title, elapsed time and progress indicator share the display palette. The transport keys retain a subdued blue metal finish. Canvas reads the receiver's CSS colors once per subscription. The color pass added no dependencies.

## Dependency decisions

Swiper 12.2.0 handles touch and mouse gestures. Motion 12.23.24 handles interruptible gauge transitions. Both are exactly pinned in the npm manifest and lockfile. Installation passed strict engine and peer checks with Node 22.13.0, React/React DOM 19.3.1 and Vite 8.4.0. Motion declares React 19 peer support. The four fixed-scale traces use SVG paths and the instrument layout uses CSS grid and media queries. This kept Recharts and Tailwind out of the dependency tree for this milestone.

## Verification

The production bundle ran on the Phase 1 Windows reference PC (Core i7-13650HX, Windows build 26300.10075) using Edge 158.0.4370.45. Mobile evidence comes from browser viewport and touch emulation.

| Check | Result |
| --- | --- |
| ESLint, TypeScript 5.9.3 and Vite production build | Passed. Main JS approximately 121.7 kB gzip and CSS 6.2 kB gzip. |
| Vitest 4.1.12 | Ten tests passed. Five exercise the fixture color thresholds and missing readings. The other cases cover deterministic readings, 24 bounded bands, attack across frame rates, peak hold, stepped release, silence and discrete reduced-motion levels. |
| .NET 10 Release build and existing backend tests | All four projects built with warnings treated as errors. Six xUnit cases passed, including the existing loopback TLS transport test. |
| Layout | Both screens fit 360 × 640, 390 × 844, 640 × 360, 844 × 390 and 1280 × 800 CSS pixels. Document width and height matched each viewport at default text size. |
| Navigation and media | Touch swipes in both directions, mouse drag and clickable indicators passed. Track navigation changed metadata. Pause froze elapsed time and settled the LEDs. Play resumed animation. |
| Exceptional states | Missing GPU displayed an em dash and unavailable temperature. Disconnection showed stale age and disabled transport. No session disabled commands. Missing output displayed the analyzer message. |
| Motion and fullscreen | One-second desktop samples observed approximately 60 canvas draws while active and five with emulated system reduced motion. Switching to Performance stopped canvas draws. Windowed Edge reported fullscreen entry and exit through the dashboard controls. |

The refinement run passed ESLint, a separate TypeScript check, the production build, five Vitest cases and six backend tests. Edge exercised both screens at all five listed viewport sizes with no document overflow. Touch swipes, clickable page indicators, pause/resume, track changes, missing sensors, stale status, missing audio, absent media and reduced-motion navigation passed. The mouse-drag, frame-count and windowed fullscreen results above are from the original Phase 2 run.

The cockpit and receiver detail pass repeated the locked restores, four-project Release build, ESLint, TypeScript, production build, five Vitest cases and six backend tests. The final viewport check covered both screens at all five listed sizes. Tighter vertical spacing on compact phones resolved a seven-pixel overflow at 360 × 640. The four images below show the revised production build.

The color pass passed the complete repository verification script. In portrait and landscape, Edge reported the expected computed temperature and RAM colors for amber and red, neutral text for unavailable temperature, and the expected Canvas pixels for inactive, active and peak segments. Calculated contrast against the dial face is 5.84:1 for red temperature text and 10.09:1 for amber. Phosphor cyan text against the receiver panel is 12.82:1.

### Screenshots

| Screen | Portrait · 390 × 844 | Landscape · 844 × 390 |
| --- | --- | --- |
| Performance | [Portrait instruments](phase2/performance-portrait.png) | [Landscape instruments](phase2/performance-landscape.png) |
| Now Playing | [Portrait analyzer](phase2/now-playing-portrait.png) | [Landscape analyzer](phase2/now-playing-landscape.png) |

## Remaining evidence

Physical Android WebView performance, sustained frame times, TalkBack, display cutouts, lifecycle and native immersive fullscreen remain handset checks. Browser draw counts measure calls to the canvas renderer on the reference PC. Production sensors, media sessions, FFT, enrollment and LAN transport remain later milestones. The Android toolchain and APK gates remain deferred.
