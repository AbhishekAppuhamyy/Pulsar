import { Monitor, QrCode, RefreshCw, ShieldAlert, Trash2, Wifi } from 'lucide-react'
import type {
  ConnectionStateEvent,
  PairingProgressEvent,
  SavedHostInfo,
} from '../transport/androidBridge'

export function AndroidConnectOverlay({
  hosts,
  connState,
  pairing,
  onScanQr,
  onCancelPairing,
  onConnectHost,
  onForgetHost,
  onClose,
  canDismiss,
}: {
  hosts: SavedHostInfo[]
  connState: ConnectionStateEvent
  pairing: PairingProgressEvent | null
  onScanQr: () => void
  onCancelPairing: () => void
  onConnectHost: (hostId: string) => void
  onForgetHost: (hostId: string) => void
  onClose: () => void
  canDismiss: boolean
}) {
  const isPairingBusy =
    pairing !== null &&
    (pairing.state === 'connecting' || pairing.state === 'pending')

  return (
    <div className="android-overlay" role="dialog" aria-label="Connect to PC">
      <div className="android-sheet">
        <div className="android-sheet-head">
          <div className="android-brand">
            <Wifi />
            <span>PULSAR · CONNECT TO PC</span>
          </div>
          {canDismiss && (
            <button type="button" className="android-close-btn" onClick={onClose}>
              Done
            </button>
          )}
        </div>

        {(connState.state === 'revoked' || connState.state === 'pinError') && (
          <div className="android-alert error" role="alert">
            <ShieldAlert />
            <span>{connState.message}</span>
          </div>
        )}

        {connState.state === 'connecting' || connState.state === 'reconnecting' ? (
          <div className="android-alert info" role="status">
            <RefreshCw />
            <span>{connState.message ?? 'Connecting to PC…'}</span>
          </div>
        ) : null}

        {pairing && (
          <div
            className={
              pairing.state === 'error' ||
              pairing.state === 'pinError' ||
              pairing.state === 'denied' ||
              pairing.state === 'expired'
                ? 'android-alert error'
                : 'android-alert info'
            }
            role="status"
          >
            <div>
              {pairing.confirmationCode && (
                <div className="confirm-code">{pairing.confirmationCode}</div>
              )}
              <div>{pairing.message}</div>
              {isPairingBusy && (
                <button
                  type="button"
                  className="android-btn secondary"
                  style={{ marginTop: 8 }}
                  onClick={onCancelPairing}
                >
                  Cancel Pairing
                </button>
              )}
            </div>
          </div>
        )}

        <button
          type="button"
          className="android-btn primary"
          disabled={isPairingBusy}
          onClick={onScanQr}
        >
          <QrCode />
          <span>Scan Pulsar Desktop QR Code</span>
        </button>

        <div className="android-hosts-section">
          <h3>Saved PCs</h3>
          {hosts.length === 0 ? (
            <p className="android-empty">
              No paired PCs yet. Start the Private LAN server in Pulsar Desktop,
              open Pair Device, and scan the QR code.
            </p>
          ) : (
            <div className="android-host-list">
              {hosts.map((host) => {
                const isActive =
                  connState.hostId === host.hostId &&
                  (connState.state === 'connected' ||
                    connState.state === 'connecting' ||
                    connState.state === 'reconnecting')
                return (
                  <div key={host.hostId} className="android-host-card">
                    <div className="android-host-info">
                      <Monitor />
                      <div>
                        <strong>{host.computerName}</strong>
                        <small>
                          {host.address}:{host.port}
                          {host.lastConnectedAt
                            ? ` · Last ${new Date(host.lastConnectedAt).toLocaleDateString()}`
                            : ''}
                        </small>
                      </div>
                    </div>
                    <div className="android-host-actions">
                      <button
                        type="button"
                        className="android-btn primary compact"
                        disabled={isActive}
                        onClick={() => onConnectHost(host.hostId)}
                      >
                        {isActive ? 'Active' : 'Connect'}
                      </button>
                      <button
                        type="button"
                        className="android-btn danger compact"
                        aria-label={`Forget ${host.computerName}`}
                        onClick={() => onForgetHost(host.hostId)}
                      >
                        <Trash2 />
                      </button>
                    </div>
                  </div>
                )
              })}
            </div>
          )}
        </div>
      </div>
    </div>
  )
}
