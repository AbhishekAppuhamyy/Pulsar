import { describe, expect, it } from 'vitest'
import {
  DEFAULT_APPEARANCE,
  MUSIC_THEMES,
  normalizeAppearance,
  PERFORMANCE_THEMES,
} from '../state/appearance'

describe('Appearance theme catalog & migration', () => {
  it('exposes all 7 Performance themes and all 5 Music themes', () => {
    expect(Object.keys(PERFORMANCE_THEMES)).toEqual([
      'defi',
      'classic',
      'jdm',
      'chrono',
      'digital',
      'formula',
      'cyber',
    ])
    expect(Object.keys(MUSIC_THEMES)).toEqual([
      'winamp',
      'vintage',
      'amber',
      'alpine',
      'analog',
    ])
  })

  it('migrates valid stored preferences and falls back safely on invalid values', () => {
    expect(
      normalizeAppearance({
        performance: 'jdm',
        music: 'analog',
        mode: 'gradient',
        glow: 72,
        reduce: true,
      }),
    ).toEqual({
      performance: 'jdm',
      music: 'analog',
      mode: 'gradient',
      glow: 72,
      reduce: true,
    })

    expect(
      normalizeAppearance({
        performance: 'unknown-theme',
        music: 'bad',
        glow: 999,
      }),
    ).toEqual({
      ...DEFAULT_APPEARANCE,
      glow: 100,
    })
  })
})
