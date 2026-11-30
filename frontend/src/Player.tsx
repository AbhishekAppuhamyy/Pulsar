import { memo, useCallback, useEffect, useState } from 'react'
import { Disc3, Pause, Play, SkipBack, SkipForward } from 'lucide-react'
import { StereoMeters } from './StereoMeters'
import { musicStyles, themeTokens, type Appearance } from './themes'
import { Analyzer } from './Analyzer'
import type { SubscribeSpectrum } from './spectrum'
import { fixtureBands, tracks, type Scenario } from './transport/fixtures'

const formatTime = (n: number) =>
  Math.floor(n / 60) + ':' + String(Math.floor(n % 60)).padStart(2, '0')

export const Player = memo(function Player({
  appearance,
  active,
  reduced,
  scenario,
}: {
  appearance: Appearance
  active: boolean
  reduced: boolean
  scenario: Scenario
}) {
  const [index, setIndex] = useState(0)
  const [clock, setClock] = useState(() => ({
    playing: true,
    base: 42,
    at: performance.now(),
  }))
  const [now, setNow] = useState(() => performance.now())
  const track = tracks[index]
  const noSession = scenario === 'noSession'
  const disabled = noSession || scenario === 'disconnected'
  const position =
    (clock.base + (clock.playing ? Math.max(0, now - clock.at) / 1000 : 0)) %
    track.duration
  useEffect(() => {
    if (!active || !clock.playing || noSession) return
    setNow(performance.now())
    const timer = setInterval(() => setNow(performance.now()), 500)
    return () => clearInterval(timer)
  }, [active, clock.playing, noSession])
  const subscribe = useCallback<SubscribeSpectrum>(
    (receive) => {
      const unavailable = scenario === 'noAudio' || scenario === 'disconnected'
      if (unavailable || (!clock.playing && !noSession)) {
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
    [clock.playing, index, scenario, noSession],
  )
  function skip(delta: number) {
    const at = performance.now()
    setIndex((index + delta + tracks.length) % tracks.length)
    setNow(at)
    setClock({ ...clock, base: 0, at })
  }
  function toggle() {
    const at = performance.now()
    const base = clock.base + (clock.playing ? (at - clock.at) / 1000 : 0)
    setNow(at)
    setClock({ playing: !clock.playing, base: base % track.duration, at })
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
          audible={clock.playing || noSession}
          unavailable={scenario === 'noAudio' || scenario === 'disconnected'}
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
            Demo player
          </span>
          <small>
            {noSession ? 'NO SESSION' : clock.playing ? 'PLAYING' : 'PAUSED'}
          </small>
        </div>
        <div className="metadata" aria-live="polite">
          <h2>{noSession ? 'No media session' : track.title}</h2>
          {!noSession && <p>{track.artist}</p>}
        </div>
        <progress
          value={noSession ? 0 : position}
          max={track.duration}
          aria-label="Playback position"
        />
        <div className="times">
          <span>{noSession ? '—' : formatTime(position)}</span>
          <span>{noSession ? '—' : formatTime(track.duration)}</span>
        </div>
      </article>
      <div className="receiver-rail">
        <div className="output">
          <i />
          PC audio output
        </div>
        <div className="controls">
          <button
            aria-label="Previous track"
            disabled={disabled}
            onClick={() => skip(-1)}
          >
            <SkipBack />
            <span>Prev</span>
          </button>
          <button
            className="play"
            aria-label={clock.playing ? 'Pause' : 'Play'}
            disabled={disabled}
            onClick={toggle}
          >
            {clock.playing ? <Pause /> : <Play />}
            <span>{clock.playing ? 'Pause' : 'Play'}</span>
          </button>
          <button
            aria-label="Next track"
            disabled={disabled}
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
