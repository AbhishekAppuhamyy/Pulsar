export interface SpectrumFrame {
  state: 'active' | 'silence' | 'unavailable'
  bands: readonly number[]
}
export type SubscribeSpectrum = (
  receive: (frame: SpectrumFrame) => void,
) => () => void

export function createMeter() {
  return { level: 0, peak: 0, holdUntil: 0, fallAt: 0 }
}
export function advanceMeter(
  meter: ReturnType<typeof createMeter>,
  target: number,
  dt: number,
  now: number,
  reduced: boolean,
) {
  const next = Math.max(0, Math.min(1, target / 255))
  const tau = next > meter.level ? 40 : 180
  meter.level = reduced
    ? next
    : next + (meter.level - next) * Math.exp(-dt / tau)
  const segments = Math.round(meter.level * 16)
  if (reduced || segments >= meter.peak) {
    meter.peak = segments
    meter.holdUntil = now + 400
    meter.fallAt = meter.holdUntil
  } else if (now >= meter.fallAt) {
    const steps = 1 + Math.floor((now - meter.fallAt) / 80)
    meter.peak = Math.max(segments, meter.peak - steps)
    meter.fallAt += steps * 80
  }
  return segments
}
