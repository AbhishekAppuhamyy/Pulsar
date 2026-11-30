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
