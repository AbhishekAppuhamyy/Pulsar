import type { Sample } from './fixtures'

export type UnavailableReason =
  | 'noReading'
  | 'accessDenied'
  | 'warmingUp'
  | 'providerError'

export interface StreamEnvelope<T> {
  epoch: string
  seq: number
  sampledAt: string
  data: T
}

export interface MetricsData {
  cpu: { usagePct: number | null; tempC: number | null }
  gpu: { name: string | null; usagePct: number | null; tempC: number | null }
  ram: { usedBytes: number | null; totalBytes: number | null }
  network: {
    adapterName: string | null
    rxBytesPerSec: number | null
    txBytesPerSec: number | null
  }
  unavailable: Record<string, string>
}

export interface MediaData {
  availability: 'available' | 'noSession' | 'unavailable'
  sessionId: string | null
  title: string | null
  artist: string | null
  album?: string | null
  sourceApp: string | null
  playback: 'playing' | 'paused' | 'stopped' | 'unknown'
  positionMs: number | null
  durationMs: number | null
  rate: number | null
  canPrevious: boolean
  canPlay: boolean
  canPause: boolean
  canNext: boolean
}

export type MediaControlAction = 'previous' | 'play' | 'pause' | 'next'

export interface StereoMeterData {
  channelLayout: 'stereo' | 'mono' | 'unsupported'
  leftRmsDbfs: number | null
  rightRmsDbfs: number | null
  leftPeakDbfs: number | null
  rightPeakDbfs: number | null
  leftLevel: number
  rightLevel: number
  integrationWindowMs: number
  silenceFloorDbfs: number
}

export interface LiveSpectrumPayload {
  state: 'active' | 'silence' | 'unavailable'
  bands: number[]
  stereo?: StereoMeterData | null
}

export function isValidSpectrumPayload(
  value: unknown,
): value is LiveSpectrumPayload {
  if (!value || typeof value !== 'object') return false
  const obj = value as Record<string, unknown>
  if (
    obj.state !== 'active' &&
    obj.state !== 'silence' &&
    obj.state !== 'unavailable'
  ) {
    return false
  }
  if (!Array.isArray(obj.bands) || obj.bands.length !== 24) return false
  for (const b of obj.bands) {
    if (typeof b !== 'number' || !Number.isFinite(b) || b < 0 || b > 255) {
      return false
    }
  }
  return true
}

export interface MediaSessionOption {
  sessionId: string
  sourceAppId: string
  sourceAppLabel: string
  title: string | null
  artist: string | null
  playback: string
  isCurrent: boolean
  displayLabel: string
}

export interface GpuAdapterOption {
  id: string
  name: string
  isDiscrete: boolean
  displayLabel: string
}

export interface NetworkAdapterOption {
  id: string
  name: string
}

export interface LiveDiagnosticPayload {
  mode: 'live'
  computerName: string
  snapshot: {
    protocolVersion: number
    epoch: string
    computerName: string
    metrics: StreamEnvelope<MetricsData> | null
    media: StreamEnvelope<MediaData> | null
  }
  availableGpus: GpuAdapterOption[]
  selectedGpuId: string | null
  availableNetworkAdapters: NetworkAdapterOption[]
  selectedNetworkAdapterId: string | null
  availableRamBytes: number | null
  ramUsagePct: number | null
  processorName?: string | null
  cpuTemperatureSource?: string
  availableMediaSessions?: MediaSessionOption[]
  selectedMediaSessionId?: string | null
}

export const PREVIEW_TOKEN_HEADER = 'X-Pulsar-Preview-Token'
const SESSION_TOKEN_KEY = 'pulsar.diagnostic.previewToken'

export const emptySample: Sample = {
  cpu: null,
  cpuTemp: null,
  gpu: null,
  gpuTemp: null,
  used: null,
  total: null,
  down: null,
  up: null,
}

function finiteOrNull(value: number | null | undefined): number | null {
  return typeof value === 'number' && Number.isFinite(value) ? value : null
}

/**
 * Converts a V1 wire MetricsData payload into the shared Performance Sample model.
 * Never substitutes fixture data for missing hardware readings.
 */
export function metricsDataToSample(data: MetricsData): Sample {
  return {
    cpu: finiteOrNull(data.cpu.usagePct),
    cpuTemp: finiteOrNull(data.cpu.tempC),
    gpu: finiteOrNull(data.gpu.usagePct),
    gpuTemp: finiteOrNull(data.gpu.tempC),
    used: finiteOrNull(data.ram.usedBytes),
    total: finiteOrNull(data.ram.totalBytes),
    down: finiteOrNull(data.network.rxBytesPerSec),
    up: finiteOrNull(data.network.txBytesPerSec),
  }
}

/**
 * Reads and consumes a loopback-only live diagnostic preview token from the URL fragment.
 * Returns null on non-loopback origins or when no diagnostic token was supplied (fixture mode).
 */
export function readLivePreviewToken(): string | null {
  if (typeof window === 'undefined') return null
  if (window.location.hostname !== '127.0.0.1') return null

  const match = /^#live-preview=([A-Za-z0-9_-]{16,128})$/.exec(
    window.location.hash,
  )
  if (match) {
    const token = match[1]
    try {
      sessionStorage.setItem(SESSION_TOKEN_KEY, token)
    } catch {
      /* Ignore when sessionStorage is unavailable. */
    }
    try {
      window.history.replaceState(
        null,
        '',
        window.location.pathname + window.location.search,
      )
    } catch {
      /* Ignore history errors. */
    }
    return token
  }

  try {
    return sessionStorage.getItem(SESSION_TOKEN_KEY)
  } catch {
    return null
  }
}
