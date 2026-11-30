export type PerformanceThemeId =
  | 'defi'
  | 'classic'
  | 'jdm'
  | 'chrono'
  | 'digital'
  | 'formula'
  | 'cyber'

export type MusicThemeId = 'winamp' | 'vintage' | 'amber' | 'alpine' | 'analog'

export type ColorMode = 'original' | 'gradient'

export interface AppearancePrefs {
  performance: PerformanceThemeId
  music: MusicThemeId
  mode: ColorMode
  glow: number
  reduce: boolean
}

export interface ThemeMeta {
  name: string
  bg: string
  surface: string
  accent: string
  highlight: string
  ink: string
}

export const PERFORMANCE_THEMES: Record<PerformanceThemeId, ThemeMeta> = {
  defi: {
    name: 'Defi Blue & White',
    bg: '#000000',
    surface: '#0a0d12',
    accent: '#0b66ff',
    highlight: '#38bdf8',
    ink: '#f1f6ff',
  },
  classic: {
    name: 'Classic Pulsar',
    bg: '#02060c',
    surface: '#091320',
    accent: '#28a9ff',
    highlight: '#67e8f9',
    ink: '#eaf6ff',
  },
  jdm: {
    name: 'JDM Racing',
    bg: '#040405',
    surface: '#0d0e11',
    accent: '#ef233c',
    highlight: '#ff6b6b',
    ink: '#f8fafc',
  },
  chrono: {
    name: 'Sport Chrono',
    bg: '#07080a',
    surface: '#121418',
    accent: '#f6d32d',
    highlight: '#fde68a',
    ink: '#f5f6f8',
  },
  digital: {
    name: 'M Digital',
    bg: '#04070d',
    surface: '#0b101a',
    accent: '#1d7bff',
    highlight: '#e11d48',
    ink: '#eff6ff',
  },
  formula: {
    name: 'Formula Racing',
    bg: '#040507',
    surface: '#0d1015',
    accent: '#22c55e',
    highlight: '#eab308',
    ink: '#f8fafc',
  },
  cyber: {
    name: 'Cyberpunk',
    bg: '#05030a',
    surface: '#0e0918',
    accent: '#00f0ff',
    highlight: '#ff2a85',
    ink: '#ecfeff',
  },
}

export const MUSIC_THEMES: Record<MusicThemeId, ThemeMeta> = {
  winamp: {
    name: 'Winamp Classic',
    bg: '#000000',
    surface: '#0a0c10',
    accent: '#22c55e',
    highlight: '#eab308',
    ink: '#ef4444',
  },
  vintage: {
    name: 'Vintage VFD',
    bg: '#03060a',
    surface: '#0c1218',
    accent: '#38e8ff',
    highlight: '#8ff8ff',
    ink: '#d6feff',
  },
  amber: {
    name: 'Amber Stereo',
    bg: '#060402',
    surface: '#130d08',
    accent: '#f59e0b',
    highlight: '#fbbf24',
    ink: '#fef3c7',
  },
  alpine: {
    name: 'Alpine Stereo',
    bg: '#03060d',
    surface: '#0a1222',
    accent: '#1d7bff',
    highlight: '#22d3ee',
    ink: '#a3e635',
  },
  analog: {
    name: 'Analog Hi-Fi',
    bg: '#07080a',
    surface: '#14171c',
    accent: '#d97706',
    highlight: '#f3e8d2',
    ink: '#f5f0e6',
  },
}

export const APPEARANCE_STORAGE_KEY = 'pulsar.appearance.v1'

export const DEFAULT_APPEARANCE: AppearancePrefs = {
  performance: 'defi',
  music: 'winamp',
  mode: 'original',
  glow: 40,
  reduce: false,
}

export function normalizeAppearance(input: unknown): AppearancePrefs {
  if (!input || typeof input !== 'object') return { ...DEFAULT_APPEARANCE }
  const raw = input as Record<string, unknown>
  const performance =
    typeof raw.performance === 'string' && Object.hasOwn(PERFORMANCE_THEMES, raw.performance)
      ? (raw.performance as PerformanceThemeId)
      : DEFAULT_APPEARANCE.performance
  const music =
    typeof raw.music === 'string' && Object.hasOwn(MUSIC_THEMES, raw.music)
      ? (raw.music as MusicThemeId)
      : DEFAULT_APPEARANCE.music
  const mode: ColorMode = raw.mode === 'gradient' ? 'gradient' : 'original'
  const glow =
    typeof raw.glow === 'number' && Number.isFinite(raw.glow)
      ? Math.max(0, Math.min(100, Math.round(raw.glow)))
      : DEFAULT_APPEARANCE.glow
  const reduce = Boolean(raw.reduce)
  return { performance, music, mode, glow, reduce }
}

export function loadAppearance(): AppearancePrefs {
  try {
    const stored = localStorage.getItem(APPEARANCE_STORAGE_KEY)
    const raw = stored ? JSON.parse(stored) : {}
    const prefs = normalizeAppearance(raw)
    if (typeof raw?.reduce !== 'boolean') prefs.reduce = localStorage.getItem('pulsar.reduceMotion') === '1'
    return prefs
  } catch {
    return { ...DEFAULT_APPEARANCE }
  }
}

export function saveAppearance(prefs: AppearancePrefs): void {
  try {
    localStorage.setItem(APPEARANCE_STORAGE_KEY, JSON.stringify(prefs))
  } catch {
    /* Storage unavailable in private mode or SSR. */
  }
}
