import type { Sample } from '../transport/fixtures'

export interface HistoryChartParams {
  history: (Sample | null)[]
  network: boolean
  primaryColor: string
  secondaryColor: string
}

/**
 * Lightweight Canvas 2D bounded 60-second history renderer (Utilization or Network).
 * Zero SVG DOM churn on 1 Hz updates.
 */
export function renderHistoryChart(
  canvas: HTMLCanvasElement,
  params: HistoryChartParams,
): void {
  const ctx = canvas.getContext('2d', { alpha: true })
  if (!ctx) return

  const w = canvas.clientWidth
  const h = canvas.clientHeight
  if (w <= 0 || h <= 0) return

  const dpr = Math.min(window.devicePixelRatio || 1, 2)
  const pixelW = Math.round(w * dpr)
  const pixelH = Math.round(h * dpr)
  if (canvas.width !== pixelW || canvas.height !== pixelH) {
    canvas.width = pixelW
    canvas.height = pixelH
  }
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0)
  ctx.clearRect(0, 0, w, h)

  // Subtle static oscilloscope grid
  ctx.strokeStyle = 'rgba(148, 163, 184, 0.12)'
  ctx.lineWidth = 1
  for (let i = 1; i < 4; i++) {
    const y = Math.round((h * i) / 4) + 0.5
    ctx.beginPath()
    ctx.moveTo(0, y)
    ctx.lineTo(w, y)
    ctx.stroke()
  }
  for (let i = 1; i < 6; i++) {
    const x = Math.round((w * i) / 6) + 0.5
    ctx.beginPath()
    ctx.moveTo(x, 0)
    ctx.lineTo(x, h)
    ctx.stroke()
  }

  const { history, network, primaryColor, secondaryColor } = params
  const max = network ? 8 * 1024 * 1024 : 100
  const count = history.length
  if (count < 2) return

  const drawSeries = (
    key: 'cpu' | 'gpu' | 'down' | 'up',
    color: string,
    dashed: boolean,
  ) => {
    ctx.save()
    ctx.strokeStyle = color
    ctx.lineWidth = 1.8
    ctx.lineJoin = 'round'
    if (dashed) ctx.setLineDash([4, 3])
    ctx.beginPath()
    let started = false
    for (let i = 0; i < count; i++) {
      const v = history[i]?.[key]
      if (v === null || v === undefined) {
        started = false
        continue
      }
      const x = (i / (count - 1)) * w
      const norm = Math.max(0, Math.min(1, v / max))
      const y = h - 2 - norm * (h - 4)
      if (!started) {
        ctx.moveTo(x, y)
        started = true
      } else {
        ctx.lineTo(x, y)
      }
    }
    ctx.stroke()
    ctx.restore()
  }

  if (network) {
    drawSeries('down', primaryColor, false)
    drawSeries('up', secondaryColor, true)
  } else {
    drawSeries('cpu', primaryColor, false)
    drawSeries('gpu', secondaryColor, true)
  }
}
