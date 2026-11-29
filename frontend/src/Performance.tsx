import { memo, useEffect, useRef } from 'react'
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

const mono = (n: number) => n.toFixed(1)
const dialPath = 'M 31.18 145.15 A 84 84 0 1 1 168.82 145.15'
const ticks = Array.from({ length: 55 }, (_, i) => {
  const angle = ((140 + (i * 260) / 54) * Math.PI) / 180
  const r = i % 3 === 0 ? 69 : 73
  return (
    <line
      key={i}
      x1={100 + r * Math.cos(angle)}
      y1={97 + r * Math.sin(angle)}
      x2={100 + 77 * Math.cos(angle)}
      y2={97 + 77 * Math.sin(angle)}
    />
  )
})

function Dial({
  gpu,
  value,
  temp,
  reduced,
}: {
  gpu?: boolean
  value: number | null
  temp: number | null
  reduced: boolean
}) {
  const number = useRef<SVGTSpanElement>(null)
  const arc = useRef<SVGPathElement>(null)
  const displayed = useRef(value ?? 0)
  useEffect(() => {
    function draw(v: number) {
      displayed.current = v
      number.current!.textContent = value === null ? '—' : String(Math.round(v))
      arc.current!.style.strokeDasharray = v + ' 100'
    }
    if (reduced || value === null) {
      draw(value ?? 0)
      return
    }
    const animation = animate(displayed.current, value, {
      duration: 0.25,
      ease: 'easeOut',
      onUpdate: draw,
    })
    return () => animation.stop()
  }, [value, reduced])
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
        className="face"
        viewBox="0 0 200 157"
        role="img"
        aria-label={
          name +
          (value === null
            ? ' utilization unavailable'
            : ' utilization ' + value + '%')
        }
      >
        <path
          className="rim"
          d={dialPath}
          transform="translate(100 91) scale(1.085) translate(-100 -91)"
        />
        <path className="track" d={dialPath} />
        <path className="arc" ref={arc} pathLength="100" d={dialPath} />
        <g className="ticks">{ticks}</g>
        <text className="reading" x="100" y="99">
          <tspan ref={number} />
          {value !== null && <tspan className="percent">%</tspan>}
        </text>
        <text className="dial-label" x="100" y="117">
          {value === null ? 'NO READING' : 'UTILIZATION'}
        </text>
        <text className="dial-limit" x="43" y="151">
          0
        </text>
        <text className="dial-limit" x="153" y="151">
          100
        </text>
      </svg>
      <div className="temperature">
        <Thermometer />
        {temp === null ? 'Unavailable' : temp + ' °C'}
      </div>
      <div className="model">
        {gpu ? 'GeForce RTX 4060' : 'Core i7-13650HX'}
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
  history,
  latest,
  reduced,
}: {
  history: (Sample | null)[]
  latest: Sample
  reduced: boolean
}) {
  const pct = Math.round((latest.used / latest.total) * 100)
  return (
    <div className="performance">
      <div className="load-bank">
        <Dial value={latest.cpu} temp={latest.cpuTemp} reduced={reduced} />
        <Dial gpu value={latest.gpu} temp={latest.gpuTemp} reduced={reduced} />
        <article className="memory instrument">
          <div className="scope-title">
            <h2>
              <MemoryStick />
              Physical memory
            </h2>
            <strong>{pct}%</strong>
          </div>
          <div className="segments" aria-hidden="true">
            {Array.from({ length: 40 }, (_, i) => (
              <i key={i} className={i < Math.round(pct * 0.4) ? 'lit' : ''} />
            ))}
          </div>
          <div className="ram-caption">
            <b>{mono(latest.used / 1024 ** 3)} GiB</b> used <span>/</span>{' '}
            {latest.total / 1024 ** 3} GiB total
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
