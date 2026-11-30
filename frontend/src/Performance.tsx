import { memo, useEffect, useId, useRef } from 'react'
import { animate } from 'motion'
import {
  Activity,
  ArrowDownLeft,
  ArrowUpRight,
  CircuitBoard,
  Cpu,
  MemoryStick,
  Network,
  Thermometer,
} from 'lucide-react'
import type { Sample } from './transport/fixtures'

import {
  defaults,
  performanceStyles,
  themeTokens,
  type Appearance,
  type PerformanceStyle,
} from './themes'

const mono = (n: number) => n.toFixed(1)
const dialPath = 'M 31.18 145.15 A 84 84 0 1 1 168.82 145.15'
function dialPoint(percent: number, radius: number) {
  const angle = ((145 + percent * 2.5) * Math.PI) / 180
  return { x: 100 + radius * Math.cos(angle), y: 97 + radius * Math.sin(angle) }
}

// Presentation thresholds for the fixture instruments.
const loadLimits = { caution: 80, critical: 95 }
const cpuThermalLimits = { caution: 85, critical: 95 }
const gpuThermalLimits = { caution: 80, critical: 90 }

function level(value: number | null, limits: typeof loadLimits) {
  if (value === null) return 'unavailable'
  if (value >= limits.critical) return 'critical'
  if (value >= limits.caution) return 'caution'
  return 'normal'
}

const ticks = Array.from({ length: 51 }, (_, i) => {
  const major = i % 10 === 0
  const midpoint = i % 5 === 0
  const start = dialPoint(i * 2, major ? 64 : midpoint ? 70 : 76)
  const end = dialPoint(i * 2, 81)
  return (
    <line
      key={i}
      data-level={level(i * 2, loadLimits)}
      className={major ? 'major' : midpoint ? 'midpoint' : undefined}
      x1={start.x}
      y1={start.y}
      x2={end.x}
      y2={end.y}
    />
  )
})

const graduations = [0, 20, 40, 60, 80, 100].map((value) => {
  const { x, y } = dialPoint(value, 55)
  return (
    <text key={value} className="dial-limit" x={x} y={y + 3}>
      {value}
    </text>
  )
})

function Dial({
  style,
  gpu,
  modelName,
  value,
  temp,
  reduced,
}: {
  style: PerformanceStyle
  gpu?: boolean
  modelName?: string | null
  value: number | null
  temp: number | null
  reduced: boolean
}) {
  const id = useId()
  const round =
    style === 'classic' ||
    style === 'jdm' ||
    style === 'defi' ||
    style === 'chrono'
  const path =
    style === 'cyber'
      ? 'M18 121 L18 70 L55 33 H144 L183 70 V121'
      : style === 'digital'
        ? 'M12 123 L63 44 H187'
        : 'M12 109 H188'
  const number = useRef<SVGTSpanElement>(null)
  const arc = useRef<SVGPathElement>(null)
  const pointer = useRef<SVGPolygonElement>(null)
  const displayed = useRef(value ?? 0)
  useEffect(() => {
    function draw(v: number) {
      displayed.current = v
      number.current!.textContent = value === null ? '—' : String(Math.round(v))
      arc.current!.style.strokeDasharray = v + ' 100'
      pointer.current?.setAttribute(
        'transform',
        `rotate(${145 + 2.5 * v} 100 97)`,
      )
    }
    if (reduced || value === null) {
      draw(value ?? 0)
      return
    }
    const animation = animate(displayed.current, value, {
      duration: 0.38,
      ease: [0.22, 1, 0.36, 1],
      onUpdate: draw,
    })
    return () => animation.stop()
  }, [value, reduced, style])
  const name = gpu ? 'GPU' : 'CPU'
  const Icon = gpu ? CircuitBoard : Cpu
  return (
    <article className={'instrument dial ' + (gpu ? 'cyan' : 'blue')}>
      <h2>
        <Icon />
        {name}
        <span className="descriptor">{gpu ? 'Graphics' : 'Processor'}</span>
      </h2>
      <svg
        data-level={level(value, loadLimits)}
        className="face"
        style={
          { '--dial-gradient': 'url(#' + id + '-paint)' } as React.CSSProperties
        }
        viewBox={
          style === 'jdm' || style === 'defi' || style === 'chrono'
            ? '0 0 200 192'
            : '0 0 200 157'
        }
        role="img"
        aria-label={
          name +
          (value === null
            ? ' utilization unavailable'
            : ' utilization ' + value + '%')
        }
      >
        <defs>
          <linearGradient
            id={id + '-paint'}
            gradientUnits="userSpaceOnUse"
            x1="12"
            x2="188"
          >
            <stop stopColor="var(--theme-accent)" />
            <stop offset="1" stopColor="var(--theme-highlight)" />
          </linearGradient>
          {style === 'defi' && (
            <>
              <radialGradient id={id + '-defi-face'} cx="50%" cy="44%" r="58%">
                <stop offset="0%" stopColor="#FFFFFF" />
                <stop offset="72%" stopColor="#F1F6FD" />
                <stop offset="100%" stopColor="#D7E5F7" />
              </radialGradient>
              <linearGradient id={id + '-defi-lens'} x1="0" y1="0" x2="0" y2="1">
                <stop offset="0%" stopColor="#FFFFFF" stopOpacity="0.62" />
                <stop offset="100%" stopColor="#FFFFFF" stopOpacity="0" />
              </linearGradient>
            </>
          )}
          <clipPath id={id + '-segments'}>
            {Array.from({ length: 24 }, (_, i) => (
              <rect key={i} x={12 + i * 7.4} y="97" width="5.6" height="24" />
            ))}
          </clipPath>
        </defs>
        {round ? (
          <>
            {style !== 'classic' && (
              <g className="bezel">
                <circle cx="100" cy="97" r="93" />
                <circle
                  cx="100"
                  cy="97"
                  r="89"
                  style={
                    style === 'defi'
                      ? { fill: 'url(#' + id + '-defi-face)' }
                      : undefined
                  }
                />
                {style === 'defi' && (
                  <>
                    <circle cx="100" cy="97" r="85" className="defi-ring" />
                    <path
                      className="lens-glare"
                      d="M 38 45 A 78 78 0 0 1 162 45 Q 100 68 38 45 Z"
                      style={{ fill: 'url(#' + id + '-defi-lens)' }}
                    />
                  </>
                )}
                {style === 'chrono' && (
                  <circle cx="100" cy="97" r="49" className="inner-ring" />
                )}
              </g>
            )}
            <path
              className="rim"
              d={dialPath}
              transform="translate(100 91) scale(1.085) translate(-100 -91)"
            />
            <path className="track" d={dialPath} />
            <path className="arc" ref={arc} pathLength="100" d={dialPath} />
            <path
              className="range-sectors"
              d={dialPath}
              pathLength="100"
              strokeDasharray="18.8 1.2"
              transform="translate(100 97) scale(1.085) translate(-100 -97)"
            />
            <g className="ticks">{ticks}</g>
            {graduations}
            <polygon
              ref={pointer}
              className="pointer"
              points="90,95 175,96 182,97 175,98 90,100"
              visibility={value === null ? 'hidden' : 'visible'}
            />
            <circle className="hub" cx="100" cy="97" r="7" />
            <circle className="spindle" cx="100" cy="97" r="2.5" />
            <path
              className="odometer"
              d="M65 106 H135 L141 113 V144 H59 V113 Z"
            />
          </>
        ) : (
          <>
            {style === 'cyber' && (
              <path
                className="hull"
                d="M7 125V63L49 20H150L194 64V126L174 146H27Z"
              />
            )}
            {style === 'digital' && (
              <path className="hull" d="M8 140L8 122L60 35H193V55H69L19 140Z" />
            )}
            <g
              className="digital-track"
              clipPath={
                style === 'formula' ? 'url(#' + id + '-segments)' : undefined
              }
            >
              <path className="track" d={path} />
              <path
                ref={arc}
                className="arc"
                d={path}
                pathLength="100"
                style={{
                  stroke:
                    style === 'formula' ? 'url(#' + id + '-zones)' : undefined,
                }}
              />
            </g>
            {style === 'formula' && (
              <defs>
                <linearGradient
                  id={id + '-zones'}
                  gradientUnits="userSpaceOnUse"
                  x1="12"
                  x2="188"
                >
                  <stop offset="0" stopColor="#22C55E" />
                  <stop offset=".76" stopColor="#22C55E" />
                  <stop offset=".76" stopColor="#EAB308" />
                  <stop offset=".94" stopColor="#EAB308" />
                  <stop offset=".94" stopColor="#EF4444" />
                </linearGradient>
              </defs>
            )}
            {style !== 'formula' && (
              <g className="ruler">
                {Array.from({ length: 15 }, (_, i) => (
                  <line
                    key={i}
                    x1={47 + i * 8}
                    x2={47 + i * 8}
                    y1="136"
                    y2={i % 5 === 0 ? 128 : 132}
                  />
                ))}
              </g>
            )}
          </>
        )}
        <text
          className="reading"
          x="100"
          y={round ? 135 : style === 'formula' ? 83 : 108}
        >
          <tspan ref={number} />
          {value !== null && (
            <tspan className="percent" dx="2">
              %
            </tspan>
          )}
        </text>
        <text className="dial-label" x="100" y="155">
          {value === null ? 'NO READING' : 'UTILIZATION'}
        </text>
      </svg>
      <div
        className="temperature"
        data-level={level(temp, gpu ? gpuThermalLimits : cpuThermalLimits)}
      >
        <Thermometer />
        {temp === null ? 'Unavailable' : temp + ' °C'}
      </div>
      <div className="model">
        {gpu
          ? (modelName ?? 'GeForce RTX 4060')
          : (modelName ?? 'Core i7-13650HX')}
      </div>
    </article>
  )
}

type Signal = 'cpu' | 'gpu' | 'down' | 'up'
function rate(value: number) {
  return value >= 1024 ** 2
    ? mono(value / 1024 ** 2) + ' MiB/s'
    : Math.round(value / 1024) + ' KiB/s'
}
function Scope({
  history,
  network = false,
}: {
  history: (Sample | null)[]
  network?: boolean
}) {
  const keys: Signal[] = network ? ['down', 'up'] : ['cpu', 'gpu']
  const max = network ? 8 * 1024 ** 2 : 100
  const latest = history.at(-1)
  const names = network ? ['Download', 'Upload'] : ['CPU', 'GPU']
  const limit = network ? '8 MiB/s' : '100%'
  return (
    <article className="scope instrument">
      <div className="scope-title">
        <h2>
          {network ? <Network /> : <Activity />}
          {network ? 'Network traffic' : 'Utilization history'}
        </h2>
        <small>60 s</small>
      </div>
      <div className="legend">
        {keys.map((key, i) => {
          const v = latest?.[key]
          return (
            <span key={key} className={i ? 'cyan' : 'blue'}>
              <i />
              {network && (i ? <ArrowUpRight /> : <ArrowDownLeft />)}
              {names[i]} <b>{v == null ? '—' : network ? rate(v) : v + '%'}</b>
            </span>
          )
        })}
      </div>
      <div className="plot">
        <div className="scale">
          <span>{limit}</span>
          <span>{network ? '4' : '50'}</span>
          <span>0</span>
        </div>
        <svg
          viewBox="0 0 590 100"
          preserveAspectRatio="none"
          role="img"
          aria-label={
            names.join(' and ') +
            ' over the past 60 seconds. Latest readings in legend.'
          }
        >
          {keys.map((key, i) => {
            let move = true
            const commands = history.map((s, j) => {
              const v = s?.[key]
              if (v == null) {
                move = true
                return ''
              }
              const command = move ? 'M' : 'L'
              move = false
              return (
                command +
                j * 10 +
                ',' +
                (99 - Math.min(1, v / max) * 98).toFixed(2)
              )
            })
            return (
              <path
                key={key}
                className={i ? 'cyan' : 'blue'}
                d={commands.join(' ')}
              />
            )
          })}
        </svg>
      </div>
      <div className="axis">
        <span>−60 s</span>
        <span>−30 s</span>
        <span>Now</span>
      </div>
    </article>
  )
}

export const Performance = memo(function Performance({
  appearance = defaults,
  history,
  latest,
  gpuName,
  reduced,
}: {
  appearance?: Appearance
  history: (Sample | null)[]
  latest: Sample
  gpuName?: string | null
  reduced: boolean
}) {
  const usage =
    latest.used !== null && latest.total !== null && latest.total > 0
      ? (latest.used / latest.total) * 100
      : null
  const pct = usage === null ? null : Math.round(usage)
  return (
    <div
      className="performance"
      data-style={appearance.performance}
      style={themeTokens(
        performanceStyles[appearance.performance],
        appearance.glow,
      )}
    >
      <div className="load-bank">
        <Dial
          style={appearance.performance}
          value={latest.cpu}
          temp={latest.cpuTemp}
          reduced={reduced}
        />
        <Dial
          style={appearance.performance}
          gpu
          modelName={gpuName}
          value={latest.gpu}
          temp={latest.gpuTemp}
          reduced={reduced}
        />
        <article
          className="memory instrument"
          data-level={level(usage, loadLimits)}
        >
          <div className="scope-title">
            <h2>
              <MemoryStick />
              Physical memory
            </h2>
            <strong>{pct === null ? '—' : pct + '%'}</strong>
          </div>
          <div className="segments" aria-hidden="true">
            {Array.from({ length: 40 }, (_, i) => (
              <i
                key={i}
                className={pct !== null && i < Math.round(pct * 0.4) ? 'lit' : ''}
              />
            ))}
          </div>
          <div className="capacity-scale" aria-hidden="true">
            <span>0</span>
            <span>50</span>
            <span>100%</span>
          </div>
          <div className="ram-caption">
            <b>
              {latest.used === null
                ? '—'
                : mono(latest.used / 1024 ** 3) + ' GiB'}
            </b>{' '}
            used <span>/</span>{' '}
            {latest.total === null
              ? '—'
              : mono(latest.total / 1024 ** 3) + ' GiB total'}
          </div>
        </article>
      </div>
      <div className="scopes">
        <Scope history={history} />
        <Scope history={history} network />
      </div>
    </div>
  )
})
