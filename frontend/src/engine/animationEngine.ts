/**
 * Central Coordinated Animation Engine (Phase 6.8).
 *
 * One single requestAnimationFrame scheduler drives the currently visible dashboard.
 * Maintains persistent floating-point animation state completely separate from
 * incoming hardware (~1 Hz) and audio (~25 Hz) measurements.
 */

export const SPECTRUM_BANDS = 24
export const SPECTRUM_SEGMENTS = 20

export interface AnimationConfig {
  cpuTauMs: number
  gpuTauMs: number
  ramTauMs: number
  spectrumAttackMs: number
  spectrumReleaseMs: number
  peakHoldMs: number
  peakDecayPerSec: number
  stereoAttackMs: number
  stereoReleaseMs: number
}

export const DEFAULT_ANIMATION_CONFIG: AnimationConfig = {
  cpuTauMs: 240,
  gpuTauMs: 240,
  ramTauMs: 250,
  spectrumAttackMs: 75,
  spectrumReleaseMs: 200,
  peakHoldMs: 220,
  peakDecayPerSec: 0.8,
  stereoAttackMs: 70,
  stereoReleaseMs: 300,
}

export function clamp(value: number, min: number, max: number): number {
  return value < min ? min : value > max ? max : value
}

/**
 * Time-based exponential damping:
 *   alpha = 1 - exp(-dt / tau)
 *   next  = current + (target - current) * alpha
 */
export function expDamp(
  current: number,
  target: number,
  dtMs: number,
  tauMs: number,
): number {
  if (dtMs <= 0) return current
  if (tauMs <= 0) return target
  const alpha = 1 - Math.exp(-dtMs / tauMs)
  const next = current + (target - current) * alpha
  return Math.abs(target - next) < 0.0001 ? target : next
}

/**
 * Partial LED segment illumination intensity in [0, 1]:
 *   intensity = clamp(animatedLevel * segmentCount - segmentIndex, 0, 1)
 */
export function segmentIntensity(
  animatedLevel: number,
  segmentIndex: number,
  segmentCount = SPECTRUM_SEGMENTS,
): number {
  return clamp(animatedLevel * segmentCount - segmentIndex, 0, 1)
}

export interface PerformanceAnimState {
  cpuTarget: number | null
  gpuTarget: number | null
  ramTarget: number | null
  cpuDisplay: number
  gpuDisplay: number
  ramDisplay: number
  cpuInitialized: boolean
  gpuInitialized: boolean
  ramInitialized: boolean
  lastSampleAt: number
}

export interface SpectrumAnimState {
  state: 'active' | 'silence' | 'unavailable'
  targets: Float32Array
  levels: Float32Array
  peaks: Float32Array
  holdUntil: Float64Array
  lastSampleAt: number
}

export interface StereoAnimState {
  layout: 'stereo' | 'mono' | 'unsupported'
  unavailable: boolean
  targets: Float32Array
  levels: Float32Array
  lastSampleAt: number
}

export type ActiveScreen = 'performance' | 'music'

export type FrameSubscriber = (now: number, dtMs: number) => void

export class AnimationEngine {
  readonly config: AnimationConfig
  readonly perf: PerformanceAnimState
  readonly spectrum: SpectrumAnimState
  readonly stereo: StereoAnimState

  private activeScreen: ActiveScreen = 'performance'
  private reducedMotion = false
  private hidden = false
  private rafId = 0
  private lastTickAt = 0
  private perfSubscribers = new Set<FrameSubscriber>()
  private musicSubscribers = new Set<FrameSubscriber>()
  private visibilityListener: (() => void) | null = null

  constructor(config: Partial<AnimationConfig> = {}) {
    this.config = { ...DEFAULT_ANIMATION_CONFIG, ...config }
    this.perf = {
      cpuTarget: null,
      gpuTarget: null,
      ramTarget: null,
      cpuDisplay: 0,
      gpuDisplay: 0,
      ramDisplay: 0,
      cpuInitialized: false,
      gpuInitialized: false,
      ramInitialized: false,
      lastSampleAt: 0,
    }
    this.spectrum = {
      state: 'silence',
      targets: new Float32Array(SPECTRUM_BANDS),
      levels: new Float32Array(SPECTRUM_BANDS),
      peaks: new Float32Array(SPECTRUM_BANDS),
      holdUntil: new Float64Array(SPECTRUM_BANDS),
      lastSampleAt: 0,
    }
    this.stereo = {
      layout: 'unsupported',
      unavailable: true,
      targets: new Float32Array(2),
      levels: new Float32Array(2),
      lastSampleAt: 0,
    }
  }

  setPerformanceTargets(
    cpu: number | null,
    gpu: number | null,
    ramPct: number | null,
    now = performance.now(),
  ): void {
    this.perf.cpuTarget = cpu === null || !Number.isFinite(cpu) ? null : clamp(cpu, 0, 100)
    this.perf.gpuTarget = gpu === null || !Number.isFinite(gpu) ? null : clamp(gpu, 0, 100)
    this.perf.ramTarget = ramPct === null || !Number.isFinite(ramPct) ? null : clamp(ramPct, 0, 100)
    this.perf.lastSampleAt = now

    if (!this.perf.cpuInitialized && this.perf.cpuTarget !== null) {
      this.perf.cpuDisplay = this.perf.cpuTarget
      this.perf.cpuInitialized = true
    }
    if (!this.perf.gpuInitialized && this.perf.gpuTarget !== null) {
      this.perf.gpuDisplay = this.perf.gpuTarget
      this.perf.gpuInitialized = true
    }
    if (!this.perf.ramInitialized && this.perf.ramTarget !== null) {
      this.perf.ramDisplay = this.perf.ramTarget
      this.perf.ramInitialized = true
    }

    if (this.reducedMotion) {
      this.stepPerformance(0, true)
      this.notifyScreen('performance', now, 0)
    }
  }

  setSpectrumFrame(
    state: 'active' | 'silence' | 'unavailable',
    bands: readonly number[],
    now = performance.now(),
  ): void {
    this.spectrum.state = state
    this.spectrum.lastSampleAt = now
    const active = state === 'active'
    for (let i = 0; i < SPECTRUM_BANDS; i++) {
      const raw = active ? (bands[i] ?? 0) : 0
      this.spectrum.targets[i] = clamp(Number.isFinite(raw) ? raw / 255 : 0, 0, 1)
    }
    if (this.reducedMotion) {
      this.stepSpectrum(0, now, true)
      this.notifyScreen('music', now, 0)
    }
  }

  setStereoTargets(
    left: number,
    right: number,
    layout: 'stereo' | 'mono' | 'unsupported',
    unavailable: boolean,
    now = performance.now(),
  ): void {
    this.stereo.layout = layout
    this.stereo.unavailable = unavailable
    this.stereo.lastSampleAt = now
    if (unavailable || layout === 'unsupported') {
      this.stereo.targets[0] = 0
      this.stereo.targets[1] = 0
    } else {
      this.stereo.targets[0] = Number.isFinite(left) ? clamp(left, 0, 1) : 0
      this.stereo.targets[1] = Number.isFinite(right) ? clamp(right, 0, 1) : 0
    }
    if (this.reducedMotion) {
      this.stepStereo(0, true)
      this.notifyScreen('music', now, 0)
    }
  }

  stepPerformance(dtMs: number, snap: boolean): void {
    const p = this.perf
    if (p.cpuTarget === null) {
      p.cpuDisplay = 0
      p.cpuInitialized = false
    } else if (snap) {
      p.cpuDisplay = p.cpuTarget
    } else {
      p.cpuDisplay = expDamp(p.cpuDisplay, p.cpuTarget, dtMs, this.config.cpuTauMs)
    }

    if (p.gpuTarget === null) {
      p.gpuDisplay = 0
      p.gpuInitialized = false
    } else if (snap) {
      p.gpuDisplay = p.gpuTarget
    } else {
      p.gpuDisplay = expDamp(p.gpuDisplay, p.gpuTarget, dtMs, this.config.gpuTauMs)
    }

    if (p.ramTarget === null) {
      p.ramDisplay = 0
      p.ramInitialized = false
    } else if (snap) {
      p.ramDisplay = p.ramTarget
    } else {
      p.ramDisplay = expDamp(p.ramDisplay, p.ramTarget, dtMs, this.config.ramTauMs)
    }
  }

  stepSpectrum(dtMs: number, now: number, snap: boolean): void {
    const s = this.spectrum
    const forceSnap = snap || s.state === 'unavailable'
    const attackAlpha = forceSnap
      ? 1
      : 1 - Math.exp(-dtMs / this.config.spectrumAttackMs)
    const releaseAlpha = forceSnap
      ? 1
      : 1 - Math.exp(-dtMs / this.config.spectrumReleaseMs)
    const peakStep = (dtMs / 1000) * this.config.peakDecayPerSec

    for (let i = 0; i < SPECTRUM_BANDS; i++) {
      const target = s.targets[i]
      let level = s.levels[i]
      if (forceSnap) {
        level = target
      } else {
        const alpha = target > level ? attackAlpha : releaseAlpha
        level += (target - level) * alpha
      }
      level = s.levels[i] = Math.fround(level)

      let peak = s.peaks[i]
      if (forceSnap || level > peak) {
        peak = level
        s.holdUntil[i] = now + this.config.peakHoldMs
      } else if (now > s.holdUntil[i]) {
        peak = Math.max(level, peak - peakStep)
      }
      s.peaks[i] = peak
    }
  }

  stepStereo(dtMs: number, snap: boolean): void {
    const st = this.stereo
    const forceSnap = snap || st.unavailable
    const attackAlpha = forceSnap
      ? 1
      : 1 - Math.exp(-dtMs / this.config.stereoAttackMs)
    const releaseAlpha = forceSnap
      ? 1
      : 1 - Math.exp(-dtMs / this.config.stereoReleaseMs)

    for (let i = 0; i < 2; i++) {
      const target = st.targets[i]
      let level = st.levels[i]
      if (forceSnap) {
        level = target
      } else {
        const alpha = target > level ? attackAlpha : releaseAlpha
        level += (target - level) * alpha
        if (Math.abs(target - level) < 0.0002) level = target
      }
      st.levels[i] = level
    }
  }

  setActiveScreen(screen: ActiveScreen): void {
    if (this.activeScreen === screen) return
    this.activeScreen = screen
    this.lastTickAt = 0
    this.notifyScreen(screen, performance.now(), 0)
  }

  setReducedMotion(reduced: boolean): void {
    this.reducedMotion = reduced
    if (reduced) {
      this.stopLoop()
      const now = performance.now()
      this.stepPerformance(0, true)
      this.stepSpectrum(0, now, true)
      this.stepStereo(0, true)
      this.notifyScreen(this.activeScreen, now, 0)
    } else if (!this.hidden) {
      this.startLoop()
    }
  }

  subscribe(screen: ActiveScreen, fn: FrameSubscriber): () => void {
    const set = screen === 'performance' ? this.perfSubscribers : this.musicSubscribers
    set.add(fn)
    return () => {
      set.delete(fn)
    }
  }

  start(): void {
    if (typeof document !== 'undefined' && !this.visibilityListener) {
      this.hidden = document.hidden
      this.visibilityListener = () => {
        this.hidden = document.hidden
        if (this.hidden) {
          this.stopLoop()
        } else {
          // Reset timestamp safely on tab return so there is no elapsed-time spike.
          this.lastTickAt = 0
          if (!this.reducedMotion) this.startLoop()
        }
      }
      document.addEventListener('visibilitychange', this.visibilityListener)
    }
    if (!this.hidden && !this.reducedMotion) {
      this.startLoop()
    }
  }

  destroy(): void {
    this.stopLoop()
    if (typeof document !== 'undefined' && this.visibilityListener) {
      document.removeEventListener('visibilitychange', this.visibilityListener)
      this.visibilityListener = null
    }
    this.perfSubscribers.clear()
    this.musicSubscribers.clear()
  }

  private startLoop(): void {
    if (this.rafId || typeof requestAnimationFrame === 'undefined') return
    this.lastTickAt = 0
    const tick = (now: number) => {
      this.rafId = 0
      if (this.hidden || this.reducedMotion) return
      const dtMs = this.lastTickAt
        ? clamp(now - this.lastTickAt, 0, 50)
        : 0
      this.lastTickAt = now

      if (this.activeScreen === 'performance') {
        this.stepPerformance(dtMs, false)
        this.notifyScreen('performance', now, dtMs)
      } else {
        this.stepSpectrum(dtMs, now, false)
        this.stepStereo(dtMs, false)
        this.notifyScreen('music', now, dtMs)
      }

      this.rafId = requestAnimationFrame(tick)
    }
    this.rafId = requestAnimationFrame(tick)
  }

  private stopLoop(): void {
    if (this.rafId) {
      cancelAnimationFrame(this.rafId)
      this.rafId = 0
    }
    this.lastTickAt = 0
  }

  private notifyScreen(screen: ActiveScreen, now: number, dtMs: number): void {
    const set = screen === 'performance' ? this.perfSubscribers : this.musicSubscribers
    for (const fn of set) fn(now, dtMs)
  }
}
