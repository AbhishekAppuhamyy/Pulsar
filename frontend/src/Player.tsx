import { memo, useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { Disc3, Pause, Play, SkipBack, SkipForward } from 'lucide-react'
import { StereoMeters } from './StereoMeters'
import { musicStyles, themeTokens, type Appearance } from './themes'
import { Analyzer } from './Analyzer'
import type { SpectrumFrame, SubscribeSpectrum } from './spectrum'
import { fixtureBands, tracks, type Scenario } from './transport/fixtures'
import {
  isValidSpectrumPayload,
  PREVIEW_TOKEN_HEADER,
  type LiveSpectrumPayload,
  type MediaControlAction,
  type MediaData,
  type StereoMeterData,
  type StreamEnvelope,
} from './transport/protocol'

const formatTime = (seconds: number) =>
  Math.floor(seconds / 60) +
  ':' +
  String(Math.floor(seconds % 60)).padStart(2, '0')

const UNAVAILABLE_FRAME: SpectrumFrame = {
  state: 'unavailable',
  bands: Array(24).fill(0),
}

export interface LiveMediaState {
  connected: boolean
  token: string | null
  media: MediaData | null
  anchoredAt: number
  commandError?: string | null
  onControl: (action: MediaControlAction) => void
}

function formatLiveStatus(connected: boolean, media: MediaData | null): string {
  if (!connected) return 'DISCONNECTED'
  if (!media || media.availability === 'unavailable') return 'UNAVAILABLE'
  if (media.availability === 'noSession') return 'NO SESSION'
  switch (media.playback) {
    case 'playing':
      return 'PLAYING'
    case 'paused':
      return 'PAUSED'
    case 'stopped':
      return 'STOPPED'
    default:
      return 'UNKNOWN'
  }
}

const PlaybackTimeline = memo(function PlaybackTimeline({
  active,
  playing,
  disabled,
  baseSec,
  anchoredAt,
  durationSec,
  rate,
  wrap,
}: {
  active: boolean
  playing: boolean
  disabled: boolean
  baseSec: number | null
  anchoredAt: number
  durationSec: number | null
  rate: number
  wrap: boolean
}) {
  const [now, setNow] = useState(() => performance.now())

  useEffect(() => {
    if (!active || !playing || disabled || baseSec === null) return
    setNow(performance.now())
    const timer = setInterval(() => setNow(performance.now()), 500)
    return () => clearInterval(timer)
  }, [active, playing, disabled, baseSec])

  let posSec: number | null = null
  if (!disabled && baseSec !== null) {
    const elapsed = playing ? Math.max(0, (now - anchoredAt) / 1000) * rate : 0
    const raw = baseSec + elapsed
    if (durationSec !== null && durationSec > 0) {
      posSec = wrap ? raw % durationSec : Math.min(durationSec, Math.max(0, raw))
    } else {
      posSec = Math.max(0, raw)
    }
  }

  const progressValue = disabled
    ? wrap
      ? 0
      : undefined
    : durationSec !== null && posSec !== null
      ? posSec
      : undefined
  const progressMax = durationSec ?? 100
  const posText = posSec !== null ? formatTime(posSec) : '—'
  const durText =
    !disabled && durationSec !== null ? formatTime(durationSec) : '—'

  return (
    <>
      <progress
        value={progressValue}
        max={progressMax}
        aria-label="Playback position"
      />
      <div className="times">
        <span>{posText}</span>
        <span>{durText}</span>
      </div>
    </>
  )
})

export const Player = memo(function Player({
  appearance,
  active,
  reduced,
  scenario,
  liveMedia,
}: {
  appearance: Appearance
  active: boolean
  reduced: boolean
  scenario: Scenario
  liveMedia?: LiveMediaState
}) {
  const isLive = liveMedia !== undefined
  const [index, setIndex] = useState(0)
  const [clock, setClock] = useState(() => ({
    playing: true,
    base: 42,
    at: performance.now(),
  }))

  // Live audio stream state (kept in refs so 25 Hz frames never trigger React re-renders).
  const spectrumListenerRef = useRef<((frame: SpectrumFrame) => void) | null>(
    null,
  )
  const latestLiveFrameRef = useRef<SpectrumFrame>(UNAVAILABLE_FRAME)
  const liveStereoRef = useRef<StereoMeterData | null>(null)
  const [liveAudioUnavailable, setLiveAudioUnavailable] = useState(true)
  const [liveStereoLayout, setLiveStereoLayout] = useState<
    'stereo' | 'mono' | 'unsupported'
  >('unsupported')

  const liveData = liveMedia?.media ?? null
  const liveConnected = liveMedia?.connected ?? false
  const liveToken = liveMedia?.token ?? null
  const livePlaying =
    isLive &&
    liveConnected &&
    liveData?.availability === 'available' &&
    liveData.playback === 'playing'

  const track = tracks[index]
  const fixtureNoSession = scenario === 'noSession'
  const fixtureDisabled = fixtureNoSession || scenario === 'disconnected'
  const themeStyle = useMemo(
    () => themeTokens(musicStyles[appearance.music], appearance.glow),
    [appearance.music, appearance.glow],
  )

  // Single persistent 25 Hz WASAPI SSE stream for live mode while Now Playing is visible.
  // Independent of appearance.music so theme switching never restarts capture.
  useEffect(() => {
    if (!isLive || !active || !liveToken || !liveConnected) {
      latestLiveFrameRef.current = UNAVAILABLE_FRAME
      liveStereoRef.current = null
      spectrumListenerRef.current?.(UNAVAILABLE_FRAME)
      setLiveAudioUnavailable(true)
      setLiveStereoLayout('unsupported')
      return
    }

    const controller = new AbortController()
    let cancelled = false

    async function streamAudio() {
      try {
        const response = await fetch('/api/diagnostic/audio', {
          cache: 'no-store',
          headers: { [PREVIEW_TOKEN_HEADER]: liveToken! },
          signal: controller.signal,
        })
        if (!response.ok || !response.body) {
          throw new Error(`HTTP ${response.status}`)
        }

        const reader = response.body.getReader()
        const decoder = new TextDecoder()
        let buffer = ''

        while (!cancelled) {
          const { value, done } = await reader.read()
          if (done) break
          buffer += decoder.decode(value, { stream: true })

          let boundary = buffer.indexOf('\n\n')
          while (boundary >= 0) {
            const chunk = buffer.slice(0, boundary)
            buffer = buffer.slice(boundary + 2)
            boundary = buffer.indexOf('\n\n')

            for (const line of chunk.split('\n')) {
              if (!line.startsWith('data: ')) continue
              try {
                const envelope = JSON.parse(
                  line.slice(6),
                ) as StreamEnvelope<LiveSpectrumPayload>
                if (!isValidSpectrumPayload(envelope?.data)) continue

                const data = envelope.data
                const frame: SpectrumFrame = {
                  state: data.state,
                  bands: data.bands,
                }
                latestLiveFrameRef.current = frame
                liveStereoRef.current = data.stereo ?? null
                spectrumListenerRef.current?.(frame)

                const isUnavail = data.state === 'unavailable'
                setLiveAudioUnavailable((prev) =>
                  prev === isUnavail ? prev : isUnavail,
                )
                const layout = data.stereo?.channelLayout ?? 'unsupported'
                setLiveStereoLayout((prev) => (prev === layout ? prev : layout))
              } catch {
                /* Ignore malformed SSE chunk. */
              }
            }
          }
        }
      } catch {
        if (!cancelled) {
          latestLiveFrameRef.current = UNAVAILABLE_FRAME
          liveStereoRef.current = null
          spectrumListenerRef.current?.(UNAVAILABLE_FRAME)
          setLiveAudioUnavailable(true)
          setLiveStereoLayout('unsupported')
        }
      }
    }

    void streamAudio()
    return () => {
      cancelled = true
      controller.abort()
    }
  }, [isLive, active, liveToken, liveConnected])

  const subscribe = useCallback<SubscribeSpectrum>(
    (receive) => {
      if (isLive) {
        spectrumListenerRef.current = receive
        receive(latestLiveFrameRef.current)
        return () => {
          if (spectrumListenerRef.current === receive) {
            spectrumListenerRef.current = null
          }
        }
      }

      const unavailable = scenario === 'noAudio' || scenario === 'disconnected'
      if (unavailable || (!clock.playing && !fixtureNoSession)) {
        receive({
          state: unavailable ? 'unavailable' : 'silence',
          bands: Array(24).fill(0),
        })
        return () => {}
      }
      const send = () =>
        receive({
          state: 'active',
          bands: fixtureBands(Math.floor(performance.now() / 40) + index * 50),
        })
      send()
      const timer = setInterval(send, 40)
      return () => clearInterval(timer)
    },
    [isLive, clock.playing, index, scenario, fixtureNoSession],
  )

  function skip(delta: number) {
    if (isLive) {
      liveMedia.onControl(delta < 0 ? 'previous' : 'next')
      return
    }
    const at = performance.now()
    setIndex((index + delta + tracks.length) % tracks.length)
    setClock({ ...clock, base: 0, at })
  }

  function toggle() {
    if (isLive) {
      liveMedia.onControl(livePlaying ? 'pause' : 'play')
      return
    }
    const at = performance.now()
    const base = clock.base + (clock.playing ? (at - clock.at) / 1000 : 0)
    setClock({ playing: !clock.playing, base: base % track.duration, at })
  }

  // Compute display fields for either live GSMTC or fixture mode.
  let sourceLabel: string
  let statusBadge: string
  let titleText: string
  let subtitleText: string | null
  let timelineDisabled: boolean
  let timelineBaseSec: number | null
  let timelineAnchoredAt: number
  let timelineDurationSec: number | null
  let timelineRate: number
  let isPlayingState: boolean
  let canPrev: boolean
  let canPlayPause: boolean
  let canNext: boolean

  if (isLive) {
    const connected = liveMedia.connected
    const available = connected && liveData?.availability === 'available'
    isPlayingState = livePlaying
    sourceLabel =
      available && liveData?.sourceApp ? liveData.sourceApp : 'Windows media'
    statusBadge = formatLiveStatus(connected, liveData)

    if (!connected) {
      titleText = 'Connection lost'
      subtitleText = 'Waiting for live telemetry host'
    } else if (!liveData || liveData.availability === 'unavailable') {
      titleText = 'Media unavailable'
      subtitleText = 'Windows media session provider unavailable'
    } else if (liveData.availability === 'noSession') {
      titleText = 'No media session'
      subtitleText = 'Start playback in Spotify, a browser, or a media player'
    } else {
      titleText = liveData.title ?? 'Untitled track'
      const parts = [liveData.artist, liveData.album].filter(
        (v): v is string => Boolean(v && v.trim()),
      )
      subtitleText = parts.length > 0 ? parts.join(' · ') : 'Metadata unavailable'
    }

    timelineDisabled = !available
    timelineDurationSec =
      available && liveData?.durationMs != null && liveData.durationMs > 0
        ? liveData.durationMs / 1000
        : null
    timelineBaseSec =
      available && liveData?.positionMs != null && liveData.positionMs >= 0
        ? liveData.positionMs / 1000
        : null
    timelineAnchoredAt = liveMedia.anchoredAt
    timelineRate =
      liveData?.rate != null && Number.isFinite(liveData.rate) && liveData.rate > 0
        ? liveData.rate
        : 1

    canPrev = Boolean(available && liveData?.canPrevious)
    canNext = Boolean(available && liveData?.canNext)
    canPlayPause = Boolean(
      available && (livePlaying ? liveData?.canPause : liveData?.canPlay),
    )
  } else {
    isPlayingState = clock.playing
    sourceLabel = 'Demo player'
    statusBadge = fixtureNoSession
      ? 'NO SESSION'
      : clock.playing
        ? 'PLAYING'
        : 'PAUSED'
    titleText = fixtureNoSession ? 'No media session' : track.title
    subtitleText = fixtureNoSession ? null : track.artist
    timelineDisabled = fixtureNoSession
    timelineBaseSec = clock.base
    timelineAnchoredAt = clock.at
    timelineDurationSec = track.duration
    timelineRate = 1
    canPrev = !fixtureDisabled
    canPlayPause = !fixtureDisabled
    canNext = !fixtureDisabled
  }

  return (
    <div
      className="media-grid"
      data-style={appearance.music}
      style={themeStyle}
    >
      {appearance.music === 'analog' ? (
        <StereoMeters
          active={active}
          reduced={reduced}
          audible={!isLive && (clock.playing || fixtureNoSession)}
          unavailable={
            isLive
              ? !liveConnected || liveAudioUnavailable
              : scenario === 'noAudio' || scenario === 'disconnected'
          }
          liveStereoRef={isLive ? liveStereoRef : undefined}
          liveLayout={isLive ? liveStereoLayout : undefined}
        />
      ) : (
        <Analyzer
          active={active}
          subscribe={subscribe}
          reduced={reduced}
          style={appearance.music}
          mode={appearance.mode}
        />
      )}
      <article className="player instrument">
        <div className="scope-title">
          <span className="source">
            <Disc3 />
            {sourceLabel}
          </span>
          <small>{statusBadge}</small>
        </div>
        <div className="metadata" aria-live="polite">
          <h2>{titleText}</h2>
          {subtitleText && <p>{subtitleText}</p>}
        </div>
        <PlaybackTimeline
          active={active}
          playing={isPlayingState}
          disabled={timelineDisabled}
          baseSec={timelineBaseSec}
          anchoredAt={timelineAnchoredAt}
          durationSec={timelineDurationSec}
          rate={timelineRate}
          wrap={!isLive}
        />
      </article>
      <div className="receiver-rail">
        <div className="output">
          <i />
          {isLive && liveMedia.commandError ? (
            <span role="status">{liveMedia.commandError}</span>
          ) : isLive ? (
            'PC audio output (WASAPI loopback)'
          ) : (
            'PC audio output'
          )}
        </div>
        <div className="controls">
          <button
            aria-label="Previous track"
            disabled={!canPrev}
            onClick={() => skip(-1)}
          >
            <SkipBack />
            <span>Prev</span>
          </button>
          <button
            className="play"
            aria-label={isPlayingState ? 'Pause' : 'Play'}
            disabled={!canPlayPause}
            onClick={toggle}
          >
            {isPlayingState ? <Pause /> : <Play />}
            <span>{isPlayingState ? 'Pause' : 'Play'}</span>
          </button>
          <button
            aria-label="Next track"
            disabled={!canNext}
            onClick={() => skip(1)}
          >
            <SkipForward />
            <span>Next</span>
          </button>
        </div>
      </div>
    </div>
  )
})
