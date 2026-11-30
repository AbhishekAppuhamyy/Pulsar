import { renderToStaticMarkup } from 'react-dom/server'
import { expect, it } from 'vitest'
import { Performance } from './Performance'
import { defaults } from './themes'
import { sample } from './transport/fixtures'

it.each([
  [79.9, 84, 79, 'normal'],
  [80, 85, 80, 'caution'],
  [94.9, 94, 89, 'caution'],
  [95, 95, 90, 'critical'],
] as const)('maps %s%% load and CPU/GPU temperatures %s/%s to %s', (load, cpuTemp, gpuTemp, expected) => {
  const latest = { ...sample(0), cpu: load, gpu: load, used: load, total: 100, cpuTemp, gpuTemp }
  const html = renderToStaticMarkup(<Performance history={[latest]} latest={latest} reduced />)
  expect(html).toContain(`class="memory instrument" data-level="${expected}"`)
  expect(html.match(new RegExp(`data-level="${expected}" class="face"`, 'g'))).toHaveLength(2)
  expect(html.match(new RegExp(`class="temperature" data-level="${expected}"`, 'g'))).toHaveLength(2)
})

it('keeps missing GPU readings neutral alongside a hot CPU', () => {
  const latest = { ...sample(0, true), cpuTemp: 96 }
  const html = renderToStaticMarkup(<Performance history={[latest]} latest={latest} reduced />)
  expect(html).toContain('class="temperature" data-level="critical"')
  expect(html).toContain('class="temperature" data-level="unavailable"')
  expect(html).toContain('data-level="unavailable" class="face"')
})

it('renders the Defi Gauge style with white dial face, blue ring and lens glare', () => {
  const latest = sample(0)
  const html = renderToStaticMarkup(
    <Performance
      appearance={{ ...defaults, performance: 'defi' }}
      history={[latest]}
      latest={latest}
      reduced
    />,
  )
  expect(html).toContain('data-style="defi"')
  expect(html).toContain('class="defi-ring"')
  expect(html).toContain('class="lens-glare"')
  expect(html).toContain('-defi-face')
})
