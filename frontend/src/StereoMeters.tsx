import { memo, useEffect, useRef, type RefObject } from 'react'
import type { StereoMeterData } from './transport/protocol'

// Independent scripted fixture envelopes; neither channel consumes spectrum bands.
function fixtureStereo(seconds: number) {
  return [
    0.48 + 0.24 * Math.sin(seconds * 2.7) + 0.19 * Math.sin(seconds * 5.1),
    0.5 + 0.19 * Math.sin(seconds * 2.1 + 1) + 0.23 * Math.cos(seconds * 3.7),
  ]
}

// Independent analog VU meter attack/release time constants (ms).
const VU_ATTACK_MS = 70
const VU_RELEASE_MS = 300
const VU_SETTLE_EPSILON = 0.0005

export const StereoMeters = memo(function StereoMeters({
  active,
  reduced,
  audible,
  unavailable,
  liveStereoRef,
  liveLayout,
}: {
  active: boolean
  reduced: boolean
  audible: boolean
  unavailable: boolean
  liveStereoRef?: RefObject<StereoMeterData | null>
  liveLayout?: 'stereo' | 'mono' | 'unsupported'
}) {
  const isLive = liveStereoRef !== undefined
  const needles = useRef<(SVGLineElement | null)[]>([])
  const levels = useRef(new Float32Array(2))
  const audibleRef = useRef(audible)
  const unavailableRef = useRef(unavailable)
  audibleRef.current = audible
  unavailableRef.current = unavailable

  useEffect(() => {
    if (!active) return
    let frame = 0
    let timer = 0
    let last = performance.now()

    function draw(now: number) {
      const isUnavail = unavailableRef.current
      let t0 = 0
      let t1 = 0
      if (!isUnavail) {
        if (isLive) {
          const s = liveStereoRef.current
          if (s && s.channelLayout !== 'unsupported') {
            t0 = Math.max(0, Math.min(1, s.leftLevel))
            t1 = Math.max(0, Math.min(1, s.rightLevel))
          }
        } else if (audibleRef.current) {
          const pair = fixtureStereo(now / 1000)
          t0 = pair[0]
          t1 = pair[1]
        }
      }

      const dt = Math.min(50, Math.max(0, now - last))
      last = now
      const snap = reduced || isUnavail
      const attackAlpha = snap ? 1 : 1 - Math.exp(-dt / VU_ATTACK_MS)
      const releaseAlpha = snap ? 1 : 1 - Math.exp(-dt / VU_RELEASE_MS)

      for (let i = 0; i < 2; i++) {
        const target = i === 0 ? t0 : t1
        const current = levels.current[i]
        const alpha = target > current ? attackAlpha : releaseAlpha
        let v = snap ? target : current + (target - current) * alpha
        if (Math.abs(target - v) < VU_SETTLE_EPSILON) v = target
        levels.current[i] = v
        needles.current[i]?.setAttribute(
          'transform',
          `rotate(${-48 + v * 96} 80 92)`,
        )
      }
    }

    if (reduced) {
      draw(last)
      timer = window.setInterval(() => draw(performance.now()), 200)
    } else {
      const loop = (now: number) => {
        draw(now)
        frame = requestAnimationFrame(loop)
      }
      frame = requestAnimationFrame(loop)
    }

    return () => {
      cancelAnimationFrame(frame)
      clearInterval(timer)
    }
  }, [active, reduced, isLive, liveStereoRef])

  const statusLabel = unavailable
    ? 'Audio output unavailable'
    : isLive
      ? liveLayout === 'mono'
        ? 'PC output · Mono dBFS RMS'
        : liveLayout === 'unsupported'
          ? 'Audio output unavailable'
          : 'PC output · L/R dBFS RMS'
      : 'Simulated stereo levels'

  return (
    <article className="instrument analyzer stereo-meters">
      <div className="scope-title">
        <h2>Stereo level</h2>
        <small>{isLive ? 'dBFS' : 'L / R'}</small>
      </div>
      <div className="meter-pair">
        {['L', 'R'].map((channel, i) => (
          <svg
            viewBox="0 0 160 99"
            role="img"
            aria-label={(isLive ? 'PC output ' : 'Simulated ') + channel + ' level'}
            key={channel}
          >
            <path d="M24 42 Q80 -7 136 42" className="vu-scale" />
            {Array.from({ length: 17 }, (_, j) => (
              <line
                key={j}
                x1="80"
                y1="17"
                x2="80"
                y2={j % 4 === 0 ? 25 : 21}
                transform={`rotate(${j * 6 - 48} 80 92)`}
              />
            ))}
            <text x="80" y="55">
              {channel}
            </text>
            <text className="vu-unit" x="80" y="69">
              {isLive ? 'dBFS' : 'VU'}
            </text>
            <line
              ref={(el) => {
                needles.current[i] = el
              }}
              x1="80"
              y1="92"
              x2="80"
              y2="20"
              className="vu-needle"
            />
            <circle cx="80" cy="92" r="5" />
          </svg>
        ))}
      </div>
      <small role="status">{statusLabel}</small>
    </article>
  )
})
