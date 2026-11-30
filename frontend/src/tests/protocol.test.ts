import { describe, expect, it } from 'vitest'
import {
  isValidSpectrumPayload,
  metricsDataToSample,
  type MetricsData,
} from '../transport/protocol'
import { fixtureBands, sample } from '../transport/fixtures'

describe('V1 protocol & fixture adapters', () => {
  it('maps real MetricsData preserving unavailable CPU temperature and exact zeros', () => {
    const payload: MetricsData = {
      cpu: { usagePct: 14.5, tempC: null },
      gpu: {
        name: 'NVIDIA GeForce RTX 4060 Laptop GPU',
        usagePct: 0,
        tempC: 44,
      },
      ram: { usedBytes: 14_856_597_504, totalBytes: 16_780_566_528 },
      network: {
        adapterName: 'Wi-Fi',
        rxBytesPerSec: 0,
        txBytesPerSec: 6088.7,
      },
      unavailable: { 'cpu.tempC': 'accessDenied' },
    }

    const mapped = metricsDataToSample(payload)
    expect(mapped.cpu).toBe(14.5)
    expect(mapped.cpuTemp).toBeNull()
    expect(mapped.gpu).toBe(0)
    expect(mapped.gpuTemp).toBe(44)
    expect(mapped.used).toBe(14_856_597_504)
    expect(mapped.total).toBe(16_780_566_528)
    expect(mapped.down).toBe(0)
    expect(mapped.up).toBe(6088.7)
  })

  it('validates bounded 24-band spectrum payloads strictly', () => {
    expect(
      isValidSpectrumPayload({ state: 'active', bands: fixtureBands(10) }),
    ).toBe(true)
    expect(
      isValidSpectrumPayload({ state: 'active', bands: [1, 2, 3] }),
    ).toBe(false)
    expect(
      isValidSpectrumPayload({
        state: 'active',
        bands: Array(24).fill(300),
      }),
    ).toBe(false)
  })

  it('produces deterministic fixture telemetry and handles missing GPU sensors', () => {
    const normal = sample(42, false)
    const missing = sample(42, true)
    expect(normal.cpu).toBe(missing.cpu)
    expect(normal.gpu).not.toBeNull()
    expect(missing.gpu).toBeNull()
    expect(missing.gpuTemp).toBeNull()
  })
})
