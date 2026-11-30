import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it } from 'vitest'
import { Player } from './Player'
import { StereoMeters } from './StereoMeters'
import { defaults, musicStyles, type MusicStyle } from './themes'
import {
  isValidSpectrumPayload,
  type MediaData,
  type StereoMeterData,
} from './transport/protocol'

const noop = () => {}

describe('Now Playing live Windows media and audio integration', () => {
  it('renders live Windows media across all five music styles with WASAPI loopback output label', () => {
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
            token: 'test-token-1234567890',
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
      expect(markup).toContain('PC audio output (WASAPI loopback)')
      if (style === 'analog') {
        expect(markup).not.toContain('Simulated stereo levels')
      }
    }
  })

  it('renders explicit stereo, mono and unavailable labels in live Analog Hi-Fi meters', () => {
    const stereoSample: StereoMeterData = {
      channelLayout: 'stereo',
      leftRmsDbfs: -12.4,
      rightRmsDbfs: -18.2,
      leftPeakDbfs: -6.0,
      rightPeakDbfs: -10.5,
      leftLevel: 0.79,
      rightLevel: 0.69,
      integrationWindowMs: 85,
      silenceFloorDbfs: -60,
    }

    const stereoHtml = renderToStaticMarkup(
      <StereoMeters
        active
        reduced
        audible={false}
        unavailable={false}
        liveStereoRef={{ current: stereoSample }}
        liveLayout="stereo"
      />,
    )
    expect(stereoHtml).toContain('PC output · L/R dBFS RMS')
    expect(stereoHtml).toContain('dBFS')
    expect(stereoHtml).not.toContain('Simulated stereo levels')

    const monoHtml = renderToStaticMarkup(
      <StereoMeters
        active
        reduced
        audible={false}
        unavailable={false}
        liveStereoRef={{
          current: { ...stereoSample, channelLayout: 'mono' },
        }}
        liveLayout="mono"
      />,
    )
    expect(monoHtml).toContain('PC output · Mono dBFS RMS')

    const unavailableHtml = renderToStaticMarkup(
      <StereoMeters
        active
        reduced
        audible={false}
        unavailable
        liveStereoRef={{ current: null }}
        liveLayout="unsupported"
      />,
    )
    expect(unavailableHtml).toContain('Audio output unavailable')
  })

  it('validates 24-band spectrum payloads and rejects malformed frames', () => {
    expect(
      isValidSpectrumPayload({
        state: 'active',
        bands: Array(24).fill(128),
      }),
    ).toBe(true)
    expect(
      isValidSpectrumPayload({
        state: 'silence',
        bands: Array(24).fill(0),
      }),
    ).toBe(true)
    expect(
      isValidSpectrumPayload({
        state: 'active',
        bands: Array(12).fill(50),
      }),
    ).toBe(false)
    expect(
      isValidSpectrumPayload({
        state: 'active',
        bands: [...Array(23).fill(0), 300],
      }),
    ).toBe(false)
    expect(
      isValidSpectrumPayload({
        state: 'invalid',
        bands: Array(24).fill(0),
      }),
    ).toBe(false)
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
          token: 'test-token-1234567890',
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
          token: 'test-token-1234567890',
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
          token: 'test-token-1234567890',
          media: null,
          anchoredAt: 0,
          onControl: noop,
        }}
      />,
    )
    expect(disconnectedHtml).toContain('DISCONNECTED')
    expect(disconnectedHtml).toContain('Connection lost')

    const errorHtml = renderToStaticMarkup(
      <Player
        appearance={defaults}
        active
        reduced
        scenario="normal"
        liveMedia={{
          connected: true,
          token: 'test-token-1234567890',
          media: {
            availability: 'available',
            sessionId: 'session-1',
            title: 'Song A',
            artist: 'Artist A',
            sourceApp: 'Spotify',
            playback: 'paused',
            positionMs: 10_000,
            durationMs: 180_000,
            rate: 0,
            canPrevious: true,
            canPlay: true,
            canPause: false,
            canNext: true,
          },
          anchoredAt: 0,
          commandError: 'Action "next" is not supported by this media player.',
          onControl: noop,
        }}
      />,
    )
    expect(errorHtml).toContain(
      'Action &quot;next&quot; is not supported by this media player.',
    )
    expect(errorHtml).toContain('PAUSED')
  })
})
