import { Capacitor, registerPlugin, type PluginListenerHandle } from '@capacitor/core'
import type { MediaControlAction } from './protocol'

export interface SavedHostInfo {
  hostId: string
  computerName: string
  address: string
  port: number
  pairedAt: string
  lastConnectedAt: string | null
}

export interface ScanQrResult {
  cancelled: boolean
  valid?: boolean
  address?: string
  port?: number
  expiresAt?: string
  rawQr?: string
  errorCode?: string
  errorMessage?: string
}

export interface ConnectionStateEvent {
  state: 'disconnected' | 'connecting' | 'connected' | 'reconnecting' | 'revoked' | 'pinError'
  hostId: string | null
  computerName: string | null
  message: string | null
}

export interface PairingProgressEvent {
  state: 'connecting' | 'pending' | 'approved' | 'denied' | 'expired' | 'cancelled' | 'pinError' | 'error'
  confirmationCode: string | null
  message: string | null
}

export interface JsonPayloadEvent {
  json: string
}

export type OrientationPref = 'system' | 'portrait' | 'landscape'

export interface MobileDisplayPrefs {
  fullscreen: boolean
  orientation: OrientationPref
  keepAwake: boolean
  brightness: number // -1 = system default, otherwise 0.05..1.0
  defaultScreen: 0 | 1
  autoReconnect: boolean
}

export interface AndroidAppInfo {
  platform: string
  appId: string
  versionName: string
  versionCode: number
  androidSdk: number
  deviceModel: string
}

export interface PulsarBridgePlugin {
  getSavedHosts(): Promise<{ hosts: SavedHostInfo[] }>
  scanQr(): Promise<ScanQrResult>
  startPairing(options: { rawQr: string; deviceName?: string }): Promise<void>
  cancelPairing(): Promise<void>
  connectHost(options: { hostId: string }): Promise<void>
  disconnect(): Promise<void>
  forgetHost(options: { hostId: string }): Promise<{ hosts: SavedHostInfo[] }>
  setAutoReconnect(options: { enabled: boolean }): Promise<void>
  setSpectrumEnabled(options: { enabled: boolean }): Promise<void>
  controlMedia(options: {
    requestId: string
    epoch: string
    sessionId: string
    action: MediaControlAction
  }): Promise<{ requestId: string; status: string }>
  setDisplayOptions(options: {
    fullscreen?: boolean
    orientation?: OrientationPref
    keepAwake?: boolean
    brightness?: number
  }): Promise<void>
  getAppInfo(): Promise<AndroidAppInfo>
  addListener(
    eventName: 'connectionState',
    listenerFunc: (event: ConnectionStateEvent) => void,
  ): Promise<PluginListenerHandle>
  addListener(
    eventName: 'pairingProgress',
    listenerFunc: (event: PairingProgressEvent) => void,
  ): Promise<PluginListenerHandle>
  addListener(
    eventName: 'snapshot',
    listenerFunc: (event: JsonPayloadEvent) => void,
  ): Promise<PluginListenerHandle>
  addListener(
    eventName: 'metricsUpdated',
    listenerFunc: (event: JsonPayloadEvent) => void,
  ): Promise<PluginListenerHandle>
  addListener(
    eventName: 'mediaUpdated',
    listenerFunc: (event: JsonPayloadEvent) => void,
  ): Promise<PluginListenerHandle>
  addListener(
    eventName: 'spectrumFrame',
    listenerFunc: (event: JsonPayloadEvent) => void,
  ): Promise<PluginListenerHandle>
}

export const PulsarBridge = registerPlugin<PulsarBridgePlugin>('PulsarBridge')

export function isAndroidNative(): boolean {
  try {
    return Capacitor.isNativePlatform() && Capacitor.getPlatform() === 'android'
  } catch {
    return false
  }
}

export const MOBILE_PREFS_STORAGE_KEY = 'pulsar.mobile.prefs.v1'

export const DEFAULT_MOBILE_PREFS: MobileDisplayPrefs = {
  fullscreen: false,
  orientation: 'system',
  keepAwake: false,
  brightness: -1,
  defaultScreen: 0,
  autoReconnect: true,
}

export function normalizeMobilePrefs(raw: unknown): MobileDisplayPrefs {
  if (!raw || typeof raw !== 'object') return { ...DEFAULT_MOBILE_PREFS }
  const obj = raw as Record<string, unknown>
  const orientation: OrientationPref =
    obj.orientation === 'portrait' || obj.orientation === 'landscape'
      ? obj.orientation
      : 'system'
  const brightness =
    typeof obj.brightness === 'number' && Number.isFinite(obj.brightness)
      ? obj.brightness < 0
        ? -1
        : Math.max(0.05, Math.min(1, obj.brightness))
      : -1
  return {
    fullscreen: Boolean(obj.fullscreen),
    orientation,
    keepAwake: Boolean(obj.keepAwake),
    brightness,
    defaultScreen: obj.defaultScreen === 1 ? 1 : 0,
    autoReconnect: obj.autoReconnect === undefined ? true : Boolean(obj.autoReconnect),
  }
}

export function loadMobilePrefs(): MobileDisplayPrefs {
  try {
    const raw = localStorage.getItem(MOBILE_PREFS_STORAGE_KEY)
    if (!raw) return { ...DEFAULT_MOBILE_PREFS }
    return normalizeMobilePrefs(JSON.parse(raw))
  } catch {
    return { ...DEFAULT_MOBILE_PREFS }
  }
}

export function saveMobilePrefs(prefs: MobileDisplayPrefs): void {
  try {
    localStorage.setItem(MOBILE_PREFS_STORAGE_KEY, JSON.stringify(prefs))
  } catch {
    /* Ignore storage errors. */
  }
}

/**
 * Enforces the V1 API.md stream ordering contract:
 * merge snapshot & events by (epoch, stream, seq), discarding stale or duplicate envelopes.
 */
export function shouldAcceptStreamEnvelope(
  currentEpoch: string | null,
  lastSeq: number,
  incomingEpoch: string | null | undefined,
  incomingSeq: number | null | undefined,
): boolean {
  if (!currentEpoch || !incomingEpoch || incomingEpoch !== currentEpoch) {
    return false
  }
  if (typeof incomingSeq !== 'number' || !Number.isFinite(incomingSeq)) {
    return false
  }
  return incomingSeq > lastSeq
}
