import { canvasSize } from './canvasSize'
import type { ColorMode, PerformanceThemeId } from '../state/appearance'
import { clamp } from '../engine/animationEngine'

export interface GaugeRenderParams {
  theme: PerformanceThemeId
  mode: ColorMode
  isGpu: boolean
  displayValue: number
  actualValue: number | null
}

const START_DEG = 135
const SWEEP_DEG = 270
const DEG_TO_RAD = Math.PI / 180

function valToRad(v: number): number {
  return (START_DEG + (clamp(v, 0, 100) / 100) * SWEEP_DEG) * DEG_TO_RAD
}

function isRoundTheme(theme: PerformanceThemeId): boolean {
  return (
    theme === 'defi' ||
    theme === 'classic' ||
    theme === 'jdm' ||
    theme === 'chrono'
  )
}

/**
 * High-craft Canvas 2D automotive gauge renderer with offscreen static face caching.
 * Static bezels, faces, graduations, and markings are rendered ONCE per resize/theme change
 * and blitted in a single drawImage call; per-frame work draws only dynamic needle/bars/value.
 */
export class GaugeRenderer {
  private staticCanvas: HTMLCanvasElement
  private staticCtx: CanvasRenderingContext2D | null
  private width = 0
  private height = 0
  private dpr = 1
  private cachedKey = ''

  constructor() {
    this.staticCanvas = document.createElement('canvas')
    this.staticCtx = this.staticCanvas.getContext('2d')
  }

  render(canvas: HTMLCanvasElement, params: GaugeRenderParams): void {
    const ctx = canvas.getContext('2d', { alpha: true })
    if (!ctx) return

    const { width: nextW, height: nextH } = canvasSize(canvas)
    if (nextW <= 0 || nextH <= 0) return

    const nextDpr = Math.min(window.devicePixelRatio || 1, 2)
    const pixelW = Math.round(nextW * nextDpr)
    const pixelH = Math.round(nextH * nextDpr)
    const key = `${params.theme}:${params.mode}:${params.isGpu ? 1 : 0}`

    if (
      nextW !== this.width ||
      nextH !== this.height ||
      nextDpr !== this.dpr ||
      canvas.width !== pixelW ||
      canvas.height !== pixelH ||
      key !== this.cachedKey
    ) {
      this.width = nextW
      this.height = nextH
      this.dpr = nextDpr
      this.cachedKey = key
      if (canvas.width !== pixelW) canvas.width = pixelW
      if (canvas.height !== pixelH) canvas.height = pixelH
      ctx.setTransform(nextDpr, 0, 0, nextDpr, 0, 0)
      this.rebuildStaticFace(pixelW, pixelH, params)
    }

    ctx.clearRect(0, 0, this.width, this.height)
    if (this.staticCanvas.width > 0 && this.staticCanvas.height > 0) {
      ctx.drawImage(this.staticCanvas, 0, 0, this.width, this.height)
    }

    if (isRoundTheme(params.theme)) {
      this.drawRoundDynamic(ctx, params)
    } else if (params.theme === 'digital') {
      this.drawDigitalDynamic(ctx, params)
    } else if (params.theme === 'formula') {
      this.drawFormulaDynamic(ctx, params)
    } else {
      this.drawCyberDynamic(ctx, params)
    }
  }

  private rebuildStaticFace(
    pixelW: number,
    pixelH: number,
    params: GaugeRenderParams,
  ): void {
    const ctx = this.staticCtx
    if (!ctx) return
    this.staticCanvas.width = pixelW
    this.staticCanvas.height = pixelH
    ctx.setTransform(this.dpr, 0, 0, this.dpr, 0, 0)
    ctx.clearRect(0, 0, this.width, this.height)

    if (isRoundTheme(params.theme)) {
      this.drawRoundStatic(ctx, params)
    } else if (params.theme === 'digital') {
      this.drawDigitalStatic(ctx)
    } else if (params.theme === 'formula') {
      this.drawFormulaStatic(ctx)
    } else {
      this.drawCyberStatic(ctx)
    }
  }

  /* ===== ROUND AUTOMOTIVE DIALS: Defi Blue & White, Classic, JDM, Sport Chrono ===== */
  private drawRoundStatic(
    ctx: CanvasRenderingContext2D,
    params: GaugeRenderParams,
  ): void {
    const cx = this.width / 2
    const cy = this.height * 0.51
    const r = Math.min(this.width, this.height) * 0.455
    const { theme } = params

    // 1. Machined outer metallic bezel
    const bezelGrad = ctx.createLinearGradient(cx - r, cy - r, cx + r, cy + r)
    if (theme === 'chrono') {
      bezelGrad.addColorStop(0, '#9aa3b2')
      bezelGrad.addColorStop(0.3, '#2d333d')
      bezelGrad.addColorStop(0.6, '#7b8494')
      bezelGrad.addColorStop(1, '#1e232b')
    } else if (theme === 'defi') {
      bezelGrad.addColorStop(0, '#5a6578')
      bezelGrad.addColorStop(0.35, '#1e2430')
      bezelGrad.addColorStop(0.65, '#454D56')
      bezelGrad.addColorStop(1, '#151a22')
    } else if (theme === 'jdm') {
      bezelGrad.addColorStop(0, '#3a3d45')
      bezelGrad.addColorStop(0.5, '#15171c')
      bezelGrad.addColorStop(1, '#2a2d34')
    } else {
      bezelGrad.addColorStop(0, '#2a415e')
      bezelGrad.addColorStop(0.5, '#0d1929')
      bezelGrad.addColorStop(1, '#1e344e')
    }

    ctx.beginPath()
    ctx.arc(cx, cy, r, 0, Math.PI * 2)
    ctx.fillStyle = bezelGrad
    ctx.fill()

    // 2. Inner recessed dial face
    const faceR = r * 0.935
    const faceGrad = ctx.createRadialGradient(
      cx,
      cy - faceR * 0.08,
      faceR * 0.05,
      cx,
      cy,
      faceR,
    )
    if (theme === 'defi') {
      // Reference A: actual porcelain WHITE dial face
      faceGrad.addColorStop(0, '#ffffff')
      faceGrad.addColorStop(0.78, '#EDF1F4')
      faceGrad.addColorStop(0.94, '#e1eaf6')
      faceGrad.addColorStop(1, '#A8B4C0')
    } else if (theme === 'jdm') {
      faceGrad.addColorStop(0, '#14161b')
      faceGrad.addColorStop(0.85, '#0b0c10')
      faceGrad.addColorStop(1, '#060709')
    } else if (theme === 'chrono') {
      faceGrad.addColorStop(0, '#1a1d24')
      faceGrad.addColorStop(0.85, '#101217')
      faceGrad.addColorStop(1, '#090b0e')
    } else {
      faceGrad.addColorStop(0, '#0d1b2e')
      faceGrad.addColorStop(0.85, '#07111f')
      faceGrad.addColorStop(1, '#040a13')
    }

    ctx.beginPath()
    ctx.arc(cx, cy, faceR, 0, Math.PI * 2)
    ctx.fillStyle = faceGrad
    ctx.fill()

    // 3. Theme-specific perimeter illumination ring
    if (theme === 'defi') {
      // Reference A: thin luminous blue outer ring
      ctx.beginPath()
      ctx.arc(cx, cy, faceR - r * 0.018, 0, Math.PI * 2)
      ctx.strokeStyle = '#3585CF'
      ctx.lineWidth = Math.max(2, r * 0.032)
      ctx.stroke()

      ctx.beginPath()
      ctx.arc(cx, cy, faceR - r * 0.042, 0, Math.PI * 2)
      ctx.strokeStyle = 'rgba(56, 165, 255, 0.35)'
      ctx.lineWidth = Math.max(1, r * 0.012)
      ctx.stroke()
    } else if (theme === 'chrono') {
      ctx.beginPath()
      ctx.arc(cx, cy, faceR * 0.56, 0, Math.PI * 2)
      ctx.strokeStyle = 'rgba(246, 211, 45, 0.22)'
      ctx.lineWidth = 1.2
      ctx.stroke()
    } else if (theme === 'jdm') {
      ctx.beginPath()
      ctx.arc(cx, cy, faceR - 2, 0, Math.PI * 2)
      ctx.strokeStyle = 'rgba(239, 35, 60, 0.35)'
      ctx.lineWidth = 1.5
      ctx.stroke()
    }

    // 4. Static background arc track
    const arcR = r * 0.81
    ctx.beginPath()
    ctx.arc(cx, cy, arcR, valToRad(0), valToRad(100))
    ctx.strokeStyle =
      theme === 'defi'
        ? '#d9e5f5'
        : theme === 'jdm'
          ? '#23262e'
          : theme === 'chrono'
            ? '#272b34'
            : '#142a44'
    ctx.lineWidth = Math.max(2, r * 0.032)
    ctx.lineCap = 'butt'
    ctx.stroke()

    // 5. 51 Calibrated measurement ticks (0..100 in steps of 2)
    for (let i = 0; i <= 50; i++) {
      const pct = i * 2
      const angle = valToRad(pct)
      const isMajor = i % (theme === 'defi' ? 5 : 10) === 0
      const isMid = i % 5 === 0
      const outer = r * 0.84
      const inner = isMajor ? r * 0.69 : isMid ? r * 0.74 : r * 0.785

      const cos = Math.cos(angle)
      const sin = Math.sin(angle)

      ctx.beginPath()
      ctx.moveTo(cx + cos * inner, cy + sin * inner)
      ctx.lineTo(cx + cos * outer, cy + sin * outer)

      if (theme === 'defi') {
        ctx.strokeStyle = '#183C60'
        ctx.lineWidth = isMajor ? 2.4 : 1.1
      } else if (pct >= 90) {
        ctx.strokeStyle = '#ef4444'
        ctx.lineWidth = isMajor ? 2.6 : 1.8
      } else if (pct >= 80) {
        ctx.strokeStyle = '#f59e0b'
        ctx.lineWidth = isMajor ? 2.4 : 1.6

      } else if (theme === 'jdm') {
        ctx.strokeStyle = isMajor ? '#f8fafc' : isMid ? '#cbd5e1' : '#525866'
        ctx.lineWidth = isMajor ? 2.5 : isMid ? 1.6 : 1.1
      } else if (theme === 'chrono') {
        ctx.strokeStyle = isMajor ? '#f6d32d' : isMid ? '#d1d5db' : '#5b6270'
        ctx.lineWidth = isMajor ? 2.2 : isMid ? 1.5 : 1.0
      } else {
        ctx.strokeStyle = isMajor ? '#c8e4ff' : isMid ? '#6aa7d8' : '#335578'
        ctx.lineWidth = isMajor ? 2.2 : isMid ? 1.5 : 1.0
      }
      ctx.stroke()
    }

    // 6. Scale numbers (0, 20, 40, 60, 80, 100)
    const numR = r * 0.57
    const fontSize = Math.max(9, Math.round(r * 0.125))
    ctx.font = `700 ${fontSize}px "JetBrains Mono", monospace`
    ctx.textAlign = 'center'
    ctx.textBaseline = 'middle'
    ctx.fillStyle =
      theme === 'defi'
        ? '#183C60'
        : theme === 'jdm'
          ? '#f1f5f9'
          : theme === 'chrono'
            ? '#e5e7eb'
            : '#a9cce8'

    for (const v of [0, 20, 40, 60, 80, 100]) {
      const a = valToRad(v)
      ctx.fillText(String(v), cx + Math.cos(a) * numR, cy + Math.sin(a) * numR)
    }

    // 7. Subtle unit label
    const subSize = Math.max(8, Math.round(r * 0.088))
    ctx.font = `600 ${subSize}px "JetBrains Mono", monospace`
    ctx.fillStyle =
      theme === 'defi'
        ? '#45689c'
        : theme === 'chrono'
          ? '#9ca3af'
          : '#6f8ba8'
    ctx.fillText('LOAD %', cx, cy + r * 0.64)
  }

  private drawRoundDynamic(
    ctx: CanvasRenderingContext2D,
    params: GaugeRenderParams,
  ): void {
    const cx = this.width / 2
    const cy = this.height * 0.51
    const r = Math.min(this.width, this.height) * 0.455
    const { theme, mode, isGpu, displayValue, actualValue } = params
    const isUnavailable = actualValue === null
    const val = clamp(displayValue, 0, 100)

    // 1. Dynamic progress arc
    if (theme !== 'defi' && !isUnavailable && val > 0.1) {
      const arcR = r * 0.81
      ctx.beginPath()
      ctx.arc(cx, cy, arcR, valToRad(0), valToRad(val))
      if (mode === 'gradient') {
        const g = ctx.createLinearGradient(cx - arcR, cy, cx + arcR, cy)
        g.addColorStop(0, '#0b66ff')
        g.addColorStop(1, '#38bdf8')
        ctx.strokeStyle = g
      } else if (val >= 95) {
        ctx.strokeStyle = '#ef4444'
      } else if (val >= 80) {
        ctx.strokeStyle = '#f59e0b'

      } else if (theme === 'jdm') {
        ctx.strokeStyle = '#ef233c'
      } else if (theme === 'chrono') {
        ctx.strokeStyle = '#f6d32d'
      } else {
        ctx.strokeStyle = isGpu ? '#38bdf8' : '#28a9ff'
      }
      ctx.lineWidth = Math.max(2.4, r * 0.036)
      ctx.stroke()
    }

    // 2. Large crisp utilization readout in lower dial center
    const numSize = Math.max(18, Math.round(r * 0.34))
    ctx.font = `700 ${numSize}px "JetBrains Mono", monospace`
    ctx.textAlign = 'center'
    ctx.textBaseline = 'middle'
    const text = isUnavailable ? '—' : String(Math.round(actualValue))
    ctx.fillStyle = isUnavailable
      ? '#64748b'
      : theme === 'defi'
        ? '#163E68'
        : '#f1f7ff'
    ctx.fillText(text, cx, cy + r * 0.43)

    // 3. Mechanical tapered needle (full floating-point angle, zero quantization)
    if (!isUnavailable) {
      const angle = valToRad(val)
      ctx.save()
      ctx.translate(cx, cy)
      ctx.rotate(angle)

      const tail = -r * 0.16
      const tip = r * 0.77
      const baseHalf = Math.max(2.2, r * 0.036)

      // Subtle shadow offset for physical depth
      ctx.beginPath()
      ctx.moveTo(tail, -baseHalf + 1.2)
      ctx.lineTo(tip, 1.2)
      ctx.lineTo(tail, baseHalf + 1.2)
      ctx.closePath()
      ctx.fillStyle = 'rgba(0, 0, 0, 0.28)'
      ctx.fill()

      // Main needle body
      ctx.beginPath()
      ctx.moveTo(tail, -baseHalf)
      ctx.lineTo(tip, -0.7)
      ctx.lineTo(tip + r * 0.03, 0)
      ctx.lineTo(tip, 0.7)
      ctx.lineTo(tail, baseHalf)
      ctx.closePath()
      ctx.fillStyle =
        theme === 'defi'
          ? '#136ED4'
          : theme === 'jdm'
            ? '#ef233c'
            : theme === 'chrono'
              ? '#f6d32d'
              : isGpu
                ? '#38bdf8'
                : '#28a9ff'
      ctx.fill()

      // Center luminous needle spine
      ctx.beginPath()
      ctx.moveTo(tail * 0.4, 0)
      ctx.lineTo(tip * 0.94, 0)
      ctx.strokeStyle =
        theme === 'defi'
          ? '#7ec8ff'
          : theme === 'jdm'
            ? '#ff9ea8'
            : theme === 'chrono'
              ? '#fff7c2'
              : '#bae6fd'
      ctx.lineWidth = Math.max(1, r * 0.012)
      ctx.stroke()

      ctx.restore()
    }

    // 4. Clean 3D central needle hub
    const hubR = Math.max(6, r * 0.105)
    if (theme === 'defi') {
      ctx.beginPath()
      ctx.arc(cx, cy, hubR * 0.8, 0, Math.PI * 2)
      ctx.fillStyle = '#263D52'
      ctx.fill()
      return
    }
    const hubGrad = ctx.createRadialGradient(
      cx - hubR * 0.25,
      cy - hubR * 0.25,
      hubR * 0.1,
      cx,
      cy,
      hubR,
    )
    hubGrad.addColorStop(0, '#6d7a8e')
    hubGrad.addColorStop(0.55, '#1d2634')
    hubGrad.addColorStop(1, '#090d14')

    ctx.beginPath()
    ctx.arc(cx, cy, hubR, 0, Math.PI * 2)
    ctx.fillStyle = hubGrad
    ctx.fill()
    ctx.strokeStyle = '#4b5563'
    ctx.lineWidth = 1.2
    ctx.stroke()

    ctx.beginPath()
    ctx.arc(cx, cy, hubR * 0.3, 0, Math.PI * 2)
    ctx.fillStyle = '#cbd5e1'
    ctx.fill()


  }

  /* ===== M DIGITAL (Angular Motorsport HUD) ===== */
  private drawDigitalStatic(ctx: CanvasRenderingContext2D): void {
    const w = this.width
    const h = this.height
    const padX = w * 0.08
    const topY = h * 0.22
    const botY = h * 0.78

    // Slanted motorsport frame
    ctx.beginPath()
    ctx.moveTo(padX, botY)
    ctx.lineTo(padX + w * 0.16, topY)
    ctx.lineTo(w - padX, topY)
    ctx.lineTo(w - padX, topY + h * 0.16)
    ctx.lineTo(padX + w * 0.2, topY + h * 0.16)
    ctx.lineTo(padX + w * 0.06, botY)
    ctx.closePath()
    ctx.fillStyle = '#111a2b'
    ctx.fill()
    ctx.strokeStyle = '#253959'
    ctx.lineWidth = 1.5
    ctx.stroke()

    // Scale ticks along bottom rail
    ctx.strokeStyle = '#364d70'
    ctx.lineWidth = 1.2
    for (let i = 0; i <= 20; i++) {
      const x = padX + w * 0.14 + (i / 20) * (w - padX * 2 - w * 0.14)
      const tall = i % 5 === 0
      ctx.beginPath()
      ctx.moveTo(x, botY)
      ctx.lineTo(x, botY - (tall ? 10 : 5))
      ctx.stroke()
    }
  }

  private drawDigitalDynamic(
    ctx: CanvasRenderingContext2D,
    params: GaugeRenderParams,
  ): void {
    const w = this.width
    const h = this.height
    const padX = w * 0.08
    const topY = h * 0.22
    const botY = h * 0.78
    const frac = params.actualValue === null ? 0 : clamp(params.displayValue / 100, 0, 1)

    // Illuminated angular bar
    if (frac > 0.005) {
      const barStartX = padX + w * 0.17
      const barW = (w - padX - barStartX) * frac
      const g = ctx.createLinearGradient(barStartX, 0, w - padX, 0)
      g.addColorStop(0, '#1d7bff')
      g.addColorStop(0.75, '#38bdf8')
      g.addColorStop(1, '#e11d48')
      ctx.fillStyle = g
      ctx.fillRect(barStartX, topY + 2, barW, h * 0.16 - 4)
    }

    // Large crisp numeric readout
    const numSize = Math.max(28, Math.round(Math.min(w, h) * 0.28))
    ctx.font = `700 ${numSize}px "JetBrains Mono", monospace`
    ctx.textAlign = 'center'
    ctx.textBaseline = 'middle'
    ctx.fillStyle = params.actualValue === null ? '#64748b' : '#eff6ff'
    ctx.fillText(
      params.actualValue === null ? '—' : `${Math.round(params.actualValue)}%`,
      w * 0.56,
      (topY + botY) * 0.54,
    )
  }

  /* ===== FORMULA RACING (F1 Segmented LED Shift Bar) ===== */
  private drawFormulaStatic(ctx: CanvasRenderingContext2D): void {
    const w = this.width
    const h = this.height
    const padX = w * 0.07
    const barY = h * 0.64
    const barH = Math.max(14, h * 0.15)
    const count = 24
    const pitch = (w - padX * 2) / count
    const segW = Math.max(2, pitch * 0.78)

    ctx.fillStyle = '#181e28'
    for (let i = 0; i < count; i++) {
      ctx.fillRect(padX + i * pitch, barY, segW, barH)
    }

    ctx.font = `600 10px "JetBrains Mono", monospace`
    ctx.fillStyle = '#64748b'
    ctx.textAlign = 'left'
    ctx.fillText('0%', padX, barY + barH + 14)
    ctx.textAlign = 'center'
    ctx.fillText('50%', w / 2, barY + barH + 14)
    ctx.textAlign = 'right'
    ctx.fillText('100%', w - padX, barY + barH + 14)
  }

  private drawFormulaDynamic(
    ctx: CanvasRenderingContext2D,
    params: GaugeRenderParams,
  ): void {
    const w = this.width
    const h = this.height
    const padX = w * 0.07
    const barY = h * 0.64
    const barH = Math.max(14, h * 0.15)
    const count = 24
    const pitch = (w - padX * 2) / count
    const segW = Math.max(2, pitch * 0.78)
    const level = params.actualValue === null ? 0 : clamp(params.displayValue / 100, 0, 1)

    for (let i = 0; i < count; i++) {
      const intensity = clamp(level * count - i, 0, 1)
      if (intensity <= 0.01) continue
      ctx.globalAlpha = intensity
      ctx.fillStyle = i >= 21 ? '#ef4444' : i >= 16 ? '#eab308' : '#22c55e'
      ctx.fillRect(padX + i * pitch, barY, segW, barH)
    }
    ctx.globalAlpha = 1

    const numSize = Math.max(30, Math.round(Math.min(w, h) * 0.31))
    ctx.font = `700 ${numSize}px "JetBrains Mono", monospace`
    ctx.textAlign = 'center'
    ctx.textBaseline = 'middle'
    ctx.fillStyle = params.actualValue === null ? '#64748b' : '#f8fafc'
    ctx.fillText(
      params.actualValue === null ? '—' : `${Math.round(params.actualValue)}%`,
      w / 2,
      h * 0.34,
    )
  }

  /* ===== CYBERPUNK (Octagonal Aircraft HUD) ===== */
  private drawCyberStatic(ctx: CanvasRenderingContext2D): void {
    const w = this.width
    const h = this.height
    const cx = w / 2
    const cy = h * 0.52
    const rx = Math.min(w, h) * 0.44
    const ry = rx * 0.78
    const c = rx * 0.28

    ctx.beginPath()
    ctx.moveTo(cx - rx + c, cy - ry)
    ctx.lineTo(cx + rx - c, cy - ry)
    ctx.lineTo(cx + rx, cy - ry + c)
    ctx.lineTo(cx + rx, cy + ry - c)
    ctx.lineTo(cx + rx - c, cy + ry)
    ctx.lineTo(cx - rx + c, cy + ry)
    ctx.lineTo(cx - rx, cy + ry - c)
    ctx.lineTo(cx - rx, cy - ry + c)
    ctx.closePath()
    ctx.fillStyle = '#0c0716'
    ctx.fill()
    ctx.strokeStyle = '#2d1c4d'
    ctx.lineWidth = 2
    ctx.stroke()

    // Base HUD load bar
    const barW = rx * 1.44
    ctx.fillStyle = '#1c1230'
    ctx.fillRect(cx - barW / 2, cy + ry * 0.35, barW, 8)
  }

  private drawCyberDynamic(
    ctx: CanvasRenderingContext2D,
    params: GaugeRenderParams,
  ): void {
    const w = this.width
    const h = this.height
    const cx = w / 2
    const cy = h * 0.52
    const rx = Math.min(w, h) * 0.44
    const ry = rx * 0.78
    const frac = params.actualValue === null ? 0 : clamp(params.displayValue / 100, 0, 1)

    const barW = rx * 1.44
    if (frac > 0.005) {
      const g = ctx.createLinearGradient(cx - barW / 2, 0, cx + barW / 2, 0)
      g.addColorStop(0, '#00f0ff')
      g.addColorStop(1, '#ff2a85')
      ctx.fillStyle = g
      ctx.fillRect(cx - barW / 2, cy + ry * 0.35, barW * frac, 8)
    }

    const numSize = Math.max(26, Math.round(Math.min(w, h) * 0.27))
    ctx.font = `700 ${numSize}px "JetBrains Mono", monospace`
    ctx.textAlign = 'center'
    ctx.textBaseline = 'middle'
    ctx.fillStyle = params.actualValue === null ? '#64748b' : '#00f0ff'
    ctx.fillText(
      params.actualValue === null ? '—' : `${Math.round(params.actualValue)}%`,
      cx,
      cy - ry * 0.08,
    )
  }
}
