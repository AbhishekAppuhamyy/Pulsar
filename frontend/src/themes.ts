import type { CSSProperties } from 'react'

function preset(
  name: string,
  background: string,
  surface: string,
  ink: string,
  accent: string,
  highlight: string,
) {
  return { name, background, surface, ink, accent, highlight }
}

export const performanceStyles = {
  classic: preset(
    'Classic Pulsar',
    '#030914',
    '#0B1729',
    '#F3F8FF',
    '#39C6FF',
    '#8EF0FF',
  ),
  jdm: preset(
    'JDM Racing',
    '#080A0C',
    '#242930',
    '#F2F4F8',
    '#FF352F',
    '#FFB020',
  ),
  defi: preset(
    'Defi Blue & White',
    '#070A10',
    '#151B24',
    '#EAF3FF',
    '#0B66FF',
    '#38BDF8',
  ),
  chrono: preset(
    'Sport Chrono',
    '#080808',
    '#292929',
    '#EDEDED',
    '#F6DC35',
    '#E83C30',
  ),
  digital: preset(
    'M Digital',
    '#070A10',
    '#152133',
    '#EBF6FF',
    '#168AFF',
    '#79C8FF',
  ),
  formula: preset(
    'Formula Racing',
    '#080B0D',
    '#192322',
    '#E8EDF1',
    '#22C55E',
    '#EAB308',
  ),
  cyber: preset(
    'Cyberpunk',
    '#070712',
    '#17142B',
    '#EEF2FF',
    '#00DCFF',
    '#E849BC',
  ),
}
export const musicStyles = {
  vintage: preset(
    'Vintage VFD',
    '#040B10',
    '#102631',
    '#B9FFFF',
    '#39E0FF',
    '#087BAA',
  ),
  amber: preset(
    'Amber Stereo',
    '#100B05',
    '#30200C',
    '#FFE2A1',
    '#FFB13B',
    '#D87912',
  ),
  winamp: preset(
    'Winamp Classic',
    '#080C09',
    '#15351C',
    '#F5E746',
    '#24D64D',
    '#FF4330',
  ),
  alpine: preset(
    'Alpine Stereo',
    '#05090F',
    '#142034',
    '#B7FF4A',
    '#00DBFF',
    '#006BFF',
  ),
  analog: preset(
    'Analog Hi-Fi',
    '#080B0F',
    '#303840',
    '#D8E2E9',
    '#7BD5FF',
    '#1875CF',
  ),
}
export type PerformanceStyle = keyof typeof performanceStyles
export type MusicStyle = keyof typeof musicStyles
export interface Appearance {
  performance: PerformanceStyle
  music: MusicStyle
  mode: 'original' | 'gradient'
  glow: number
  reduce: boolean
}
export const defaults: Appearance = {
  performance: 'classic',
  music: 'vintage',
  mode: 'original',
  glow: 40,
  reduce: false,
}
export const storageKey = 'pulsar.appearance.v1'

export function readAppearance(): Appearance {
  try {
    const raw = JSON.parse(localStorage.getItem(storageKey) ?? '{}') ?? {}
    return {
      performance: typeof raw.performance === 'string' && Object.hasOwn(performanceStyles, raw.performance)
        ? raw.performance
        : defaults.performance,
      music: typeof raw.music === 'string' && Object.hasOwn(musicStyles, raw.music) ? raw.music : defaults.music,
      mode: raw.mode === 'gradient' ? 'gradient' : 'original',
      glow: Number.isFinite(raw.glow)
        ? Math.max(0, Math.min(100, raw.glow))
        : defaults.glow,
      reduce:
        typeof raw.reduce === 'boolean'
          ? raw.reduce
          : localStorage.getItem('pulsar.reduceMotion') === '1',
    }
  } catch {
    return defaults
  }
}
export function themeTokens(style: ReturnType<typeof preset>, glow: number) {
  return {
    '--theme-bg': style.background,
    '--theme-surface': style.surface,
    '--theme-ink': style.ink,
    '--theme-accent': style.accent,
    '--theme-highlight': style.highlight,
    '--glow-radius': glow / 10 + 'px',
  } as CSSProperties
}
