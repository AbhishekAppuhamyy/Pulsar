import { describe, expect, it, vi } from 'vitest'
import { AnimationEngine } from '../engine/animationEngine'
import { GaugeRenderer } from '../renderers/gaugeRenderer'
import { SpectrumRenderer } from '../renderers/spectrumRenderer'
import { generateReferenceSpectrum, referenceAnalyzer, createGaugeState, updateGauge, setGaugeTarget, gaugeAngle } from './referenceMotion'

function canvasRecorder() {
  const marks: unknown[][] = []
  const context = {
    globalAlpha: 1, fillStyle: '', clearRect() {}, setTransform() {}, drawImage() {},
    createLinearGradient: () => ({ addColorStop() {} }),
    fillRect(x: number, y: number, w: number, h: number) {
      if (this.fillStyle !== '#14281F') marks.push([x, y, w, h, this.fillStyle, this.globalAlpha])
    },
  }
  const canvas = { clientWidth: 288, clientHeight: 130, width: 0, height: 0, getContext: () => context }
  return { marks, ctx: context as unknown as CanvasRenderingContext2D, canvas: canvas as unknown as HTMLCanvasElement }
}

describe('approved motion comparison', () => {
  it('holds the gauge on a zero-time frame and matches the reference sweep', () => {
    const engine = new AnimationEngine()
    const reference = createGaugeState()
    for (const target of [0, 100, 15]) {
      setGaugeTarget(reference, target)
      engine.setPerformanceTargets(target, target, null)
      for (const dt of [0, 6, 12, 17, 50]) {
        engine.stepPerformance(dt, false)
        expect(engine.perf.cpuDisplay).toBe(updateGauge(reference, dt))
      }
    }
  })

  it.each([60, 120, 165])('paints the reference Defi angle at %i Hz with a 1 Hz sensor', hz => {
    const angles: number[] = []
    const gradient = () => ({ addColorStop() {} })
    const context = new Proxy({
      rotate: (angle: number) => angles.push(angle),
      createLinearGradient: gradient,
      createRadialGradient: gradient,
    }, { get: (target, key) => Reflect.get(target, key) ?? (() => {}) })
    const makeCanvas = () => ({
      ...canvasRecorder().canvas, getContext: () => context,
    }) as unknown as HTMLCanvasElement
    vi.stubGlobal('document', { createElement: makeCanvas })
    vi.stubGlobal('window', { devicePixelRatio: 1 })
    try {
      const canvas = makeCanvas()
      const renderer = new GaugeRenderer()
      const engine = new AnimationEngine()
      const oracle = createGaugeState()
      for (const target of [0, 100, 10]) {
        setGaugeTarget(oracle, target)
        engine.setPerformanceTargets(target, null, null)
        for (let i = 0; i < hz; i++) {
          const dt = 1000 / hz
          engine.stepPerformance(dt, false)
          renderer.render(canvas, {
            theme: 'defi', mode: 'original', isGpu: false,
            actualValue: target, displayValue: engine.perf.cpuDisplay,
          })
          expect(angles.at(-1)).toBeCloseTo(gaugeAngle(updateGauge(oracle, dt)) * Math.PI / 180, 12)
        }
      }
    } finally {
      vi.unstubAllGlobals()
    }
  })

  it.each([60, 120, 165])('matches normalized levels, peaks and painted Winamp LEDs at %i Hz', hz => {
    const engine = new AnimationEngine()
    const ref = referenceAnalyzer()
    const signal = new Float32Array(24)
    const reference = canvasRecorder()
    const actual = canvasRecorder()
    vi.stubGlobal('window', { devicePixelRatio: 1 })
    vi.stubGlobal('document', { createElement: () => canvasRecorder().canvas })
    try {
      const renderer = new SpectrumRenderer()
      let lastSample = -1
      let previous = 0
      for (let frame = 0; frame <= hz * 2; frame++) {
        const now = frame * 1000 / hz
        const sample = Math.floor(now / 40)
        if (sample !== lastSample) {
          generateReferenceSpectrum(sample * 40, signal, sample < 25)
          // A controlled byte-valued transient exercises full-scale colors and peak decay.
          if (sample >= 25 && sample < 30) {
            for (let i = 0; i < 24; i++) signal[i] = (255 - i * 7) / 255
          }
          ref.setSpectrumFrame(signal)
          engine.setSpectrumFrame('active', Array.from(signal, value => value * 255), now)
          lastSample = sample
        }
        ref.renderSpectrum(now, reference.ctx, 288, 130)
        engine.stepSpectrum(now - previous, now, false)
        renderer.render(actual.canvas, { theme: 'winamp', mode: 'original', ...engine.spectrum })
        expect(engine.spectrum.levels).toEqual(ref.levels)
        expect(engine.spectrum.peaks).toEqual(ref.peaks)
        // Band columns never overlap. The cache renderer batches the peak pass.
        if (frame % 10 === 1) {
          const byColumn = (a: unknown[], b: unknown[]) => Number(a[0]) - Number(b[0])
          expect(actual.marks.sort(byColumn)).toEqual(reference.marks.sort(byColumn))
        }
        reference.marks.length = actual.marks.length = 0
        previous = now
      }
    } finally {
      vi.unstubAllGlobals()
    }
  })
})
