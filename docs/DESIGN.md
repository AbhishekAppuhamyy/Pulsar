# Dashboard and desktop design

**Feel Your System.** The dashboard pairs the geometry of a digital stereo with a blue instrument panel. The load gauges anchor Performance. The LED analyzer anchors Now Playing.

## Visual system

| Token | Value | Use |
| --- | --- | --- |
| Background | `#030914` | Full-bleed canvas and dark space around the instruments |
| Surface | `#0B1729` | Header and panel groups |
| Card | `#101F35` | Individual instruments and control surfaces |
| Border | `#183653` | Dividers and inset tracks |
| Primary blue | `#168AFF` | Active controls and filled gauge arcs |
| Cyan | `#38BDF8` | Secondary trace and illuminated LEDs |
| Highlight | `#67E8F9` | Peak markers and focused controls |
| Text | `#EAF6FF` | Main text and key readings |

Use locally packaged **Space Grotesk** for names, titles and labels, and **JetBrains Mono** with tabular numbers for readings, times and device confirmation codes. Include font licenses with the eventual distribution. Keep glows close to active edges and leave enough dark space to distinguish adjacent LED segments. Use text and icon shape alongside color for state. Verify text contrast of at least 4.5:1 for regular text and 3:1 for large text. Use a visible focus ring with 3:1 contrast against its surroundings.

## Performance

In portrait, place the computer name and connection state in the header. Below it, align CPU and GPU gauges with load in the center, temperature underneath and a short hardware label. Follow with a full-width RAM segment bar, used/total GiB and percent. Show download and upload with directional labels, live rates and scrolling traces. A shared 60-second time axis and labeled CPU/GPU percentage traces make a brief spike identifiable.

In landscape, place gauges and RAM on one side and activity graphs on the other. Keep both network scales and units explicit. Format wire byte rates as KiB/s or MiB/s, handle zero without changing units erratically and break graph lines across lost samples. Clamp arc fill to 0–100%. Show a missing numerical reading as an em dash with an accessible availability reason. Display an actual zero as zero.

Animate gauges and displayed numbers toward the latest valid sample over about 250 ms. A new sample retargets the current displayed value. Draw charts at the acquisition rate. Keep the last complete snapshot during a short disruption and label it stale with its age.

## Now Playing

Use the central display area for a Canvas 2D bank of 24 equal-width LED columns, bass at the left. Each column has 16 segments with a dark off state, blue-to-cyan fill and a single bright peak marker. Size the backing buffer for device pixel ratio and resize on orientation changes. Read the latest normalized band array from a bounded buffer. One requestAnimationFrame loop draws the canvas without scheduling a React render for every frame.

Use a fast attack (about 40 ms), a slower release (about 180 ms) and a 400 ms peak hold followed by stepped decay. Calculate movement from elapsed time so different refresh rates have the same behavior. Decay to the bottom on measured silence. An unavailable endpoint clears the LEDs and shows “Audio output unavailable.” The caption “PC audio output” clarifies why another app's sound can appear during a paused song.

Place the song title, artist and source near the analyzer, then the elapsed/duration readout and previous, play/pause and next buttons. Treat progress as read-only in V1. Center the play/pause button and distinguish the current action with a screen-reader label. In landscape put metadata and transport alongside the analyzer. Wrap long titles, handle unknown metadata and label live or unknown duration appropriately. With no media session, keep PC audio visualization available and disable media controls.

## Navigation, motion and status

- Swiper owns the horizontal gesture. Two labeled page buttons offer the same destinations to keyboard, switch and screen-reader users. Preserve vertical scrolling at large text sizes. Use Motion for short gauge and page content transitions while Swiper owns slide position.
- Expose a fullscreen toggle backed by Android immersive mode. Respect display cutouts, gesture areas, insets and system back. Restore the previous layout on exit.
- Honor system reduced motion and a local preference. Remove slide travel, number tweening, glow pulses and interpolated chart movement. Replace spectrum animation with discrete measured levels at up to 5 visual updates/s and a static peak marker per update. Stop animation loops when hidden or backgrounded.
- Keep touch targets at least 48 dp. Give charts a recent text summary and the canvas an accessible description. Announce changes of connection or track once. Frequent metric and band updates stay out of live regions.
- Use “Pair with PC,” “Connecting,” “Connected” and “Reconnecting” as distinct connection states. After three missed one-second metric updates mark values stale and disable transport commands until resynchronized. On a trust or credential failure give the appropriate re-pair action.

## Desktop interaction

The WPF window shows monitoring status, selected LAN interface, paired devices and current connections. The pairing action shows the expiring QR, remaining time, matching code after claim, and explicit Approve and Deny buttons. A device row exposes last seen and Revoke. The tray offers Open Pulsar, Pair device and Quit. Closing the window keeps monitoring active. A checked startup preference means launch in the tray at the current user's next sign-in.

## Fixture appearance

The two dashboard pages have independent instrument and receiver presets. Classic Pulsar and Vintage VFD are the defaults. Numeric units, thermal thresholds, unavailable states and media capabilities apply across all styles. Appearance settings share original/gradient treatment, glow and reduced motion. The layout retains two swipe destinations and a settings dialog. See the [Phase 2.2 preset gallery and stereo metering boundary](PHASE2.2.md).
