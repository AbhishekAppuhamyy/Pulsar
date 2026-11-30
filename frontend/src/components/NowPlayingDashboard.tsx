import { observeCanvases } from '../renderers/canvasSize'
import { memo, useEffect, useRef, useState } from 'react'
import { AudioLines, Disc3, Pause, Play, SkipBack, SkipForward } from 'lucide-react'
import type { AnimationEngine } from '../engine/animationEngine'
import { SpectrumRenderer } from '../renderers/spectrumRenderer'
import { StereoVuRenderer } from '../renderers/stereoVuRenderer'
import { MUSIC_THEMES, type AppearancePrefs } from '../state/appearance'
import type { MediaControlAction, MediaData } from '../transport/protocol'

function fmtTime(seconds: number): string {
  const s = Math.max(0, Math.floor(seconds))
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`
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
    const id = window.setInterval(() => setNow(performance.now()), 500)
    return () => clearInterval(id)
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

  const pct =
    durationSec !== null && durationSec > 0 && posSec !== null
      ? Math.max(0, Math.min(100, (posSec / durationSec) * 100))
      : 0

  return (
    <div className="timeline-block">
      <div
        className="timeline-track"
        role="progressbar"
        aria-label="Playback position"
        aria-valuemin={0}
        aria-valuemax={durationSec ?? 100}
        aria-valuenow={posSec !== null ? Math.round(posSec) : 0}
      >
        <div className="timeline-fill" style={{ width: `${pct.toFixed(2)}%` }} />
      </div>
      <div className="timeline-times">
        <span>{posSec !== null ? fmtTime(posSec) : '—'}</span>
        <span>
          {!disabled && durationSec !== null ? fmtTime(durationSec) : '—'}
        </span>
      </div>
    </div>
  )
})

export interface NowPlayingProps {
  engine: AnimationEngine
  appearance: AppearancePrefs
  active: boolean
  isLive: boolean
  connected: boolean
  media: MediaData | null
  anchoredAt: number
  audioUnavailable: boolean
  stereoLayout: 'stereo' | 'mono' | 'unsupported'
  commandError: string | null
  onControl: (action: MediaControlAction) => void
  fixtureTitle?: string
  fixtureArtist?: string | null
  fixturePlaying?: boolean
  fixtureNoSession?: boolean
  fixtureBaseSec?: number
  fixtureAnchoredAt?: number
  fixtureDurationSec?: number
}

export const NowPlayingDashboard = memo(function NowPlayingDashboard(
  props: NowPlayingProps,
) {
  const {
    engine,
    appearance,
    active,
    isLive,
    connected,
    media,
    anchoredAt,
    audioUnavailable,
    stereoLayout,
    commandError,
    onControl,
  } = props

  const canvasRef = useRef<HTMLCanvasElement>(null)
  const spectrumRendererRef = useRef<SpectrumRenderer | null>(null)
  const vuRendererRef = useRef<StereoVuRenderer | null>(null)
  const appearanceRef = useRef(appearance)
  appearanceRef.current = appearance

  // Subscribe to the central animation engine for continuous display-refresh-rate rendering.
  useEffect(() => {
    if (!spectrumRendererRef.current)
      spectrumRendererRef.current = new SpectrumRenderer()
    if (!vuRendererRef.current) vuRendererRef.current = new StereoVuRenderer()

    const drawFrame = () => {
      const el = canvasRef.current
      if (!el) return
      const { music, mode } = appearanceRef.current
      if (music === 'analog') {
        vuRendererRef.current?.render(
          el,
          engine.stereo.levels[0],
          engine.stereo.levels[1],
        )
      } else {
        spectrumRendererRef.current?.render(el, {
          theme: music,
          mode,
          levels: engine.spectrum.levels,
          peaks: engine.spectrum.peaks,
        })
      }
    }

    drawFrame()
    const stopObserving = observeCanvases([canvasRef.current], drawFrame)
    const unsubscribe = engine.subscribe('music', drawFrame)
    return () => {
      stopObserving()
      unsubscribe()
    }
  }, [engine])

  // Immediately repaint when switching between music themes.
  useEffect(() => {
    const el = canvasRef.current
    if (!el) return
    if (appearance.music === 'analog') {
      vuRendererRef.current?.render(
        el,
        engine.stereo.levels[0],
        engine.stereo.levels[1],
      )
    } else {
      spectrumRendererRef.current?.render(el, {
        theme: appearance.music,
        mode: appearance.mode,
        levels: engine.spectrum.levels,
        peaks: engine.spectrum.peaks,
      })
    }
  }, [engine, appearance.music, appearance.mode])

  const isAnalog = appearance.music === 'analog'
  const meta = MUSIC_THEMES[appearance.music]

  let sourceLabel: string
  let statusBadge: string
  let titleText: string
  let subtitleText: string | null
  let isPlayingState: boolean
  let canPrev: boolean
  let canPlayPause: boolean
  let canNext: boolean
  let timelineDisabled: boolean
  let timelineBaseSec: number | null
  let timelineAnchoredAt: number
  let timelineDurationSec: number | null
  let timelineRate: number

  if (isLive) {
    const available = connected && media?.availability === 'available'
    isPlayingState = Boolean(available && media?.playback === 'playing')
    sourceLabel =
      available && media?.sourceApp ? media.sourceApp : 'Windows media'
    if (!connected) {
      statusBadge = 'DISCONNECTED'
      titleText = 'Connection lost'
      subtitleText = 'Waiting for live host'
    } else if (!media || media.availability === 'unavailable') {
      statusBadge = 'UNAVAILABLE'
      titleText = 'Media unavailable'
      subtitleText = 'Windows media session unavailable'
    } else if (media.availability === 'noSession') {
      statusBadge = 'NO SESSION'
      titleText = 'No media session'
      subtitleText = 'Start playback in Spotify, a browser, or a player'
    } else {
      statusBadge = media.playback.toUpperCase()
      titleText = media.title ?? 'Untitled track'
      const parts = [media.artist, media.album].filter(
        (v): v is string => Boolean(v && v.trim()),
      )
      subtitleText = parts.length > 0 ? parts.join(' · ') : null
    }

    timelineDisabled = !available
    timelineDurationSec =
      available && media?.durationMs != null && media.durationMs > 0
        ? media.durationMs / 1000
        : null
    timelineBaseSec =
      available && media?.positionMs != null && media.positionMs >= 0
        ? media.positionMs / 1000
        : null
    timelineAnchoredAt = anchoredAt
    timelineRate =
      media?.rate != null && Number.isFinite(media.rate) && media.rate > 0
        ? media.rate
        : 1

    canPrev = Boolean(available && media?.canPrevious)
    canNext = Boolean(available && media?.canNext)
    canPlayPause = Boolean(
      available && (isPlayingState ? media?.canPause : media?.canPlay),
    )
  } else {
    const noSession = Boolean(props.fixtureNoSession)
    const disabled = noSession || !connected
    isPlayingState = Boolean(props.fixturePlaying && !disabled)
    sourceLabel = 'Demo player'
    statusBadge = !connected
      ? 'DISCONNECTED'
      : noSession
        ? 'NO SESSION'
        : isPlayingState
          ? 'PLAYING'
          : 'PAUSED'
    titleText = noSession ? 'No media session' : (props.fixtureTitle ?? 'Midnight Frequency')
    subtitleText = noSession ? null : (props.fixtureArtist ?? 'Signal Archive')
    timelineDisabled = noSession
    timelineBaseSec = props.fixtureBaseSec ?? 42
    timelineAnchoredAt = props.fixtureAnchoredAt ?? anchoredAt
    timelineDurationSec = props.fixtureDurationSec ?? 248
    timelineRate = 1
    canPrev = !disabled
    canPlayPause = !disabled
    canNext = !disabled
  }

  return (
    <section
      className="cluster music-cluster"
      data-style={appearance.music}
      style={
        {
          '--m-accent': meta.accent,
          '--m-highlight': meta.highlight,
          '--m-bg': meta.bg,
          '--m-surface': meta.surface,
          '--m-ink': meta.ink,
        } as React.CSSProperties
      }
      aria-label="Now Playing deck"
    >
      <article className="spectrum-panel">
        <div className="panel-head">
          <span className="pod-title">
            <AudioLines />
            {isAnalog ? 'STEREO VU METER' : 'SPECTRUM ANALYZER'}
          </span>
          <span className="band-badge">
            {isAnalog
              ? isLive
                ? stereoLayout === 'mono'
                  ? 'MONO dBFS'
                  : 'L / R dBFS'
                : 'L / R VU'
              : '24 BANDS'}
          </span>
        </div>

        <div className="spectrum-well">
          <canvas
            ref={canvasRef}
            role="img"
            aria-label={
              isAnalog
                ? 'Independent left and right analog stereo level meters'
                : '24-band audio spectrum analyzer with smooth attack, release, and peak hold'
            }
          />
          {(audioUnavailable || (isAnalog && stereoLayout === 'unsupported')) && (
            <div className="audio-overlay" role="status">
              {isAnalog && !audioUnavailable ? 'Stereo measurement unavailable' : 'Audio output unavailable'}
            </div>
          )}
        </div>

        {!isAnalog && (
          <div className="freq-axis" aria-hidden="true">
            <span>30 Hz</span>
            <span>100</span>
            <span>400</span>
            <span>1.4k</span>
            <span>5k</span>
            <span>18 kHz</span>
          </div>
        )}
      </article>

      <article className="deck-panel">
        <div className="panel-head">
          <span className="pod-title">
            <Disc3 />
            {sourceLabel}
          </span>
          <span className="status-chip">{statusBadge}</span>
        </div>

        <div className="track-meta" aria-live="polite">
          <h2 className="track-title">{titleText}</h2>
          {subtitleText && <p className="track-sub">{subtitleText}</p>}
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

        <div className="transport-rail">
          <div className="transport-status">
            <i className={audioUnavailable ? 'dot off' : 'dot'} />
            <span>
              {commandError
                ? commandError
                : isLive
                  ? 'WASAPI loopback output'
                  : 'Simulated audio output'}
            </span>
          </div>
          <div className="transport-buttons">
            <button
              type="button"
              aria-label="Previous track"
              disabled={!canPrev}
              onClick={() => onControl('previous')}
            >
              <SkipBack />
              <span>Prev</span>
            </button>
            <button
              type="button"
              className="primary"
              aria-label={isPlayingState ? 'Pause' : 'Play'}
              disabled={!canPlayPause}
              onClick={() => onControl(isPlayingState ? 'pause' : 'play')}
            >
              {isPlayingState ? <Pause /> : <Play />}
              <span>{isPlayingState ? 'Pause' : 'Play'}</span>
            </button>
            <button
              type="button"
              aria-label="Next track"
              disabled={!canNext}
              onClick={() => onControl('next')}
            >
              <SkipForward />
              <span>Next</span>
            </button>
          </div>
        </div>
      </article>
    </section>
  )
})
