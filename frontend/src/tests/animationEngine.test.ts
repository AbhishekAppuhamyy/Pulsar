import { describe, expect, it } from 'vitest'
import {
  AnimationEngine,
  DEFAULT_ANIMATION_CONFIG,
  expDamp,
  segmentIntensity,
} from '../engine/animationEngine'

describe('Central AnimationEngine (Phase 6.8)', () => {
  it('exponentially damps CPU/GPU consistently across 60 Hz, 120 Hz, and 165 Hz', () => {
    const runAtHz = (hz: number) => {
      const eng = new AnimationEngine()
      eng.setPerformanceTargets(0, 0, 0, 0)
      eng.setPerformanceTargets(100, 80, 60, 0)
      const dt = 1000 / hz
      // Exact 1,000 ms total elapsed time across all three refresh rates
      for (let i = 0; i < hz; i++) eng.stepPerformance(dt, false)
      return {
        cpu: eng.perf.cpuDisplay,
        gpu: eng.perf.gpuDisplay,
        ram: eng.perf.ramDisplay,
      }
    }

    const r60 = runAtHz(60)
    const r120 = runAtHz(120)
    const r165 = runAtHz(165)

    const expectedCpu = 100 * (1 - Math.exp(-1000 / 240))
    expect(r60.cpu).toBeCloseTo(expectedCpu, 6)
    expect(r120.cpu).toBeCloseTo(expectedCpu, 6)
    expect(r165.cpu).toBeCloseTo(expectedCpu, 6)
    expect(r60.gpu).toBeCloseTo(r165.gpu, 6)
    expect(r60.ram).toBeCloseTo(r165.ram, 6)
  })

  it('computes partial segment illumination in [0, 1] without integer stepping', () => {
    expect(segmentIntensity(0.5, 0, 16)).toBe(1)
    expect(segmentIntensity(0.5, 7, 16)).toBe(1)
    expect(segmentIntensity(0.5, 8, 16)).toBe(0)
    expect(segmentIntensity(8.45 / 16, 8, 16)).toBeCloseTo(0.45, 5)
    expect(segmentIntensity(8.45 / 16, 9, 16)).toBe(0)
  })

  it('uses Float32Array 75 ms attack / 200 ms release and 220 ms peak hold with continuous decay', () => {
    const eng = new AnimationEngine()
    expect(eng.spectrum.levels).toBeInstanceOf(Float32Array)
    expect(eng.spectrum.peaks).toBeInstanceOf(Float32Array)
    expect(eng.spectrum.targets).toBeInstanceOf(Float32Array)

    eng.setSpectrumFrame('active', Array(24).fill(255), 0)
    eng.stepSpectrum(DEFAULT_ANIMATION_CONFIG.spectrumAttackMs, 75, false)
    expect(eng.spectrum.levels[0]).toBeCloseTo(1 - Math.exp(-1), 4)

    // Snap to full scale, then drop to silence
    eng.stepSpectrum(0, 1000, true)
    expect(eng.spectrum.peaks[0]).toBeCloseTo(1, 5)

    eng.setSpectrumFrame('silence', [], 1000)
    // Inside 220 ms peak hold
    eng.stepSpectrum(200, 1200, false)
    expect(eng.spectrum.peaks[0]).toBeCloseTo(1, 5)
    expect(eng.spectrum.levels[0]).toBeCloseTo(Math.exp(-1), 3)

    // After 220 ms peak hold expires, peak glides smoothly downward
    eng.stepSpectrum(100, 1300, false)
    expect(eng.spectrum.peaks[0]).toBeLessThan(1)
    expect(eng.spectrum.peaks[0]).toBeGreaterThan(0.85)
  })

  it('smooths independent Left and Right Analog Hi-Fi stereo channels with 70 ms attack / 300 ms release', () => {
    const eng = new AnimationEngine()
    eng.setStereoTargets(1.0, 0.25, 'stereo', false, 0)
    eng.stepStereo(70, false)
    expect(eng.stereo.levels[0]).toBeCloseTo(1 - Math.exp(-1), 4)
    expect(eng.stereo.levels[1]).toBeCloseTo(0.25 * (1 - Math.exp(-1)), 4)
    expect(eng.stereo.levels[0]).toBeGreaterThan(eng.stereo.levels[1] * 3)

    // Release toward silence
    eng.stepStereo(0, true)
    eng.setStereoTargets(0, 0, 'stereo', false, 500)
    eng.stepStereo(300, false)
    expect(eng.stereo.levels[0]).toBeCloseTo(Math.exp(-1), 4)
  })

  it('expDamp never overshoots target', () => {
    let v = 10
    for (let i = 0; i < 200; i++) {
      v = expDamp(v, 75, 16.67, 240)
      expect(v).toBeLessThanOrEqual(75)
    }
    expect(v).toBeCloseTo(75, 2)
  })
})
