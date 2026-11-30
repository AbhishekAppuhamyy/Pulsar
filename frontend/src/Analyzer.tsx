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

  // Persistent Float32Array animation state (preserved across incoming frames and theme changes).
  const bankRef = useRef(createSpectrumBank())
  const frameStateRef = useRef<SpectrumFrame['state']>('silence')
  const styleRef = useRef(style)
  const modeRef = useRef(mode)
  const reducedRef = useRef(reduced)
  const themeDirtyRef = useRef(true)

  styleRef.current = style
  modeRef.current = mode
  reducedRef.current = reduced

  // Mark static grid dirty when music style or color mode changes — never restarts rAF or subscription.
  useEffect(() => {
    themeDirtyRef.current = true
  }, [style, mode])

  // Incoming audio subscription (updates Float32Array targets in-place; never restarts animation loop).
  useEffect(() => {
    if (!active) return
    let lastUnavailable: boolean | undefined
    const stop = subscribe((next) => {
      frameStateRef.current = next.state
      setSpectrumTargets(bankRef.current, next)
      const missing = next.state === 'unavailable'
      if (missing !== lastUnavailable) {
        lastUnavailable = missing
        setUnavailable(missing)
      }
    })
    return stop
  }, [active, subscribe])

  // Single persistent display-refresh-rate render loop while Now Playing is active.
  // Runs continuously so dt is always a true single-frame delta (~6.06 ms at 165 Hz, ~16.67 ms at 60 Hz)
  // rather than a stale 40-100 ms gap when a new audio frame arrives.
  useEffect(() => {
    const el = canvas.current
    if (!el || !active) return
    const ctx = el.getContext('2d', { alpha: true })
    if (!ctx) return

    const bank = bankRef.current
    const bgCanvas = document.createElement('canvas')
    const bgCtx = bgCanvas.getContext('2d')

    let width = 0
    let height = 0
    let dpr = 1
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
      themeDirtyRef.current = false
      pitch = width / SPECTRUM_BANDS
      row = height / 16
      barW = Math.max(1, pitch * (1 - channelGap))
      barH = Math.max(1, row * ledHeight)

      if (bgCtx && width > 0 && height > 0) {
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

    function ensureSize() {
      const nextW = el!.clientWidth
      const nextH = el!.clientHeight
      const nextDpr = Math.min(window.devicePixelRatio || 1, 2)
      const pixelW = Math.round(nextW * nextDpr)
      const pixelH = Math.round(nextH * nextDpr)
      if (
        nextW !== width ||
        nextH !== height ||
        nextDpr !== dpr ||
        el!.width !== pixelW ||
        el!.height !== pixelH
      ) {
        width = nextW
        height = nextH
        dpr = nextDpr
        el!.width = pixelW
        el!.height = pixelH
        ctx!.setTransform(dpr, 0, 0, dpr, 0, 0)
        rebuildStaticGrid()
      } else if (themeDirtyRef.current) {
        rebuildStaticGrid()
      }
    }

    let last = performance.now()
    let raf = 0
    let timer = 0

    function draw(now: number) {
      ensureSize()
      if (width <= 0 || height <= 0) return

      const dt = Math.min(50, Math.max(0, now - last))
      last = now

      const snap = reducedRef.current || frameStateRef.current === 'unavailable'
      advanceSpectrumBank(bank, dt, now, snap)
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

      // 2. Partial top-segment illumination for fluid sub-segment motion while preserving LED segmentation.
      if (!snap) {
        for (let i = 0; i < SPECTRUM_BANDS; i++) {
          const exact = levels[i] * 16
          const full = Math.floor(exact)
          const frac = exact - full
          if (full < 16 && frac > 0.02) {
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
    }

    const observer = new ResizeObserver(() => ensureSize())
    ensureSize()
    observer.observe(el)

    if (reduced) {
      draw(performance.now())
      timer = window.setInterval(() => draw(performance.now()), 200)
    } else {
      const loop = (now: number) => {
        draw(now)
        raf = requestAnimationFrame(loop)
      }
      raf = requestAnimationFrame(loop)
    }

    return () => {
      observer.disconnect()
      cancelAnimationFrame(raf)
      clearInterval(timer)
    }
  }, [active, reduced])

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
