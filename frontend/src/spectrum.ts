export interface SpectrumFrame {
  state: 'active' | 'silence' | 'unavailable'
  bands: readonly number[]
}
export type SubscribeSpectrum = (
  receive: (frame: SpectrumFrame) => void,
) => () => void

export const SPECTRUM_BANDS = 24
export const SPECTRUM_ATTACK_MS = 40
export const SPECTRUM_RELEASE_MS = 180
export const SPECTRUM_PEAK_HOLD_MS = 220
export const SPECTRUM_PEAK_DECAY_PER_SEC = 0.85

export interface SpectrumBank {
  targets: Float32Array
  levels: Float32Array
  peaks: Float32Array
  holdUntil: Float64Array
}

export function createSpectrumBank(): SpectrumBank {
  return {
    targets: new Float32Array(SPECTRUM_BANDS),
    levels: new Float32Array(SPECTRUM_BANDS),
    peaks: new Float32Array(SPECTRUM_BANDS),
    holdUntil: new Float64Array(SPECTRUM_BANDS),
  }
}

export function setSpectrumTargets(bank: SpectrumBank, frame: SpectrumFrame) {
  const active = frame.state === 'active'
  const bands = frame.bands
  for (let i = 0; i < SPECTRUM_BANDS; i++) {
    const raw = active ? (bands[i] ?? 0) : 0
    bank.targets[i] = Math.max(0, Math.min(1, raw / 255))
  }
}

/**
 * Advances all 24 bands in-place using frame-rate-independent exponential attack/release
 * and continuous time-based peak hold & decay. Returns true while any band is still settling.
 */
export function advanceSpectrumBank(
  bank: SpectrumBank,
  dt: number,
  now: number,
  snap: boolean,
): boolean {
  const { targets, levels, peaks, holdUntil } = bank
  const attackAlpha = snap ? 1 : 1 - Math.exp(-dt / SPECTRUM_ATTACK_MS)
  const releaseAlpha = snap ? 1 : 1 - Math.exp(-dt / SPECTRUM_RELEASE_MS)
  const peakStep = (dt / 1000) * SPECTRUM_PEAK_DECAY_PER_SEC
  let settling = false

  for (let i = 0; i < SPECTRUM_BANDS; i++) {
    const target = targets[i]
    let level = levels[i]
    if (snap) {
      level = target
    } else {
      const alpha = target > level ? attackAlpha : releaseAlpha
      level += (target - level) * alpha
      if (Math.abs(target - level) < 0.0005) {
        level = target
      } else {
        settling = true
      }
    }
    levels[i] = level

    let peak = peaks[i]
    if (snap || level >= peak) {
      peak = level
      holdUntil[i] = now + SPECTRUM_PEAK_HOLD_MS
    } else if (now >= holdUntil[i]) {
      peak = Math.max(level, peak - peakStep)
      if (peak > level + 0.0005) settling = true
    } else if (peak > level + 0.0005) {
      settling = true
    }
    peaks[i] = peak
  }

  return settling
}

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
  const tau = next > meter.level ? SPECTRUM_ATTACK_MS : SPECTRUM_RELEASE_MS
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
