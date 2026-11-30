# Phase 2.2 · Multi-style Theme Engine

Open the [loopback fixture preview](http://127.0.0.1:4173/) and choose **Fixture settings → Appearance**. Select one preset in each group. Changes apply immediately. The two dashboard pages share the color treatment, glow strength and motion preference. Reset restores Classic Pulsar, Vintage VFD, Original treatment, 40% glow and system motion behavior. The operating system's reduced-motion preference takes precedence.

## Instruments and screenshots

Each pair shows the same production bundle in Edge at 390 × 844 and 844 × 390 CSS pixels.

| Performance preset | Instrument treatment | Portrait | Landscape |
| --- | --- | --- | --- |
| Classic Pulsar | Approved spindle dials, inset numerals and quartered RAM strip | [View](phase2.2/classic-portrait.png) | [View](phase2.2/classic-landscape.png) |
| JDM Racing | Full circular bezels, white scales, red needles, amber digital windows and raked RAM segments | [View](phase2.2/jdm-portrait.png) | [View](phase2.2/jdm-landscape.png) |
| Sport Chrono | Silver concentric faces, dark precision scales, serif graduations and yellow needles | [View](phase2.2/chrono-portrait.png) | [View](phase2.2/chrono-landscape.png) |
| M Digital | Ascending angular strips and italic numerals | [View](phase2.2/digital-portrait.png) | [View](phase2.2/digital-landscape.png) |
| Formula Racing | Horizontal segmented green/yellow/red load strips and oversized numerals | [View](phase2.2/formula-portrait.png) | [View](phase2.2/formula-landscape.png) |
| Cyberpunk | Faceted violet housings with cyan-to-magenta perimeter gauges | [View](phase2.2/cyber-portrait.png) | [View](phase2.2/cyber-landscape.png) |

| Now Playing preset | Display treatment | Portrait | Landscape |
| --- | --- | --- | --- |
| Vintage VFD | Cyan segmented phosphor and pale peaks on the approved receiver layout | [View](phase2.2/vintage-portrait.png) | [View](phase2.2/vintage-landscape.png) |
| Amber Stereo | Narrow gold filaments, inset side rails, scan-lined amber lettering and spaced deck keys | [View](phase2.2/amber-portrait.png) | [View](phase2.2/amber-landscape.png) |
| Winamp Classic | Dense stepped green/yellow/red columns, pixel-inspired text and beveled horizontal keys | [View](phase2.2/winamp-portrait.png) | [View](phase2.2/winamp-landscape.png) |
| Alpine Stereo | Nearly continuous blue/cyan columns, lime peak caps and an angled display aperture | [View](phase2.2/alpine-portrait.png) | [View](phase2.2/alpine-landscape.png) |
| Analog Hi-Fi | Two illuminated moving-coil faces, simulated L/R needles and amplifier-style lettering | [View](phase2.2/analog-portrait.png) | [View](phase2.2/analog-landscape.png) |

## Implementation

The TypeScript registry in [themes.ts](../frontend/src/themes.ts) supplies names, palettes and CSS custom properties to settings previews and instruments. Both selections and the three shared preferences occupy one versioned local-storage record. Reads validate each field independently and migrate the previous reduced-motion preference. When storage is unavailable the controls work for the current session.

One metric history and one set of gauge tweens drive every Performance preset. Load zones indicate capacity use. A temperature warning comes from the corresponding temperature sensor, including its own thresholds and unavailable state. Original treatment retains each preset's native finish, including Alpine's illuminated gradient and Formula's discrete load zones. Gradient treatment also colors gauge fills, RAM or progress strips and spectrum levels. Glow changes light around active instrument edges and text.

Four receiver styles share the same latest-frame buffer, 24-band Canvas meter, peak hold and attack/release calculations. Palette changes repaint even a settled or paused display. Track selection, playback position, commands and availability belong to the shared player. Changing its display preserves that state. The analog meters stop scheduling work offscreen, settle on pause and use discrete updates at up to five per second with reduced motion.

## Stereo data boundary

Analog Hi-Fi explicitly labels its two scripted level envelopes **Simulated stereo levels**. Each envelope is a function of fixture time. The meter never reads the mono spectrum or reconstructs channel separation. Missing output or a lost connection parks both needles and displays the unavailable message. A missing media session permits simulated PC output to continue independently of transport controls.

A production stereo meter would need a separately approved Windows-provider and transport contract carrying left and right metering values, a channel layout, a sampling timestamp and an availability state. That contract must define the measurement (for example, per-channel RMS dBFS), integration window, silence floor and display calibration before the face can represent a calibrated VU reading. Mono or missing channels would need an explicit display state. The existing V1 spectrum contract continues to carry only 24 bounded band levels.

## Verification and limits

The browser matrix uses the Phase 1 reference PC and Edge 158.0.4370.45. Each of the eleven presets was selected through Appearance and checked at 360 × 640, 390 × 844, 640 × 360, 844 × 390 and 1280 × 800 CSS pixels. Screenshots use the Original treatment. Phone dimensions are emulated. Physical Android performance, TalkBack and native fullscreen remain handset gates.

| Check | Evidence |
| --- | --- |
| Locked build | The repository verification script passed locked NuGet restore, all four .NET 10 Release builds with warnings treated as errors, six xUnit tests, clean npm install, ESLint, TypeScript, the Vite build and thirteen Vitest cases. The production assets include approximately 124.9 kB gzipped JavaScript and 7.9 kB gzipped CSS. Package manifests and lockfiles carry forward from Phase 2. |
| Independent choices and reset | Changing each preset preserved the other selection. Both styles, gradient treatment, zero glow and reduced motion survived reload. A full shutdown and restart of the isolated browser profile restored JDM Racing and Analog Hi-Fi. Reset restored all five defaults. |
| Instrument rendering | Edge reported the yellow Sport Chrono SVG needle and Canvas pixel samples confirmed the Vintage and Amber phosphor colors after switching. The simulated analog needles moved during play and settled on pause. |
| Missing and stale data | Every Performance style displayed a missing GPU reading and unavailable temperature. Every receiver disabled transport and displayed unavailable output during disconnection. The host displayed stale age after three missed seconds. |
| Timing | Under system reduced motion, Canvas drew and the analog needle updated at most five times in the sampled second. Switching to Performance stopped Canvas draws. Previous and next changed the fixture track through the shared controls. |

## Completion audit

The audit began at the committed theme engine (`daddd0e`) with a clean working tree. The six Performance presets, five receiver presets, appearance controls, local preferences, independent simulated stereo meters and 22 gallery images were already present.

VS Code reported five TS2882 errors in `frontend/src/main.tsx`. Three concerned the bundled Fontsource stylesheets and two concerned `style.css` and `themes.css`. The pinned TypeScript compiler reproduced all five with side-effect import checking enabled. The frontend now includes Vite's client asset declarations and enables `noUncheckedSideEffectImports` in its project configuration. The production build still verifies the actual stylesheet files. After the fix, the live VS Code Problems panel reported zero workspace problems.

### Using the existing preview

Open [the Pulsar preview](http://127.0.0.1:4173/) first. If it displays Pulsar, reuse it. Rebuilding updates the files served from `frontend/dist`. Refresh the page after the build. Vite's “Found another Vite preview process for this project” message identifies an existing server. The audit matched its listening PID, command line and served Pulsar bundle before restarting that instance for the clean install. The other project's development server on port 5173 remained running. When the Pulsar preview is stopped, the [Phase 2 startup instructions](PHASE2.md#preview) start it on the same loopback URL.

### Final audit results

- The locked restore, four-project Release build, ESLint, stricter type check and production build passed. All 13 Vitest cases and six xUnit cases passed.
- All 11 presets passed all five viewport checks (55 combinations) at default text size, with independent selection and no document overflow. Fresh portrait and landscape captures were checked against the existing gallery dimensions.
- Appearance survived page reload and a full Edge restart. Reset restored the defaults. SVG and Canvas recoloring, analog needle motion and pause, reduced motion, hidden rendering, missing GPU readings and disconnected transport passed.
- The preview returned HTTP 200 and the served JavaScript matched the rebuilt file by SHA-256. Phase 2.2 fixture implementation and browser verification are complete. Physical Android validation remains a separate gate.
