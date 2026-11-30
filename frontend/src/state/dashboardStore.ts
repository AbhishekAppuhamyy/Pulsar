import type { Sample, Scenario } from '../transport/fixtures'
import { emptySample } from '../transport/protocol'
import type {
  GpuAdapterOption,
  MediaData,
  MediaSessionOption,
  NetworkAdapterOption,
} from '../transport/protocol'

export interface HardwareSnapshot {
  latest: Sample
  history: (Sample | null)[]
  gpuName: string | null
  availableGpus: GpuAdapterOption[]
  selectedGpuId: string | null
  availableNics: NetworkAdapterOption[]
  selectedNicId: string | null
  cpuTempSource: string | null
}

export interface MediaSnapshot {
  media: MediaData | null
  anchoredAt: number
  availableSessions: MediaSessionOption[]
  selectedSessionId: string | null
  commandError: string | null
  audioUnavailable: boolean
  stereoLayout: 'stereo' | 'mono' | 'unsupported'
}

export interface ConnectionSnapshot {
  isLive: boolean
  connected: boolean
  computerName: string
  epoch: string | null
  staleAgeSec: number
  scenario: Scenario
}

export function createInitialHardware(
  history: (Sample | null)[],
  latest: Sample,
): HardwareSnapshot {
  return {
    latest,
    history,
    gpuName: null,
    availableGpus: [],
    selectedGpuId: null,
    availableNics: [],
    selectedNicId: null,
    cpuTempSource: null,
  }
}

export function createInitialMedia(): MediaSnapshot {
  return {
    media: null,
    anchoredAt: performance.now(),
    availableSessions: [],
    selectedSessionId: null,
    commandError: null,
    audioUnavailable: true,
    stereoLayout: 'unsupported',
  }
}

export function createInitialConnection(isLive: boolean): ConnectionSnapshot {
  return {
    isLive,
    connected: !isLive,
    computerName: isLive ? 'Connecting…' : 'PULSAR-DEMO',
    epoch: null,
    staleAgeSec: 0,
    scenario: 'normal',
  }
}

export function computeRamPct(sample: Sample): number | null {
  if (sample.used === null || sample.total === null || sample.total <= 0) {
    return null
  }
  return (sample.used / sample.total) * 100
}

export function sameMediaData(a: MediaData | null, b: MediaData | null): boolean {
  if (a === b) return true
  if (!a || !b) return false
  return (
    a.availability === b.availability &&
    a.sessionId === b.sessionId &&
    a.sourceApp === b.sourceApp &&
    a.title === b.title &&
    a.artist === b.artist &&
    a.album === b.album &&
    a.playback === b.playback &&
    a.positionMs === b.positionMs &&
    a.durationMs === b.durationMs &&
    a.rate === b.rate &&
    a.canPlay === b.canPlay &&
    a.canPause === b.canPause &&
    a.canNext === b.canNext &&
    a.canPrevious === b.canPrevious
  )
}

export { emptySample }
