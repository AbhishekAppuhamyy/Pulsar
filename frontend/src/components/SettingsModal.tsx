import { X } from 'lucide-react'
import {
  DEFAULT_APPEARANCE,
  MUSIC_THEMES,
  PERFORMANCE_THEMES,
  type AppearancePrefs,
  type ColorMode,
  type MusicThemeId,
  type PerformanceThemeId,
} from '../state/appearance'
import type {
  AndroidAppInfo,
  MobileDisplayPrefs,
  OrientationPref,
} from '../transport/androidBridge'
import type { Scenario } from '../transport/fixtures'
import type {
  GpuAdapterOption,
  MediaSessionOption,
  NetworkAdapterOption,
} from '../transport/protocol'

export function SettingsModal({
  dialogRef,
  isLive,
  isAndroid = false,
  appearance,
  onAppearanceChange,
  scenario,
  onScenarioChange,
  availableGpus,
  selectedGpuId,
  onSelectGpu,
  availableNics,
  selectedNicId,
  onSelectNic,
  availableMediaSessions,
  selectedMediaSessionId,
  onSelectMediaSession,
  mobilePrefs,
  onMobilePrefsChange,
  onOpenAndroidConnect,
  onDisconnectAndroid,
  androidConnected = false,
  androidAppInfo = null,
}: {
  dialogRef: React.RefObject<HTMLDialogElement | null>
  isLive: boolean
  isAndroid?: boolean
  appearance: AppearancePrefs
  onAppearanceChange: (next: AppearancePrefs) => void
  scenario: Scenario
  onScenarioChange: (next: Scenario) => void
  availableGpus: GpuAdapterOption[]
  selectedGpuId: string | null
  onSelectGpu: (id: string) => void
  availableNics: NetworkAdapterOption[]
  selectedNicId: string | null
  onSelectNic: (id: string) => void
  availableMediaSessions: MediaSessionOption[]
  selectedMediaSessionId: string | null
  onSelectMediaSession: (id: string) => void
  mobilePrefs?: MobileDisplayPrefs
  onMobilePrefsChange?: (next: MobileDisplayPrefs) => void
  onOpenAndroidConnect?: () => void
  onDisconnectAndroid?: () => void
  androidConnected?: boolean
  androidAppInfo?: AndroidAppInfo | null
}) {
  return (
    <dialog
      ref={dialogRef}
      className="settings-dialog"
      aria-labelledby="settings-title"
    >
      <div className="dialog-head">
        <h2 id="settings-title">
          {isLive ? 'Telemetry & Instrument Settings' : 'Fixture & Instrument Settings'}
        </h2>
        <button
          type="button"
          className="icon-btn"
          aria-label="Close settings"
          onClick={() => dialogRef.current?.close()}
        >
          <X />
        </button>
      </div>

      <div className="dialog-body">
        <fieldset className="preset-group">
          <legend>Performance Cluster Theme</legend>
          <div className="preset-grid">
            {(
              Object.entries(PERFORMANCE_THEMES) as [
                PerformanceThemeId,
                (typeof PERFORMANCE_THEMES)[PerformanceThemeId],
              ][]
            ).map(([id, meta]) => (
              <button
                key={id}
                type="button"
                className="preset-btn"
                aria-pressed={appearance.performance === id}
                onClick={() =>
                  onAppearanceChange({ ...appearance, performance: id })
                }
              >
                <span
                  className="swatch"
                  style={{
                    background:
                      id === 'defi'
                        ? '#ffffff'
                        : meta.bg,
                    borderColor: meta.accent,
                  }}
                />
                <span>{meta.name}</span>
              </button>
            ))}
          </div>
        </fieldset>

        <fieldset className="preset-group">
          <legend>Now Playing Stereo Theme</legend>
          <div className="preset-grid">
            {(
              Object.entries(MUSIC_THEMES) as [
                MusicThemeId,
                (typeof MUSIC_THEMES)[MusicThemeId],
              ][]
            ).map(([id, meta]) => (
              <button
                key={id}
                type="button"
                className="preset-btn"
                aria-pressed={appearance.music === id}
                onClick={() => onAppearanceChange({ ...appearance, music: id })}
              >
                <span
                  className="swatch"
                  style={{ background: meta.bg, borderColor: meta.accent }}
                />
                <span>{meta.name}</span>
              </button>
            ))}
          </div>
        </fieldset>

        <div className="control-row">
          <label>
            Color mode
            <select
              value={appearance.mode}
              onChange={(e) =>
                onAppearanceChange({
                  ...appearance,
                  mode: e.target.value as ColorMode,
                })
              }
            >
              <option value="original">Original automotive</option>
              <option value="gradient">Gradient highlight</option>
            </select>
          </label>

          <label>
            Instrument illumination
            <input type="range" min="0" max="100" value={appearance.glow}
              onChange={e => onAppearanceChange({ ...appearance, glow: Number(e.target.value) })} />
          </label>
          <label className="checkbox-row">
            <input
              type="checkbox"
              checked={appearance.reduce}
              onChange={(e) =>
                onAppearanceChange({ ...appearance, reduce: e.target.checked })
              }
            />
            <span>Reduced motion</span>
          </label>
        </div>

        {isAndroid && mobilePrefs && onMobilePrefsChange ? (
          <fieldset className="preset-group">
            <legend>Mobile Display &amp; Connection</legend>
            <div className="device-controls">
              <label>
                Orientation lock
                <select
                  value={mobilePrefs.orientation}
                  onChange={(e) =>
                    onMobilePrefsChange({
                      ...mobilePrefs,
                      orientation: e.target.value as OrientationPref,
                    })
                  }
                >
                  <option value="system">System auto-rotate</option>
                  <option value="landscape">Landscape</option>
                  <option value="portrait">Portrait</option>
                </select>
              </label>

              <label>
                Default dashboard on launch
                <select
                  value={String(mobilePrefs.defaultScreen)}
                  onChange={(e) =>
                    onMobilePrefsChange({
                      ...mobilePrefs,
                      defaultScreen: e.target.value === '1' ? 1 : 0,
                    })
                  }
                >
                  <option value="0">Performance</option>
                  <option value="1">Now Playing</option>
                </select>
              </label>

              <label>
                Dashboard brightness (
                {mobilePrefs.brightness < 0
                  ? 'System'
                  : `${Math.round(mobilePrefs.brightness * 100)}%`}
                )
                <input
                  type="range"
                  min="0"
                  max="100"
                  value={
                    mobilePrefs.brightness < 0
                      ? 0
                      : Math.round(mobilePrefs.brightness * 100)
                  }
                  onChange={(e) => {
                    const v = Number(e.target.value)
                    onMobilePrefsChange({
                      ...mobilePrefs,
                      brightness: v <= 4 ? -1 : v / 100,
                    })
                  }}
                />
              </label>

              <label className="checkbox-row">
                <input
                  type="checkbox"
                  checked={mobilePrefs.fullscreen}
                  onChange={(e) =>
                    onMobilePrefsChange({
                      ...mobilePrefs,
                      fullscreen: e.target.checked,
                    })
                  }
                />
                <span>Immersive fullscreen</span>
              </label>

              <label className="checkbox-row">
                <input
                  type="checkbox"
                  checked={mobilePrefs.keepAwake}
                  onChange={(e) =>
                    onMobilePrefsChange({
                      ...mobilePrefs,
                      keepAwake: e.target.checked,
                    })
                  }
                />
                <span>Keep screen awake while dashboard is visible</span>
              </label>

              <label className="checkbox-row">
                <input
                  type="checkbox"
                  checked={mobilePrefs.autoReconnect}
                  onChange={(e) =>
                    onMobilePrefsChange({
                      ...mobilePrefs,
                      autoReconnect: e.target.checked,
                    })
                  }
                />
                <span>Auto-reconnect to last paired PC</span>
              </label>

              <div className="android-settings-actions">
                {onOpenAndroidConnect && (
                  <button
                    type="button"
                    className="android-btn primary compact"
                    onClick={onOpenAndroidConnect}
                  >
                    Saved PCs / Pair PC
                  </button>
                )}
                {androidConnected && onDisconnectAndroid && (
                  <button
                    type="button"
                    className="android-btn secondary compact"
                    onClick={onDisconnectAndroid}
                  >
                    Disconnect
                  </button>
                )}
              </div>

              {androidAppInfo && (
                <div className="android-app-meta">
                  Pulsar Mobile v{androidAppInfo.versionName} (SDK{' '}
                  {androidAppInfo.androidSdk}) · {androidAppInfo.deviceModel}
                </div>
              )}
            </div>
          </fieldset>
        ) : isLive ? (
          <div className="device-controls">
            {availableGpus.length > 0 && (
              <label>
                Monitored GPU
                <select
                  value={selectedGpuId ?? ''}
                  onChange={(e) => onSelectGpu(e.target.value)}
                >
                  {availableGpus.map((gpu) => (
                    <option key={gpu.id} value={gpu.id}>
                      {gpu.displayLabel}
                    </option>
                  ))}
                </select>
              </label>
            )}
            {availableNics.length > 0 && (
              <label>
                Network adapter
                <select
                  value={selectedNicId ?? ''}
                  onChange={(e) => onSelectNic(e.target.value)}
                >
                  {availableNics.map((nic) => (
                    <option key={nic.id} value={nic.id}>
                      {nic.name}
                    </option>
                  ))}
                </select>
              </label>
            )}
            <label>
              Media session
              <select
                value={selectedMediaSessionId ?? 'auto'}
                onChange={(e) => onSelectMediaSession(e.target.value)}
              >
                <option value="auto">Auto (active Windows session)</option>
                {availableMediaSessions.map((session) => (
                  <option key={session.sessionId} value={session.sessionId}>
                    {session.displayLabel}
                  </option>
                ))}
              </select>
            </label>
          </div>
        ) : (
          <label>
            Simulated fixture scenario
            <select
              value={scenario}
              onChange={(e) => onScenarioChange(e.target.value as Scenario)}
            >
              <option value="normal">Connected</option>
              <option value="missing">GPU sensors unavailable</option>
              <option value="disconnected">Connection interrupted</option>
              <option value="noAudio">Audio output unavailable</option>
              <option value="noSession">No media session</option>
            </select>
          </label>
        )}

        <button
          type="button"
          className="reset-btn"
          onClick={() => onAppearanceChange({ ...DEFAULT_APPEARANCE })}
        >
          Reset appearance to defaults
        </button>
      </div>
    </dialog>
  )
}
