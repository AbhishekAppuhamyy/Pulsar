import { canvasSize } from './canvasSize'
import type { ColorMode, MusicThemeId } from '../state/appearance'
import {
  segmentIntensity,
  SPECTRUM_BANDS,
  SPECTRUM_SEGMENTS,
} from '../engine/animationEngine'

export interface SpectrumRenderParams {
  theme: Exclude<MusicThemeId, 'analog'>
  mode: ColorMode
  levels: Float32Array
  peaks: Float32Array
}

interface ThemePalette {
  off: string
  low: string
  mid: string
  high: string
  peak: string
  ledHeightRatio: number
  gapRatio: number
  useGradient: boolean
}

function getPalette(
  theme: Exclude<MusicThemeId, 'analog'>,
  mode: ColorMode,
): ThemePalette {
  switch (theme) {
    case 'winamp':
      // Reference B: dark unlit grid, green lower, yellow mid-high, red upper-level
      return {
        off: '#14281F',
        low: '#26DB73',
        mid: '#F4DB46',
        high: '#FF493B',
        peak: '#C7FFE0',
        ledHeightRatio: 0.72,
        gapRatio: 0.14,
        useGradient: mode === 'gradient',
      }
    case 'vintage':
      return {
        off: '#0a1c26',
        low: '#24d8f5',
        mid: '#6ef2ff',
        high: '#aefbff',
        peak: '#e6feff',
        ledHeightRatio: 0.68,
        gapRatio: 0.16,
        useGradient: mode === 'gradient',
      }
    case 'amber':
      return {
        off: '#1d140a',
        low: '#d97706',
        mid: '#f59e0b',
        high: '#fcd34d',
        peak: '#fef3c7',
        ledHeightRatio: 0.52,
        gapRatio: 0.22,
        useGradient: mode === 'gradient',
      }
    case 'alpine':
      return {
        off: '#0c1729',
        low: '#1d7bff',
        mid: '#22d3ee',
        high: '#a3e635',
        peak: '#ecfccb',
        ledHeightRatio: 0.88,
        gapRatio: 0.12,
        useGradient: true,
      }
  }
}

/**
 * High-performance Canvas 2D 24-band spectrum renderer (Phase 6.8).
 * - Pre-renders the 24x20 unlit segment grid once onto an offscreen canvas.
 * - Uses partial segment illumination: intensity = clamp(level * 20 - j, 0, 1).
 * - Renders peak markers at their continuous floating-point vertical positions.
 * - Zero per-frame heap allocations or DOM measurements.
 */
export class SpectrumRenderer {
  private bgCanvas: HTMLCanvasElement
  private bgCtx: CanvasRenderingContext2D | null
  private rowColors: (string | CanvasGradient)[] = []
  private width = 0
  private height = 0
  private dpr = 1
  private cachedKey = ''
  private palette: ThemePalette = getPalette('winamp', 'original')
  private pitch = 0
  private row = 0
  private barW = 1
  private barH = 1
  private bottom = 0

  constructor() {
    this.bgCanvas = document.createElement('canvas')
    this.bgCtx = this.bgCanvas.getContext('2d')
  }

  render(canvas: HTMLCanvasElement, params: SpectrumRenderParams): void {
    const ctx = canvas.getContext('2d', { alpha: true })
    if (!ctx) return

    const { width: nextW, height: nextH } = canvasSize(canvas)
    if (nextW <= 0 || nextH <= 0) return

    const nextDpr = Math.min(window.devicePixelRatio || 1, 2)
    const pixelW = Math.round(nextW * nextDpr)
    const pixelH = Math.round(nextH * nextDpr)
    const key = `${params.theme}:${params.mode}`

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
      this.palette = getPalette(params.theme, params.mode)
      if (canvas.width !== pixelW) canvas.width = pixelW
      if (canvas.height !== pixelH) canvas.height = pixelH
      ctx.setTransform(nextDpr, 0, 0, nextDpr, 0, 0)
      this.rebuildCache(ctx, pixelW, pixelH)
    }

    ctx.clearRect(0, 0, this.width, this.height)
    if (this.bgCanvas.width > 0 && this.bgCanvas.height > 0) {
      ctx.drawImage(this.bgCanvas, 0, 0, this.width, this.height)
    }

    const { levels, peaks } = params
    const pal = this.palette
    const pitch = this.pitch
    const row = this.row
    const barW = this.barW
    const barH = this.barH
    // 1. Solid full segments (intensity === 1) + partial top segment (0 < intensity < 1)
    for (let i = 0; i < SPECTRUM_BANDS; i++) {
      const level = levels[i]
      if (level <= 0) continue
      const x = i * pitch + 1
      const maxRow = Math.min(SPECTRUM_SEGMENTS, Math.ceil(level * SPECTRUM_SEGMENTS))

      for (let j = 0; j < maxRow; j++) {
        const intensity = segmentIntensity(level, j, SPECTRUM_SEGMENTS)
        ctx.globalAlpha = intensity
        ctx.fillStyle = this.rowColors[j]
        ctx.fillRect(x, this.bottom - j * row, barW, barH)
      }
    }

    // 2. Continuous floating-point peak markers (never snapped to integer rows)
    ctx.globalAlpha = 1
    ctx.fillStyle = pal.peak
    const peakH = 2
    for (let i = 0; i < SPECTRUM_BANDS; i++) {
      const p = peaks[i]
      if (p <= 0.01) continue
      const y = Math.max(0, this.bottom + barH - p * SPECTRUM_SEGMENTS * row)
      ctx.fillRect(i * pitch + 1, y, barW, peakH)
    }
  }

  private rebuildCache(
    mainCtx: CanvasRenderingContext2D,
    pixelW: number,
    pixelH: number,
  ): void {
    const pal = this.palette
    this.pitch = this.width / SPECTRUM_BANDS
    this.row = Math.max(1, this.height - 10) / SPECTRUM_SEGMENTS
    this.barW = this.cachedKey.startsWith('winamp:') ? Math.max(1, this.pitch - 3) : Math.max(1, this.pitch * (1 - pal.gapRatio))
    this.barH = this.row * pal.ledHeightRatio
    this.bottom = this.height - this.barH - 2

    if (this.bgCtx) {
      this.bgCanvas.width = pixelW
      this.bgCanvas.height = pixelH
      this.bgCtx.setTransform(this.dpr, 0, 0, this.dpr, 0, 0)
      this.bgCtx.clearRect(0, 0, this.width, this.height)
      this.bgCtx.fillStyle = pal.off
      for (let i = 0; i < SPECTRUM_BANDS; i++) {
        const x = i * this.pitch + 1
        for (let j = 0; j < SPECTRUM_SEGMENTS; j++) {
          this.bgCtx.fillRect(x, this.bottom - j * this.row, this.barW, this.barH)
        }
      }
    }

    const grad = mainCtx.createLinearGradient(0, this.height, 0, 0)
    grad.addColorStop(0, pal.low)
    grad.addColorStop(0.68, pal.mid)
    grad.addColorStop(1, pal.high)
    this.rowColors = Array.from({ length: SPECTRUM_SEGMENTS }, (_, j) => {
      if (pal.useGradient) return grad
      if (this.cachedKey.startsWith('winamp:')) return j >= 17 ? pal.high : j >= 13 ? pal.mid : pal.low
      return j >= 16 ? pal.high : j >= 10 ? pal.mid : pal.low
    })
  }
}
