import { expect, it } from 'vitest'
import { fixtureBands, fixtureLoad } from './fixtures'

it('replays the same readings for a given fixture tick', () => {
  expect(fixtureLoad(0, 0)).toBe(52)
  expect(fixtureLoad(2, 0)).not.toBe(fixtureLoad(0, 0))
})

it('produces 24 bounded integer levels for every fixture frame', () => {
  for (let tick = 0; tick < 120; tick++) {
    const levels = fixtureBands(tick)
    expect(levels).toHaveLength(24)
    expect(levels.every(n => Number.isInteger(n) && n >= 0 && n <= 255)).toBe(true)
  }
})
