import { memo, useCallback, useEffect, useState } from 'react'
import { Disc3, Pause, Play, SkipBack, SkipForward } from 'lucide-react'
import { StereoMeters } from './StereoMeters'
import { musicStyles, themeTokens, type Appearance } from './themes'
import { Analyzer } from './Analyzer'
import type { SubscribeSpectrum } from './spectrum'
import { fixtureBands, tracks, type Scenario } from './transport/fixtures'
import type { MediaControlAction, MediaData } from './transport/protocol'

const formatTime = (seconds: number) =>
  Math.floor(seconds / 60) +
  ':' +
  String(Math.floor(seconds % 60)).padStart(2, '0')

export interface LiveMediaState {
  connected: boolean
  media: MediaData | null
  anchoredAt: number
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
  const [now, setNow] = useState(() => performance.now())

  const liveData = liveMedia?.media ?? null
  const livePlaying =
    isLive &&
    liveMedia.connected &&
    liveData?.availability === 'available' &&
    liveData.playback === 'playing'

  const track = tracks[index]
  const fixtureNoSession = scenario === 'noSession'
  const fixtureDisabled = fixtureNoSession || scenario === 'disconnected'

  useEffect(() => {
    const shouldTick = isLive
      ? active && livePlaying && liveData?.positionMs !== null
      : active && clock.playing && !fixtureNoSession
    if (!shouldTick) return
    setNow(performance.now())
    const timer = setInterval(() => setNow(performance.now()), 500)
    return () => clearInterval(timer)
  }, [
    isLive,
    active,
    livePlaying,
    liveData?.positionMs,
    clock.playing,
    fixtureNoSession,
  ])

  const subscribe = useCallback<SubscribeSpectrum>(
    (receive) => {
      // Phase 6 will implement real WASAPI audio FFT; never show simulated spectrum in live mode.
      if (isLive) {
        receive({
          state: 'unavailable',
          bands: Array(24).fill(0),
        })
        return () => {}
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
    setNow(at)
    setClock({ ...clock, base: 0, at })
  }

  function toggle() {
    if (isLive) {
      liveMedia.onControl(livePlaying ? 'pause' : 'play')
      return
    }
    const at = performance.now()
    const base = clock.base + (clock.playing ? (at - clock.at) / 1000 : 0)
    setNow(at)
    setClock({ playing: !clock.playing, base: base % track.duration, at })
  }

  // Compute display fields for either live GSMTC or fixture mode.
  let sourceLabel: string
  let statusBadge: string
  let titleText: string
  let subtitleText: string | null
  let progressValue: number | undefined
  let progressMax: number
  let posText: string
  let durText: string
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

    const durSec =
      available && liveData?.durationMs != null && liveData.durationMs > 0
        ? liveData.durationMs / 1000
        : null
    let posSec: number | null = null
    if (available && liveData?.positionMs != null && liveData.positionMs >= 0) {
      const rate =
        liveData.rate != null && Number.isFinite(liveData.rate) && liveData.rate > 0
          ? liveData.rate
          : 1
      const elapsedSec = livePlaying
        ? Math.max(0, (now - liveMedia.anchoredAt) / 1000) * rate
        : 0
      posSec = liveData.positionMs / 1000 + elapsedSec
      if (durSec !== null) posSec = Math.min(durSec, Math.max(0, posSec))
    }

    progressValue = durSec !== null && posSec !== null ? posSec : undefined
    progressMax = durSec ?? 100
    posText = posSec !== null ? formatTime(posSec) : '—'
    durText = durSec !== null ? formatTime(durSec) : '—'

    canPrev = Boolean(available && liveData?.canPrevious)
    canNext = Boolean(available && liveData?.canNext)
    canPlayPause = Boolean(
      available && (livePlaying ? liveData?.canPause : liveData?.canPlay),
    )
  } else {
    const position =
      (clock.base + (clock.playing ? Math.max(0, now - clock.at) / 1000 : 0)) %
      track.duration
    isPlayingState = clock.playing
    sourceLabel = 'Demo player'
    statusBadge = fixtureNoSession
      ? 'NO SESSION'
      : clock.playing
        ? 'PLAYING'
        : 'PAUSED'
    titleText = fixtureNoSession ? 'No media session' : track.title
    subtitleText = fixtureNoSession ? null : track.artist
    progressValue = fixtureNoSession ? 0 : position
    progressMax = track.duration
    posText = fixtureNoSession ? '—' : formatTime(position)
    durText = fixtureNoSession ? '—' : formatTime(track.duration)
    canPrev = !fixtureDisabled
    canPlayPause = !fixtureDisabled
    canNext = !fixtureDisabled
  }

  return (
    <div
      className="media-grid"
      data-style={appearance.music}
      style={themeTokens(musicStyles[appearance.music], appearance.glow)}
    >
      {appearance.music === 'analog' ? (
        <StereoMeters
          active={active}
          reduced={reduced}
          audible={!isLive && (clock.playing || fixtureNoSession)}
          unavailable={
            isLive || scenario === 'noAudio' || scenario === 'disconnected'
          }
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
        <progress
          value={progressValue}
          max={progressMax}
          aria-label="Playback position"
        />
        <div className="times">
          <span>{posText}</span>
          <span>{durText}</span>
        </div>
      </article>
      <div className="receiver-rail">
        <div className="output">
          <i />
          {isLive ? 'Audio visualizer pending Phase 6' : 'PC audio output'}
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
