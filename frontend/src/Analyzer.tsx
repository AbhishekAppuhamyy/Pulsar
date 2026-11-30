import { memo, useEffect, useRef, useState } from 'react'
import type { Appearance, MusicStyle } from './themes'
import { AudioLines } from 'lucide-react'
import {
  advanceSpectrumBank,
  createSpectrumBank,
  setSpectrumTargets,
  SPECTRUM_BANDS,
  type SpectrumFrame,
  type SubscribeSpectrum,
} from './spectrum'

export const Analyzer = memo(function Analyzer({
  style,
  mode,
  subscribe,
  active,
  reduced,
}: {
  style: MusicStyle
  mode: Appearance['mode']
  subscribe: SubscribeSpectrum
  active: boolean
  reduced: boolean
}) {
  const canvas = useRef<HTMLCanvasElement>(null)
  const [unavailable, setUnavailable] = useState(false)
  // Persistent Float32Array animation state (preserved across theme changes).
  const bankRef = useRef(createSpectrumBank())
  const frameStateRef = useRef<SpectrumFrame['state']>('silence')
  const styleRef = useRef(style)
  const modeRef = useRef(mode)
  const reducedRef = useRef(reduced)

  styleRef.current = style
  modeRef.current = mode
  reducedRef.current = reduced

  useEffect(() => {
    const el = canvas.current
    if (!el || !active) return
    const ctx = el.getContext('2d', { alpha: true })
    if (!ctx) return

    const bank = bankRef.current
    let width = 0
    let height = 0
    let dpr = 1
    let last = 0
    let raf = 0
    let timer = 0

    // Offscreen static cache of the 24x16 unlit segment grid (rebuilt only on resize/style change).
    const bgCanvas = document.createElement('canvas')
    const bgCtx = bgCanvas.getContext('2d')

    let phosphor = ''
    let aqua = ''
    let peakColor = ''
    let offColor = ''
    let gradient: CanvasGradient | null = null
    let ledHeight = 0.68
    let channelGap = 0.14
    let useGradient = false
    let isWinamp = false
    let pitch = 0
    let row = 0
    let barW = 1
    let barH = 1

    function readThemeMetrics() {
      const currentStyle = styleRef.current
      const currentMode = modeRef.current
      const palette = getComputedStyle(el!)
      phosphor = palette.getPropertyValue('--phosphor').trim()
      aqua = palette.getPropertyValue('--aqua').trim()
      peakColor = palette.getPropertyValue('--peak').trim()
      offColor = palette.getPropertyValue('--segment-off').trim()
      ledHeight =
        currentStyle === 'alpine'
          ? 0.92
          : currentStyle === 'amber'
            ? 0.46
            : currentStyle === 'winamp'
              ? 0.8
              : 0.68
      channelGap =
        currentStyle === 'amber'
          ? 0.28
          : currentStyle === 'winamp'
            ? 0.07
            : 0.14
      useGradient = currentMode === 'gradient' || currentStyle === 'alpine'
      isWinamp = currentStyle === 'winamp'
    }

    function rebuildStaticGrid() {
      readThemeMetrics()
      pitch = width / SPECTRUM_BANDS
      row = height / 16
      barW = Math.max(1, pitch * (1 - channelGap))
      barH = Math.max(1, row * ledHeight)

      if (bgCtx) {
        bgCanvas.width = el!.width
        bgCanvas.height = el!.height
        bgCtx.setTransform(dpr, 0, 0, dpr, 0, 0)
        bgCtx.clearRect(0, 0, width, height)
        bgCtx.fillStyle = offColor
        for (let i = 0; i < SPECTRUM_BANDS; i++) {
          const x = i * pitch
          for (let j = 0; j < 16; j++) {
            bgCtx.fillRect(x, (15 - j) * row, barW, barH)
          }
        }
      }

      gradient = ctx!.createLinearGradient(0, height, 0, 0)
      gradient.addColorStop(0, phosphor)
      gradient.addColorStop(0.7, aqua)
      gradient.addColorStop(1, peakColor)
    }

    function rowFillFor(j: number): string | CanvasGradient {
      if (useGradient && gradient) return gradient
      if (isWinamp) return j >= 13 ? peakColor : j >= 9 ? aqua : phosphor
      return j < 8 ? phosphor : aqua
    }

    function schedule() {
      if (raf || timer) return
      const delay = reducedRef.current ? 200 - (performance.now() - last) : 0
      if (delay > 0) {
        timer = window.setTimeout(() => {
          timer = 0
          raf = requestAnimationFrame(draw)
        }, delay)
      } else {
        raf = requestAnimationFrame(draw)
      }
    }

    function draw(now: number) {
      raf = 0
      if (width <= 0 || height <= 0) return
      const dt = last ? Math.min(100, Math.max(0, now - last)) : 16.67
      last = now

      const snap = reducedRef.current || frameStateRef.current === 'unavailable'
      const settling = advanceSpectrumBank(bank, dt, now, snap)
      const { levels, peaks } = bank

      // Blit cached static unlit segment grid in a single drawImage call.
      ctx!.clearRect(0, 0, width, height)
      if (bgCtx && bgCanvas.width > 0 && bgCanvas.height > 0) {
        ctx!.drawImage(bgCanvas, 0, 0, width, height)
      }

      // 1. Batch full-intensity lit segments by color (<= 3 fillStyle switches).
      ctx!.globalAlpha = 1
      if (useGradient && gradient) {
        ctx!.fillStyle = gradient
        for (let i = 0; i < SPECTRUM_BANDS; i++) {
          const full = Math.floor(levels[i] * 16)
          if (full <= 0) continue
          const x = i * pitch
          for (let j = 0; j < full; j++) {
            ctx!.fillRect(x, (15 - j) * row, barW, barH)
          }
        }
      } else if (isWinamp) {
        ctx!.fillStyle = phosphor
        for (let i = 0; i < SPECTRUM_BANDS; i++) {
          const lim = Math.min(9, Math.floor(levels[i] * 16))
          if (lim <= 0) continue
          const x = i * pitch
          for (let j = 0; j < lim; j++) {
            ctx!.fillRect(x, (15 - j) * row, barW, barH)
          }
        }
        ctx!.fillStyle = aqua
        for (let i = 0; i < SPECTRUM_BANDS; i++) {
          const lim = Math.min(13, Math.floor(levels[i] * 16))
          if (lim <= 9) continue
          const x = i * pitch
          for (let j = 9; j < lim; j++) {
            ctx!.fillRect(x, (15 - j) * row, barW, barH)
          }
        }
        ctx!.fillStyle = peakColor
        for (let i = 0; i < SPECTRUM_BANDS; i++) {
          const lim = Math.floor(levels[i] * 16)
          if (lim <= 13) continue
          const x = i * pitch
          for (let j = 13; j < lim; j++) {
            ctx!.fillRect(x, (15 - j) * row, barW, barH)
          }
        }
      } else {
        ctx!.fillStyle = phosphor
        for (let i = 0; i < SPECTRUM_BANDS; i++) {
          const lim = Math.min(8, Math.floor(levels[i] * 16))
          if (lim <= 0) continue
          const x = i * pitch
          for (let j = 0; j < lim; j++) {
            ctx!.fillRect(x, (15 - j) * row, barW, barH)
          }
        }
        ctx!.fillStyle = aqua
        for (let i = 0; i < SPECTRUM_BANDS; i++) {
          const lim = Math.floor(levels[i] * 16)
          if (lim <= 8) continue
          const x = i * pitch
          for (let j = 8; j < lim; j++) {
            ctx!.fillRect(x, (15 - j) * row, barW, barH)
          }
        }
      }

      // 2. Partial top-segment illumination for fluid sub-segment motion without losing LED segmentation.
      if (!snap) {
        for (let i = 0; i < SPECTRUM_BANDS; i++) {
          const exact = levels[i] * 16
          const full = Math.floor(exact)
          const frac = exact - full
          if (full < 16 && frac > 0.04) {
            ctx!.globalAlpha = frac
            ctx!.fillStyle = rowFillFor(full)
            ctx!.fillRect(i * pitch, (15 - full) * row, barW, barH)
          }
        }
      }

      // 3. Smooth time-based peak hold caps (continuous floating-point vertical position).
      ctx!.globalAlpha = 1
      ctx!.fillStyle = peakColor
      for (let i = 0; i < SPECTRUM_BANDS; i++) {
        const p = peaks[i]
        if (p > 0.02) {
          const y = (15 - Math.min(15, p * 15)) * row
          ctx!.fillRect(i * pitch, y, barW, barH)
        }
      }

      if (!reducedRef.current && settling) {
        schedule()
      }
    }

    function resize(forceRebuild = false) {
      const nextW = el!.clientWidth
      const nextH = el!.clientHeight
      const nextDpr = Math.min(window.devicePixelRatio || 1, 2)
      const pixelW = Math.round(nextW * nextDpr)
      const pixelH = Math.round(nextH * nextDpr)
      if (
        !forceRebuild &&
        nextW === width &&
        nextH === height &&
        nextDpr === dpr &&
        el!.width === pixelW &&
        el!.height === pixelH
      ) {
        return
      }
      width = nextW
      height = nextH
      dpr = nextDpr
      el!.width = pixelW
      el!.height = pixelH
      ctx!.setTransform(dpr, 0, 0, dpr, 0, 0)
      rebuildStaticGrid()
      schedule()
    }

    const observer = new ResizeObserver(() => resize(false))
    resize(true)
    observer.observe(el)

    let lastUnavailable: boolean | undefined
    const stop = subscribe((next) => {
      frameStateRef.current = next.state
      setSpectrumTargets(bank, next)
      const missing = next.state === 'unavailable'
      if (missing !== lastUnavailable) {
        lastUnavailable = missing
        setUnavailable(missing)
      }
      // Wake persistent loop only if currently idle; never restart an active loop.
      schedule()
    })

    return () => {
      stop()
      observer.disconnect()
      cancelAnimationFrame(raf)
      clearTimeout(timer)
    }
  }, [active, reduced, subscribe, style, mode])

  return (
    <article className="analyzer instrument">
      <div className="scope-title">
        <h2>
          <AudioLines />
          Spectrum analyzer
        </h2>
        <small>24 BANDS</small>
      </div>
      <div className="analyzer-well">
        <canvas
          ref={canvas}
          role="img"
          aria-label="24 audio output bands, bass to treble, with peak hold"
        />
        {unavailable && (
          <span className="no-audio">Audio output unavailable</span>
        )}
      </div>
      <div className="freq">
        {['20 Hz', '100', '500', '2k', '8k', '20 kHz'].map((l) => (
          <span key={l}>{l}</span>
        ))}
      </div>
    </article>
  )
})
