import { observeCanvases } from '../renderers/canvasSize'
import { memo, useEffect, useRef } from 'react'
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
import type { AnimationEngine } from '../engine/animationEngine'
import { GaugeRenderer } from '../renderers/gaugeRenderer'
import { renderHistoryChart } from '../renderers/historyRenderer'
import { PERFORMANCE_THEMES, type AppearancePrefs } from '../state/appearance'
import type { Sample } from '../transport/fixtures'

const GiB = 1024 ** 3
const MiB = 1024 ** 2
const STATIC_RAM_BARS = Array.from({ length: 40 }, (_, i) => <i key={i} />)

function fmtRate(bytesPerSec: number | null): string {
  if (bytesPerSec === null) return '—'
  return bytesPerSec >= MiB
    ? `${(bytesPerSec / MiB).toFixed(1)} MiB/s`
    : `${Math.round(bytesPerSec / 1024)} KiB/s`
}

function thermalLevel(
  temp: number | null,
  caution: number,
  critical: number,
): 'normal' | 'caution' | 'critical' | 'unavailable' {
  if (temp === null) return 'unavailable'
  if (temp >= critical) return 'critical'
  if (temp >= caution) return 'caution'
  return 'normal'
}

export const PerformanceDashboard = memo(function PerformanceDashboard({
  engine,
  appearance,
  latest,
  history,
  gpuName,
  processorName,
  cpuTempSource,
}: {
  engine: AnimationEngine
  appearance: AppearancePrefs
  latest: Sample
  history: (Sample | null)[]
  gpuName: string | null
  processorName?: string | null
  cpuTempSource?: string | null
}) {
  const cpuCanvasRef = useRef<HTMLCanvasElement>(null)
  const gpuCanvasRef = useRef<HTMLCanvasElement>(null)
  const utilChartRef = useRef<HTMLCanvasElement>(null)
  const netChartRef = useRef<HTMLCanvasElement>(null)
  const ramSegmentsRef = useRef<HTMLDivElement>(null)

  const cpuRendererRef = useRef<GaugeRenderer | null>(null)
  const gpuRendererRef = useRef<GaugeRenderer | null>(null)
  const appearanceRef = useRef(appearance)
  appearanceRef.current = appearance

  // Subscribe to the central animation engine: draws CPU gauge, GPU gauge, and RAM bar
  // directly to Canvas/DOM at display refresh rate with ZERO React re-renders.
  useEffect(() => {
    if (!cpuRendererRef.current) cpuRendererRef.current = new GaugeRenderer()
    if (!gpuRendererRef.current) gpuRendererRef.current = new GaugeRenderer()

    const drawFrame = () => {
      const { performance: theme, mode } = appearanceRef.current
      const p = engine.perf

      if (cpuCanvasRef.current && cpuRendererRef.current) {
        cpuRendererRef.current.render(cpuCanvasRef.current, {
          theme,
          mode,
          isGpu: false,
          displayValue: p.cpuDisplay,
          actualValue: p.cpuTarget,
        })
      }

      if (gpuCanvasRef.current && gpuRendererRef.current) {
        gpuRendererRef.current.render(gpuCanvasRef.current, {
          theme,
          mode,
          isGpu: true,
          displayValue: p.gpuDisplay,
          actualValue: p.gpuTarget,
        })
      }

      const ramEl = ramSegmentsRef.current
      if (ramEl) {
        const isNull = p.ramTarget === null
        const exact = isNull ? 0 : Math.max(0, Math.min(40, p.ramDisplay * 0.4))
        const full = Math.floor(exact)
        const frac = exact - full
        const children = ramEl.children
        for (let i = 0; i < children.length; i++) {
          const bar = children[i] as HTMLElement
          if (i < full) {
            if (bar.className !== 'lit') bar.className = 'lit'
            if (bar.style.opacity !== '') bar.style.opacity = ''
          } else if (i === full && frac > 0.03 && !isNull) {
            if (bar.className !== 'lit') bar.className = 'lit'
            bar.style.opacity = frac.toFixed(2)
          } else {
            if (bar.className !== '') bar.className = ''
            if (bar.style.opacity !== '') bar.style.opacity = ''
          }
        }
      }
    }

    drawFrame()
    const stopObserving = observeCanvases([cpuCanvasRef.current, gpuCanvasRef.current], drawFrame)
    const unsubscribe = engine.subscribe('performance', drawFrame)
    return () => {
      stopObserving()
      unsubscribe()
    }
  }, [engine])

  // Redraw static/theme faces immediately when theme or color mode changes.
  useEffect(() => {
    const p = engine.perf
    if (cpuCanvasRef.current && cpuRendererRef.current) {
      cpuRendererRef.current.render(cpuCanvasRef.current, {
        theme: appearance.performance,
        mode: appearance.mode,
        isGpu: false,
        displayValue: p.cpuDisplay,
        actualValue: p.cpuTarget,
      })
    }
    if (gpuCanvasRef.current && gpuRendererRef.current) {
      gpuRendererRef.current.render(gpuCanvasRef.current, {
        theme: appearance.performance,
        mode: appearance.mode,
        isGpu: true,
        displayValue: p.gpuDisplay,
        actualValue: p.gpuTarget,
      })
    }
  }, [engine, appearance.performance, appearance.mode])

  // Draw bounded 60-second Canvas history charts on 1 Hz history updates.
  useEffect(() => {
    const meta = PERFORMANCE_THEMES[appearance.performance]
    if (utilChartRef.current) {
      renderHistoryChart(utilChartRef.current, {
        history,
        network: false,
        primaryColor: meta.accent,
        secondaryColor: '#e2ecf8',
      })
    }
    if (netChartRef.current) {
      renderHistoryChart(netChartRef.current, {
        history,
        network: true,
        primaryColor: meta.accent,
        secondaryColor: '#e2ecf8',
      })
    }
  }, [history, appearance.performance])

  const ramPct =
    latest.used !== null && latest.total !== null && latest.total > 0
      ? Math.round((latest.used / latest.total) * 100)
      : null
  const availBytes =
    latest.used !== null && latest.total !== null
      ? Math.max(0, latest.total - latest.used)
      : null

  const cpuTempState = thermalLevel(latest.cpuTemp, 85, 95)
  const gpuTempState = thermalLevel(latest.gpuTemp, 80, 90)
  const meta = PERFORMANCE_THEMES[appearance.performance]

  return (
    <section
      className="cluster performance-cluster"
      data-style={appearance.performance}
      style={
        {
          '--p-accent': meta.accent,
          '--p-highlight': meta.highlight,
          '--p-bg': meta.bg,
          '--p-surface': meta.surface,
          '--p-ink': meta.ink,
        } as React.CSSProperties
      }
      aria-label="Performance instruments"
    >
      <div className="gauge-bank">
        <article className="gauge-pod">
          <div className="pod-head">
            <span className="pod-title">
              <Cpu />
              CPU
            </span>
            <span
              className="temp-pill"
              data-level={cpuTempState}
              title={cpuTempSource ?? undefined}
            >
              <Thermometer />
              {latest.cpuTemp === null ? 'N/A' : `${Math.round(latest.cpuTemp)} °C`}
            </span>
          </div>
          <div className="gauge-stage">
            <canvas
              ref={cpuCanvasRef}
              role="img"
              aria-label={
                latest.cpu === null
                  ? 'CPU utilization unavailable'
                  : `CPU utilization ${Math.round(latest.cpu)}%`
              }
            />
          </div>
          <div className="pod-sub">{processorName ?? 'Processor name unavailable'}</div>
        </article>

        <article className="gauge-pod">
          <div className="pod-head">
            <span className="pod-title">
              <CircuitBoard />
              GPU
            </span>
            <span className="temp-pill" data-level={gpuTempState}>
              <Thermometer />
              {latest.gpuTemp === null ? 'N/A' : `${Math.round(latest.gpuTemp)} °C`}
            </span>
          </div>
          <div className="gauge-stage">
            <canvas
              ref={gpuCanvasRef}
              role="img"
              aria-label={
                latest.gpu === null
                  ? 'GPU utilization unavailable'
                  : `GPU utilization ${Math.round(latest.gpu)}%`
              }
            />
          </div>
          <div className="pod-sub">{gpuName ?? 'GRAPHICS'}</div>
        </article>

        <article
          className="ram-panel"
          data-level={
            ramPct === null
              ? 'unavailable'
              : ramPct >= 95
                ? 'critical'
                : ramPct >= 80
                  ? 'caution'
                  : 'normal'
          }
        >
          <div className="panel-head">
            <span className="pod-title">
              <MemoryStick />
              PHYSICAL MEMORY
            </span>
            <strong className="ram-pct">
              {ramPct === null ? '—' : `${ramPct}%`}
            </strong>
          </div>
          <div className="ram-segments" ref={ramSegmentsRef} aria-hidden="true">
            {STATIC_RAM_BARS}
          </div>
          <div className="ram-meta">
            <span>
              {latest.used === null ? '—' : `${(latest.used / GiB).toFixed(1)} GiB`}{' '}
              used
            </span>
            <span>
              {availBytes === null ? '—' : `${(availBytes / GiB).toFixed(1)} GiB`}{' '}
              avail
            </span>
            <span>
              {latest.total === null
                ? '—'
                : `${(latest.total / GiB).toFixed(1)} GiB`}{' '}
              total
            </span>
          </div>
        </article>
      </div>

      <div className="scope-column">
        <article className="scope-panel">
          <div className="panel-head">
            <span className="pod-title">
              <Activity />
              UTILIZATION
            </span>
            <div className="scope-legend">
              <span className="leg-primary">
                CPU <b>{latest.cpu === null ? '—' : `${Math.round(latest.cpu)}%`}</b>
              </span>
              <span className="leg-secondary">
                GPU <b>{latest.gpu === null ? '—' : `${Math.round(latest.gpu)}%`}</b>
              </span>
            </div>
          </div>
          <div className="chart-stage">
            <canvas
              ref={utilChartRef}
              role="img"
              aria-label="CPU and GPU utilization history over the past 60 seconds"
            />
          </div>
          <div className="chart-axis">
            <span>-60 s</span>
            <span>-30 s</span>
            <span>Now</span>
          </div>
        </article>

        <article className="scope-panel">
          <div className="panel-head">
            <span className="pod-title">
              <Network />
              NETWORK
            </span>
            <div className="scope-legend">
              <span className="leg-primary">
                <ArrowDownLeft />
                <b>{fmtRate(latest.down)}</b>
              </span>
              <span className="leg-secondary">
                <ArrowUpRight />
                <b>{fmtRate(latest.up)}</b>
              </span>
            </div>
          </div>
          <div className="chart-stage">
            <canvas
              ref={netChartRef}
              role="img"
              aria-label="Network download and upload throughput over the past 60 seconds"
            />
          </div>
          <div className="chart-axis">
            <span>-60 s</span>
            <span>-30 s</span>
            <span>Now</span>
          </div>
        </article>
      </div>
    </section>
  )
})
