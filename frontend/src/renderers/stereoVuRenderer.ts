import { canvasSize } from './canvasSize'
import { clamp } from '../engine/animationEngine'

/**
 * Independent Left/Right Analog Hi-Fi Mechanical VU Meter Canvas Renderer.
 * Pre-renders the warm vintage cream VU scale once onto an offscreen canvas;
 * per-frame work draws only the two independent damped needles.
 */
export class StereoVuRenderer {
  private staticCanvas: HTMLCanvasElement
  private staticCtx: CanvasRenderingContext2D | null
  private width = 0
  private height = 0
  private dpr = 1

  constructor() {
    this.staticCanvas = document.createElement('canvas')
    this.staticCtx = this.staticCanvas.getContext('2d')
  }

  render(canvas: HTMLCanvasElement, leftLevel: number, rightLevel: number): void {
    const ctx = canvas.getContext('2d', { alpha: true })
    if (!ctx) return

    const { width: nextW, height: nextH } = canvasSize(canvas)
    if (nextW <= 0 || nextH <= 0) return

    const nextDpr = Math.min(window.devicePixelRatio || 1, 2)
    const pixelW = Math.round(nextW * nextDpr)
    const pixelH = Math.round(nextH * nextDpr)

    if (
      nextW !== this.width ||
      nextH !== this.height ||
      nextDpr !== this.dpr ||
      canvas.width !== pixelW ||
      canvas.height !== pixelH
    ) {
      this.width = nextW
      this.height = nextH
      this.dpr = nextDpr
      if (canvas.width !== pixelW) canvas.width = pixelW
      if (canvas.height !== pixelH) canvas.height = pixelH
      ctx.setTransform(nextDpr, 0, 0, nextDpr, 0, 0)
      this.rebuildStaticMeters(pixelW, pixelH)
    }

    ctx.clearRect(0, 0, this.width, this.height)
    if (this.staticCanvas.width > 0 && this.staticCanvas.height > 0) {
      ctx.drawImage(this.staticCanvas, 0, 0, this.width, this.height)
    }

    const gap = 10
    const meterW = (this.width - gap) / 2
    const meterH = this.height
    this.drawNeedle(ctx, 0, 0, meterW, meterH, clamp(leftLevel, 0, 1))
    this.drawNeedle(ctx, meterW + gap, 0, meterW, meterH, clamp(rightLevel, 0, 1))
  }

  private rebuildStaticMeters(pixelW: number, pixelH: number): void {
    const ctx = this.staticCtx
    if (!ctx) return
    this.staticCanvas.width = pixelW
    this.staticCanvas.height = pixelH
    ctx.setTransform(this.dpr, 0, 0, this.dpr, 0, 0)
    ctx.clearRect(0, 0, this.width, this.height)

    const gap = 10
    const meterW = (this.width - gap) / 2
    const meterH = this.height
    this.drawStaticMeter(ctx, 0, 0, meterW, meterH, 'L')
    this.drawStaticMeter(ctx, meterW + gap, 0, meterW, meterH, 'R')
  }

  private drawStaticMeter(
    ctx: CanvasRenderingContext2D,
    x: number,
    y: number,
    w: number,
    h: number,
    channel: 'L' | 'R',
  ): void {
    // Warm cream backlit VU housing
    const grad = ctx.createLinearGradient(x, y, x, y + h)
    grad.addColorStop(0, '#f3ebd8')
    grad.addColorStop(0.75, '#e2d4b7')
    grad.addColorStop(1, '#c8b694')
    ctx.fillStyle = grad
    ctx.fillRect(x, y, w, h)

    ctx.strokeStyle = '#3c424d'
    ctx.lineWidth = 2
    ctx.strokeRect(x + 1, y + 1, w - 2, h - 2)

    const cx = x + w / 2
    const cy = y + h * 0.94
    const r = Math.min(w * 0.45, h * 0.74)

    // Scale arc (-48 deg to +48 deg around vertical -90 deg)
    const startRad = (-90 - 48) * (Math.PI / 180)
    const redRad = (-90 + 18) * (Math.PI / 180)
    const endRad = (-90 + 48) * (Math.PI / 180)

    ctx.beginPath()
    ctx.arc(cx, cy, r, startRad, redRad)
    ctx.strokeStyle = '#1f2937'
    ctx.lineWidth = 2
    ctx.stroke()

    ctx.beginPath()
    ctx.arc(cx, cy, r, redRad, endRad)
    ctx.strokeStyle = '#dc2626'
    ctx.lineWidth = 3
    ctx.stroke()

    ctx.textAlign = 'center'
    ctx.textBaseline = 'middle'
    ctx.font = '600 10px "JetBrains Mono", monospace'
    // Normalized RMS spans -60 to 0 dBFS in the V1 stereo contract.
    for (let i = 0; i <= 16; i++) {
      const deg = -90 - 48 + (i / 16) * 96
      const rad = deg * (Math.PI / 180)
      const isMajor = i % 4 === 0
      const inner = r - (isMajor ? 10 : 5)
      ctx.beginPath()
      ctx.moveTo(cx + Math.cos(rad) * inner, cy + Math.sin(rad) * inner)
      ctx.lineTo(cx + Math.cos(rad) * r, cy + Math.sin(rad) * r)
      ctx.strokeStyle = i >= 11 ? '#dc2626' : '#1f2937'
      ctx.lineWidth = isMajor ? 1.8 : 1
      ctx.stroke()
      if (isMajor) {
        ctx.fillStyle = ctx.strokeStyle
        ctx.fillText(String(-60 + i * 3.75), cx + Math.cos(rad) * (r + 11), cy + Math.sin(rad) * (r + 11))
      }
    }

    ctx.font = `700 ${Math.max(14, Math.round(h * 0.13))}px Georgia, serif`
    ctx.fillStyle = '#1f2937'
    ctx.textAlign = 'center'
    ctx.textBaseline = 'middle'
    ctx.fillText(channel, cx, y + h * 0.24)

    ctx.font = `600 10px "JetBrains Mono", monospace`
    ctx.fillStyle = '#4b5563'
    ctx.fillText('RMS · dBFS', cx, y + h * 0.72)
  }

  private drawNeedle(
    ctx: CanvasRenderingContext2D,
    x: number,
    y: number,
    w: number,
    h: number,
    level: number,
  ): void {
    const cx = x + w / 2
    const cy = y + h * 0.94
    const r = Math.min(w * 0.45, h * 0.74)
    const angle = (-90 - 48 + level * 96) * (Math.PI / 180)

    ctx.save()
    ctx.beginPath()
    ctx.rect(x + 2, y + 2, w - 4, h - 4)
    ctx.clip()

    ctx.beginPath()
    ctx.moveTo(cx, cy)
    ctx.lineTo(cx + Math.cos(angle) * (r * 0.98), cy + Math.sin(angle) * (r * 0.98))
    ctx.strokeStyle = '#111827'
    ctx.lineWidth = 2.2
    ctx.lineCap = 'round'
    ctx.stroke()

    ctx.beginPath()
    ctx.arc(cx, cy, 7, 0, Math.PI * 2)
    ctx.fillStyle = '#1e242d'
    ctx.fill()
    ctx.restore()
  }
}
