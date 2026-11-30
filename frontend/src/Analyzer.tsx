import { memo, useEffect, useRef, useState } from 'react'
import type { Appearance, MusicStyle } from './themes'
import { AudioLines } from 'lucide-react'
import {
  advanceMeter,
  createMeter,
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
  const bank = useRef(Array.from({ length: 24 }, createMeter))

  useEffect(() => {
    const el = canvas.current
    if (!el || !active) return
    const ctx = el.getContext('2d', { alpha: true })
    if (!ctx) return

    let width = 0
    let height = 0
    let dpr = 1
    let last = 0
    let raf = 0
    let timer = 0
    let frame: SpectrumFrame = { state: 'silence', bands: [] }
    const meters = bank.current

    // Pre-allocated per-band buffers to avoid any GC churn in the render loop.
    const bandSegments = new Int8Array(24)
    const bandPeaks = new Int8Array(24)

    const palette = getComputedStyle(el)
    const phosphor = palette.getPropertyValue('--phosphor').trim()
    const aqua = palette.getPropertyValue('--aqua').trim()
    const peak = palette.getPropertyValue('--peak').trim()
    const off = palette.getPropertyValue('--segment-off').trim()

    let gradient: CanvasGradient | null = null
    // Offscreen static cache of the 24x16 unlit segment grid (rebuilt only on resize/style change).
    const bgCanvas = document.createElement('canvas')
    const bgCtx = bgCanvas.getContext('2d')

    const ledHeight =
      style === 'alpine'
        ? 0.92
        : style === 'amber'
          ? 0.46
          : style === 'winamp'
            ? 0.8
            : 0.68
    const channelGap =
      style === 'amber' ? 0.28 : style === 'winamp' ? 0.07 : 0.14
    const useGradient = mode === 'gradient' || style === 'alpine'
    const isWinamp = style === 'winamp'

    let pitch = 0
    let row = 0
    let barW = 1
    let barH = 1

    function rebuildStaticGrid() {
      pitch = width / 24
      row = height / 16
      barW = Math.max(1, pitch * (1 - channelGap))
      barH = Math.max(1, row * ledHeight)

      if (bgCtx) {
        bgCanvas.width = el!.width
        bgCanvas.height = el!.height
        bgCtx.setTransform(dpr, 0, 0, dpr, 0, 0)
        bgCtx.clearRect(0, 0, width, height)
        bgCtx.fillStyle = off
        for (let i = 0; i < 24; i++) {
          const x = i * pitch
          for (let j = 0; j < 16; j++) {
            bgCtx.fillRect(x, (15 - j) * row, barW, barH)
          }
        }
      }

      gradient = ctx!.createLinearGradient(0, height, 0, 0)
      gradient.addColorStop(0, phosphor)
      gradient.addColorStop(0.7, aqua)
      gradient.addColorStop(1, peak)
    }

    function schedule() {
      if (raf || timer) return
      const delay = reduced ? 200 - (performance.now() - last) : 0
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
      const dt = last ? Math.min(100, now - last) : 40
      last = now

      const isActive = frame.state === 'active'
      const isUnavailable = frame.state === 'unavailable'
      const snap = reduced || isUnavailable
      let settling = false

      for (let i = 0; i < 24; i++) {
        const target = isActive ? (frame.bands[i] ?? 0) : 0
        const meter = meters[i]
        const segments = advanceMeter(meter, target, dt, now, snap)
        bandSegments[i] = segments
        bandPeaks[i] = meter.peak - 1
        settling ||=
          Math.abs(meter.level - target / 255) > 0.002 || meter.peak > segments
      }

      // Blit cached static unlit segment grid in a single drawImage call.
      ctx!.clearRect(0, 0, width, height)
      if (bgCtx && bgCanvas.width > 0 && bgCanvas.height > 0) {
        ctx!.drawImage(bgCanvas, 0, 0, width, height)
      }

      // Batch lit segments by fillStyle (at most 3-4 fillStyle switches instead of 384).
      if (useGradient && gradient) {
        ctx!.fillStyle = gradient
        for (let i = 0; i < 24; i++) {
          const segs = bandSegments[i]
          if (segs <= 0) continue
          const x = i * pitch
          const peakRow = bandPeaks[i]
          for (let j = 0; j < segs; j++) {
            if (j === peakRow) continue
            ctx!.fillRect(x, (15 - j) * row, barW, barH)
          }
        }
      } else if (isWinamp) {
        // Rows 0..8: phosphor, 9..12: aqua, 13..15: peak
        ctx!.fillStyle = phosphor
        for (let i = 0; i < 24; i++) {
          const lim = Math.min(9, bandSegments[i])
          if (lim <= 0) continue
          const x = i * pitch
          const peakRow = bandPeaks[i]
          for (let j = 0; j < lim; j++) {
            if (j === peakRow) continue
            ctx!.fillRect(x, (15 - j) * row, barW, barH)
          }
        }
        ctx!.fillStyle = aqua
        for (let i = 0; i < 24; i++) {
          const lim = Math.min(13, bandSegments[i])
          if (lim <= 9) continue
          const x = i * pitch
          const peakRow = bandPeaks[i]
          for (let j = 9; j < lim; j++) {
            if (j === peakRow) continue
            ctx!.fillRect(x, (15 - j) * row, barW, barH)
          }
        }
        ctx!.fillStyle = peak
        for (let i = 0; i < 24; i++) {
          const lim = bandSegments[i]
          if (lim <= 13) continue
          const x = i * pitch
          const peakRow = bandPeaks[i]
          for (let j = 13; j < lim; j++) {
            if (j === peakRow) continue
            ctx!.fillRect(x, (15 - j) * row, barW, barH)
          }
        }
      } else {
        // Rows 0..7: phosphor, 8..15: aqua
        ctx!.fillStyle = phosphor
        for (let i = 0; i < 24; i++) {
          const lim = Math.min(8, bandSegments[i])
          if (lim <= 0) continue
          const x = i * pitch
          const peakRow = bandPeaks[i]
          for (let j = 0; j < lim; j++) {
            if (j === peakRow) continue
            ctx!.fillRect(x, (15 - j) * row, barW, barH)
          }
        }
        ctx!.fillStyle = aqua
        for (let i = 0; i < 24; i++) {
          const lim = bandSegments[i]
          if (lim <= 8) continue
          const x = i * pitch
          const peakRow = bandPeaks[i]
          for (let j = 8; j < lim; j++) {
            if (j === peakRow) continue
            ctx!.fillRect(x, (15 - j) * row, barW, barH)
          }
        }
      }

      // Draw peak hold caps in one batch.
      ctx!.fillStyle = peak
      for (let i = 0; i < 24; i++) {
        const peakRow = bandPeaks[i]
        if (peakRow >= 0 && peakRow < 16) {
          ctx!.fillRect(i * pitch, (15 - peakRow) * row, barW, barH)
        }
      }

      if (!reduced && settling) schedule()
    }

    function resize() {
      const nextW = el!.clientWidth
      const nextH = el!.clientHeight
      const nextDpr = Math.min(window.devicePixelRatio || 1, 2)
      const pixelW = Math.round(nextW * nextDpr)
      const pixelH = Math.round(nextH * nextDpr)
      if (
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

    const observer = new ResizeObserver(resize)
    resize()
    observer.observe(el)

    let lastUnavailable: boolean | undefined
    const stop = subscribe((next) => {
      frame = next
      const missing = next.state === 'unavailable'
      if (missing !== lastUnavailable) {
        lastUnavailable = missing
        setUnavailable(missing)
      }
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
