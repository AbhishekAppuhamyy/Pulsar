import { useEffect, useRef } from 'react'

// Independent scripted fixture envelopes; neither channel consumes spectrum bands.
function fixtureStereo(seconds: number) {
  return [
    0.48 + 0.24 * Math.sin(seconds * 2.7) + 0.19 * Math.sin(seconds * 5.1),
    0.5 + 0.19 * Math.sin(seconds * 2.1 + 1) + 0.23 * Math.cos(seconds * 3.7),
  ]
}

export function StereoMeters({
  active,
  reduced,
  audible,
  unavailable,
}: {
  active: boolean
  reduced: boolean
  audible: boolean
  unavailable: boolean
}) {
  const needles = useRef<(SVGLineElement | null)[]>([])
  const levels = useRef([0, 0])
  useEffect(() => {
    if (!active) return
    let frame = 0,
      timer = 0,
      last = performance.now()
    function draw(now: number) {
      const targets =
        audible && !unavailable ? fixtureStereo(now / 1000) : [0, 0]
      const blend =
        reduced || unavailable ? 1 : 1 - Math.exp(-(now - last) / 95)
      last = now
      for (let i = 0; i < 2; i++) {
        let v = levels.current[i] + (targets[i] - levels.current[i]) * blend
        if (v < 0.001) v = 0
        levels.current[i] = v
        needles.current[i]?.setAttribute(
          'transform',
          `rotate(${-48 + v * 96} 80 92)`,
        )
      }
      if (!unavailable && (audible || levels.current.some((v) => v > 0))) {
        if (reduced)
          timer = window.setTimeout(() => draw(performance.now()), 200)
        else frame = requestAnimationFrame(draw)
      }
    }
    draw(last)
    return () => {
      cancelAnimationFrame(frame)
      clearTimeout(timer)
    }
  }, [active, reduced, audible, unavailable])
  return (
    <article className="instrument analyzer stereo-meters">
      <div className="scope-title">
        <h2>Stereo level</h2>
        <small>L / R</small>
      </div>
      <div className="meter-pair">
        {['L', 'R'].map((channel, i) => (
          <svg
            viewBox="0 0 160 99"
            role="img"
            aria-label={'Simulated ' + channel + ' level'}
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
              VU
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
      <small role="status">
        {unavailable ? 'Audio output unavailable' : 'Simulated stereo levels'}
      </small>
    </article>
  )
}
