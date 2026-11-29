import { describe, expect, it } from 'vitest'
import { advanceMeter, createMeter } from './spectrum'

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
