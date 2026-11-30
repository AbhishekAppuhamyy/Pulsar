import { useEffect, useRef, useState } from 'react'
import type { Appearance, MusicStyle } from './themes'
import { AudioLines } from 'lucide-react'
import {
  advanceMeter,
  createMeter,
  type SpectrumFrame,
  type SubscribeSpectrum,
} from './spectrum'

export function Analyzer({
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
    const el = canvas.current!
    const ctx = el.getContext('2d')
    if (!ctx || !active) return
    let width = 0,
      height = 0,
      last = 0,
      raf = 0,
      timer = 0
    let frame: SpectrumFrame = { state: 'silence', bands: [] }
    const meters = bank.current
    const palette = getComputedStyle(el)
    const phosphor = palette.getPropertyValue('--phosphor').trim()
    const aqua = palette.getPropertyValue('--aqua').trim()
    const peak = palette.getPropertyValue('--peak').trim()
    const off = palette.getPropertyValue('--segment-off').trim()
    let gradient: CanvasGradient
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
    const rowColors = Array.from({ length: 16 }, (_, j) =>
      style === 'winamp'
        ? j >= 13
          ? peak
          : j >= 9
            ? aqua
            : phosphor
        : j < 8
          ? phosphor
          : aqua,
    )
    function schedule() {
      if (raf || timer) return
      const delay = reduced ? 200 - (performance.now() - last) : 0
      if (delay > 0)
        timer = window.setTimeout(() => {
          timer = 0
          raf = requestAnimationFrame(draw)
        }, delay)
      else raf = requestAnimationFrame(draw)
    }
    function draw(now: number) {
      raf = 0
      const dt = last ? now - last : 40
      last = now
      const pitch = width / 24,
        row = height / 16
      ctx!.clearRect(0, 0, width, height)
      let settling = false
      for (let i = 0; i < 24; i++) {
        const target = frame.state === 'active' ? (frame.bands[i] ?? 0) : 0
        const meter = meters[i]
        const segments = advanceMeter(
          meter,
          target,
          dt,
          now,
          reduced || frame.state === 'unavailable',
        )
        settling ||=
          Math.abs(meter.level - target / 255) > 0.002 || meter.peak > segments
        for (let j = 0; j < 16; j++) {
          ctx!.fillStyle =
            j === meter.peak - 1
              ? peak
              : j < segments
                ? mode === 'gradient' || style === 'alpine'
                  ? gradient
                  : rowColors[j]
                : off
          ctx!.fillRect(
            i * pitch,
            (15 - j) * row,
            Math.max(1, pitch * (1 - channelGap)),
            Math.max(1, row * ledHeight),
          )
        }
      }
      if (!reduced && settling) schedule()
    }
    function resize() {
      width = el.clientWidth
      height = el.clientHeight
      const dpr = window.devicePixelRatio || 1
      el.width = Math.round(width * dpr)
      el.height = Math.round(height * dpr)
      ctx!.setTransform(dpr, 0, 0, dpr, 0, 0)
      gradient = ctx!.createLinearGradient(0, height, 0, 0)
      gradient.addColorStop(0, phosphor)
      gradient.addColorStop(0.7, aqua)
      gradient.addColorStop(1, peak)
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
}
