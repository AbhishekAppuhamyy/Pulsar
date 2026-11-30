import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it } from 'vitest'
import { Performance } from '../Performance'
import {
  defaults,
  performanceStyles,
  type PerformanceStyle,
} from '../themes'
import { metricsDataToSample, type MetricsData } from './protocol'

describe('V1 hardware telemetry protocol adapter', () => {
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

  it('renders all six Performance presets with real hardware telemetry and unavailable CPU temp', () => {
    const liveSample = metricsDataToSample({
      cpu: { usagePct: 18.2, tempC: null },
      gpu: {
        name: 'NVIDIA GeForce RTX 4060 Laptop GPU',
        usagePct: 29,
        tempC: 47,
      },
      ram: { usedBytes: 14_856_597_504, totalBytes: 16_780_566_528 },
      network: {
        adapterName: 'Wi-Fi',
        rxBytesPerSec: 250_000,
        txBytesPerSec: 40_000,
      },
      unavailable: { 'cpu.tempC': 'accessDenied' },
    })

    for (const style of Object.keys(performanceStyles) as PerformanceStyle[]) {
      const markup = renderToStaticMarkup(
        <Performance
          appearance={{ ...defaults, performance: style }}
          history={Array.from({ length: 60 }, () => liveSample)}
          latest={liveSample}
          reduced
        />,
      )
      expect(markup).toContain(`data-style="${style}"`)
      expect(markup).toContain('47 °C')
      expect(markup).toContain('15.6 GiB total')
      expect(markup).toContain('data-level="unavailable"')
    }
  })
})
