import { afterEach, expect, it, vi } from 'vitest'
import { defaults, readAppearance, storageKey } from './themes'

afterEach(() => vi.unstubAllGlobals())

function store(raw: string | null, legacy = '0') {
  vi.stubGlobal('localStorage', {
    getItem: (key: string) => (key === storageKey ? raw : legacy),
  })
}
it('migrates the previous local motion preference', () => {
  store(null, '1')
  expect(readAppearance()).toEqual({ ...defaults, reduce: true })
})
it('recovers each invalid preference separately', () => {
  store(
    JSON.stringify({
      performance: 'constructor',
      music: 'analog',
      glow: 130,
      mode: 'future',
    }),
  )
  expect(readAppearance()).toEqual({ ...defaults, music: 'analog', glow: 100 })
})
it('recovers from unreadable storage and malformed JSON', () => {
  store('{broken')
  expect(readAppearance()).toEqual(defaults)
  vi.stubGlobal('localStorage', {
    getItem() {
      throw new Error('unavailable')
    },
  })
  expect(readAppearance()).toEqual(defaults)
})
