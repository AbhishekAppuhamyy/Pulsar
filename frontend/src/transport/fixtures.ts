export function fixtureLoad(tick: number, seed: number) {
  return Math.round(
    42 + 14 * Math.sin(tick * 0.37 + seed) + 10 * Math.cos(tick * 0.81 + seed),
  )
}

export type Scenario =
  | 'normal'
  | 'missing'
  | 'disconnected'
  | 'noSession'
  | 'noAudio'

export interface Sample {
  cpu: number | null
  gpu: number | null
  cpuTemp: number | null
  gpuTemp: number | null
  used: number | null
  total: number | null
  down: number | null
  up: number | null
}

const GiB = 1024 ** 3
export function sample(tick: number, missing = false): Sample {
  const burst = Math.max(0, Math.sin(tick * 0.42) * Math.cos(tick * 0.17))
  return {
    cpu: fixtureLoad(tick, 0),
    gpu: missing
      ? null
      : Math.round(22 + fixtureLoad(tick * 0.7, 3) * 0.31 + burst * 45),
    cpuTemp: 48 + Math.round(fixtureLoad(tick, 0) / 5),
    gpuTemp: missing ? null : 42 + Math.round(fixtureLoad(tick, 3) / 5),
    used: (7.2 + fixtureLoad(tick * 0.2, 2) / 48) * GiB,
    total: 16 * GiB,
    down: (1.6 + burst * 4 + Math.sin(tick * 0.6) * 0.7) * 1024 ** 2,
    up: (0.3 + fixtureLoad(tick, 4) / 150 + burst * 1.1) * 1024 ** 2,
  }
}

export function fixtureBands(tick: number) {
  return Array.from({ length: 24 }, (_, i) => {
    const envelope = 0.54 + 0.21 * Math.cos(i * 0.32) - i * 0.009
    const wave =
      0.16 * Math.sin(i * 1.3 + tick * 0.14) +
      0.15 * Math.cos(i * 0.71 - tick * 0.09)
    return Math.round(255 * Math.max(0, Math.min(1, envelope + wave)))
  })
}

export const tracks = [
  { title: 'Midnight Frequency', artist: 'Signal Archive', duration: 248 },
  { title: 'Blue Hours', artist: 'Relay Station', duration: 213 },
]
