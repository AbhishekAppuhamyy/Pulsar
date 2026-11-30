import { describe, expect, it } from 'vitest'
import {
  advanceMeter,
  advanceSpectrumBank,
  createMeter,
  createSpectrumBank,
  setSpectrumTargets,
  SPECTRUM_PEAK_HOLD_MS,
} from './spectrum'

describe('segmented spectrum response', () => {
  it('retains the same attack across different frame rates', () => {
    const slow = createMeter(),
      fast = createMeter()
    advanceMeter(slow, 255, 40, 40, false)
    for (let t = 10; t <= 40; t += 10) advanceMeter(fast, 255, 10, t, false)
    expect(fast.level).toBeCloseTo(slow.level, 10)
    expect(slow.level).toBeCloseTo(1 - Math.exp(-1))
  })
  it('holds peaks for 400 ms and decays to silence in steps', () => {
    const meter = createMeter()
    advanceMeter(meter, 255, 1000, 1000, false)
    expect(advanceMeter(meter, 0, 399, 1399, false)).toBeLessThan(3)
    expect(meter.peak).toBe(16)
    advanceMeter(meter, 0, 1, 1400, false)
    expect(meter.peak).toBe(15)
    expect(advanceMeter(meter, 0, 2000, 3400, false)).toBe(0)
    expect(meter.peak).toBe(0)
  })
  it('renders bounded discrete levels immediately with reduced motion', () => {
    const meter = createMeter()
    for (const [input, segments] of [
      [300, 16],
      [128, 8],
      [-1, 0],
    ]) {
      expect(advanceMeter(meter, input, 0, 0, true)).toBe(segments)
      expect(meter.peak).toBe(segments)
    }
  })
})

describe('continuous Float32Array spectrum bank', () => {
  it('matches attack/release across 60 Hz and 165 Hz frame rates', () => {
    const bank60 = createSpectrumBank()
    const bank165 = createSpectrumBank()
    const frame = { state: 'active' as const, bands: Array(24).fill(255) }
    setSpectrumTargets(bank60, frame)
    setSpectrumTargets(bank165, frame)

    // Advance 120 ms at ~60 Hz (6 x 20 ms) vs ~165 Hz (20 x 6 ms)
    for (let i = 1; i <= 6; i++) advanceSpectrumBank(bank60, 20, i * 20, false)
    for (let i = 1; i <= 20; i++) advanceSpectrumBank(bank165, 6, i * 6, false)

    expect(bank165.levels[0]).toBeCloseTo(bank60.levels[0], 4)
    expect(bank60.levels[0]).toBeCloseTo(1 - Math.exp(-120 / 40), 4)
  })

  it('holds peak for 220 ms then decays smoothly in floating-point', () => {
    const bank = createSpectrumBank()
    setSpectrumTargets(bank, { state: 'active', bands: Array(24).fill(255) })
    advanceSpectrumBank(bank, 1000, 1000, true)
    expect(bank.peaks[0]).toBeCloseTo(1, 5)

    setSpectrumTargets(bank, { state: 'silence', bands: Array(24).fill(0) })
    // Still within 220 ms peak hold
    advanceSpectrumBank(bank, SPECTRUM_PEAK_HOLD_MS - 10, 1000 + SPECTRUM_PEAK_HOLD_MS - 10, false)
    expect(bank.peaks[0]).toBeCloseTo(1, 5)

    // After peak hold expires, peak glides smoothly downward
    advanceSpectrumBank(bank, 100, 1000 + SPECTRUM_PEAK_HOLD_MS + 90, false)
    expect(bank.peaks[0]).toBeLessThan(1)
    expect(bank.peaks[0]).toBeGreaterThan(0.8)
  })
})
