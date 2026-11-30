import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it } from 'vitest'
import { NowPlayingDashboard } from '../components/NowPlayingDashboard'
import { PerformanceDashboard } from '../components/PerformanceDashboard'
import { AnimationEngine } from '../engine/animationEngine'
import {
  DEFAULT_APPEARANCE,
  MUSIC_THEMES,
  PERFORMANCE_THEMES,
  type MusicThemeId,
  type PerformanceThemeId,
} from '../state/appearance'
import { sample } from '../transport/fixtures'

describe('Rebuilt automotive dashboards (Phase 6.8)', () => {
  it('renders all 7 Performance themes with real telemetry and unavailable CPU temp', () => {
    const engine = new AnimationEngine()
    const liveSample = { ...sample(0), cpuTemp: null, gpuTemp: 47 }
    const history = Array.from({ length: 60 }, () => liveSample)

    for (const id of Object.keys(PERFORMANCE_THEMES) as PerformanceThemeId[]) {
      const html = renderToStaticMarkup(
        <PerformanceDashboard
          engine={engine}
          appearance={{ ...DEFAULT_APPEARANCE, performance: id }}
          latest={liveSample}
          history={history}
          gpuName="NVIDIA GeForce RTX 4060"
        />,
      )
      expect(html).toContain(`data-style="${id}"`)
      expect(html).toContain('47 °C')
      expect(html).toContain('N/A')
      expect(html).toContain('NVIDIA GeForce RTX 4060')
    }
  })

  it('renders all 5 Music themes and respects live media capabilities & unavailable states', () => {
    const engine = new AnimationEngine()
    for (const id of Object.keys(MUSIC_THEMES) as MusicThemeId[]) {
      const html = renderToStaticMarkup(
        <NowPlayingDashboard
          engine={engine}
          appearance={{ ...DEFAULT_APPEARANCE, music: id }}
          active
          isLive
          connected
          media={{
            availability: 'available',
            sessionId: 'sess-1',
            title: 'Midnight Drive',
            artist: 'Analog Synth',
            album: 'Night Run',
            sourceApp: 'Spotify',
            playback: 'playing',
            positionMs: 45_000,
            durationMs: 210_000,
            rate: 1,
            canPrevious: true,
            canPlay: true,
            canPause: true,
            canNext: false,
          }}
          anchoredAt={0}
          audioUnavailable={false}
          stereoLayout="stereo"
          commandError={null}
          onControl={() => {}}
        />,
      )
      expect(html).toContain(`data-style="${id}"`)
      expect(html).toContain('Midnight Drive')
      expect(html).toContain('Analog Synth · Night Run')
      expect(html).toContain('Spotify')
      expect(html).toContain('aria-label="Next track" disabled=""')
    }

    const unavailHtml = renderToStaticMarkup(
      <NowPlayingDashboard
        engine={engine}
        appearance={DEFAULT_APPEARANCE}
        active
        isLive
        connected={false}
        media={null}
        anchoredAt={0}
        audioUnavailable
        stereoLayout="unsupported"
        commandError={null}
        onControl={() => {}}
      />,
    )
    expect(unavailHtml).toContain('Connection lost')
    expect(unavailHtml).toContain('Audio output unavailable')
  })
})
