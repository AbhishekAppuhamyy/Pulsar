import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it } from 'vitest'
import { Player } from './Player'
import { defaults, musicStyles, type MusicStyle } from './themes'
import type { MediaData } from './transport/protocol'

const noop = () => {}

describe('Now Playing live Windows media integration', () => {
  it('renders live Windows media across all five music styles without simulated stereo', () => {
    const liveTrack: MediaData = {
      availability: 'available',
      sessionId: 'session-1',
      title: 'Starlight Drive',
      artist: 'Neon Horizon',
      album: 'Night Telemetry',
      sourceApp: 'Spotify',
      playback: 'playing',
      positionMs: 65_000,
      durationMs: 210_000,
      rate: 1,
      canPrevious: true,
      canPlay: false,
      canPause: true,
      canNext: true,
    }

    for (const style of Object.keys(musicStyles) as MusicStyle[]) {
      const markup = renderToStaticMarkup(
        <Player
          appearance={{ ...defaults, music: style }}
          active
          reduced
          scenario="normal"
          liveMedia={{
            connected: true,
            media: liveTrack,
            anchoredAt: 0,
            onControl: noop,
          }}
        />,
      )
      expect(markup).toContain(`data-style="${style}"`)
      expect(markup).toContain('Spotify')
      expect(markup).toContain('Starlight Drive')
      expect(markup).toContain('Neon Horizon · Night Telemetry')
      expect(markup).toContain('PLAYING')
      expect(markup).toContain('Audio visualizer pending Phase 6')
      if (style === 'analog') {
        expect(markup).toContain('Audio output unavailable')
        expect(markup).not.toContain('Simulated stereo levels')
      }
    }
  })

  it('handles no session, missing metadata, unknown duration, unsupported commands and disconnection', () => {
    const noSessionHtml = renderToStaticMarkup(
      <Player
        appearance={defaults}
        active
        reduced
        scenario="normal"
        liveMedia={{
          connected: true,
          media: {
            availability: 'noSession',
            sessionId: null,
            title: null,
            artist: null,
            sourceApp: null,
            playback: 'unknown',
            positionMs: null,
            durationMs: null,
            rate: null,
            canPrevious: false,
            canPlay: false,
            canPause: false,
            canNext: false,
          },
          anchoredAt: 0,
          onControl: noop,
        }}
      />,
    )
    expect(noSessionHtml).toContain('NO SESSION')
    expect(noSessionHtml).toContain('No media session')

    const partialHtml = renderToStaticMarkup(
      <Player
        appearance={defaults}
        active
        reduced
        scenario="normal"
        liveMedia={{
          connected: true,
          media: {
            availability: 'available',
            sessionId: 'browser-tab',
            title: null,
            artist: null,
            sourceApp: 'Microsoft Edge',
            playback: 'paused',
            positionMs: null,
            durationMs: null,
            rate: 0,
            canPrevious: false,
            canPlay: true,
            canPause: false,
            canNext: false,
          },
          anchoredAt: 0,
          onControl: noop,
        }}
      />,
    )
    expect(partialHtml).toContain('Microsoft Edge')
    expect(partialHtml).toContain('PAUSED')
    expect(partialHtml).toContain('Untitled track')
    expect(partialHtml).toContain('Metadata unavailable')
    expect(partialHtml).toContain('<span>—</span><span>—</span>')

    const disconnectedHtml = renderToStaticMarkup(
      <Player
        appearance={defaults}
        active
        reduced
        scenario="normal"
        liveMedia={{
          connected: false,
          media: null,
          anchoredAt: 0,
          onControl: noop,
        }}
      />,
    )
    expect(disconnectedHtml).toContain('DISCONNECTED')
    expect(disconnectedHtml).toContain('Connection lost')
  })
})
