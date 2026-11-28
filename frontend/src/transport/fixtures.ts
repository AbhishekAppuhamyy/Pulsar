export function fixtureLoad(tick: number, seed: number) {
  return Math.round(42 + 14 * Math.sin(tick * .37 + seed) + 10 * Math.cos(tick * .81 + seed))
}

export function fixtureBands(tick: number) {
  return Array.from({ length: 24 }, (_, index) => fixtureLoad(tick / 3, index * .52))
}

export const tracks = [
  { title: 'Midnight Frequency', artist: 'Signal Archive' },
  { title: 'Blue Hours', artist: 'Relay Station' },
]
