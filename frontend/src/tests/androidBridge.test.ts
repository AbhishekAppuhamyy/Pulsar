import { describe, expect, it } from 'vitest'
import { createElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { AndroidConnectOverlay } from '../components/AndroidConnectOverlay'
import {
  DEFAULT_MOBILE_PREFS,
  isAndroidNative,
  normalizeMobilePrefs,
  shouldAcceptStreamEnvelope,
} from '../transport/androidBridge'

describe('androidBridge helpers', () => {
  it('returns false for isAndroidNative in Node/browser test runtime', () => {
    expect(isAndroidNative()).toBe(false)
  })

  it('normalizes mobile display preferences safely', () => {
    expect(normalizeMobilePrefs(null)).toEqual(DEFAULT_MOBILE_PREFS)
    expect(
      normalizeMobilePrefs({
        fullscreen: true,
        orientation: 'landscape',
        keepAwake: true,
        brightness: 0.75,
        defaultScreen: 1,
        autoReconnect: false,
      }),
    ).toEqual({
      fullscreen: true,
      orientation: 'landscape',
      keepAwake: true,
      brightness: 0.75,
      defaultScreen: 1,
      autoReconnect: false,
    })

    // Clamps out-of-range brightness & unknown orientation
    expect(
      normalizeMobilePrefs({
        orientation: 'upsideDown',
        brightness: 5,
        defaultScreen: 99,
      }),
    ).toEqual({
      ...DEFAULT_MOBILE_PREFS,
      orientation: 'system',
      brightness: 1,
      defaultScreen: 0,
    })
  })

  it('enforces (epoch, stream, seq) monotonic envelope acceptance', () => {
    expect(shouldAcceptStreamEnvelope('e1', 5, 'e1', 6)).toBe(true)
    expect(shouldAcceptStreamEnvelope('e1', 5, 'e1', 5)).toBe(false)
    expect(shouldAcceptStreamEnvelope('e1', 5, 'e1', 4)).toBe(false)
    expect(shouldAcceptStreamEnvelope('e1', 5, 'e2', 10)).toBe(false)
    expect(shouldAcceptStreamEnvelope(null, -1, 'e1', 0)).toBe(false)
    expect(shouldAcceptStreamEnvelope('e1', -1, 'e1', 0)).toBe(true)
  })
})

describe('AndroidConnectOverlay rendering', () => {
  it('renders empty state, saved PCs, pending confirmation code, and revoked alert', () => {
    const emptyHtml = renderToStaticMarkup(
      createElement(AndroidConnectOverlay, {
        hosts: [],
        connState: {
          state: 'disconnected',
          hostId: null,
          computerName: null,
          message: null,
        },
        pairing: null,
        onScanQr: () => {},
        onSubmitManualQr: () => {},
        onCancelPairing: () => {},
        onConnectHost: () => {},
        onForgetHost: () => {},
        onClose: () => {},
        canDismiss: false,
      }),
    )
    expect(emptyHtml).toContain('Scan Pulsar Desktop QR Code')
    expect(emptyHtml).toContain('Paste Pairing Code (No Camera)')
    expect(emptyHtml).toContain('No paired PCs yet')

    const activeHtml = renderToStaticMarkup(
      createElement(AndroidConnectOverlay, {
        hosts: [
          {
            hostId: 'host-1',
            computerName: 'WORKSTATION-PC',
            address: '192.168.1.42',
            port: 44312,
            pairedAt: '2026-06-01T10:00:00Z',
            lastConnectedAt: null,
          },
        ],
        connState: {
          state: 'revoked',
          hostId: 'host-1',
          computerName: 'WORKSTATION-PC',
          message: 'This phone was revoked on Pulsar Desktop.',
        },
        pairing: {
          state: 'pending',
          confirmationCode: 'BA78-16BF',
          message: 'Confirm code BA78-16BF on Pulsar Desktop.',
        },
        onScanQr: () => {},
        onSubmitManualQr: () => {},
        onCancelPairing: () => {},
        onConnectHost: () => {},
        onForgetHost: () => {},
        onClose: () => {},
        canDismiss: true,
      }),
    )
    expect(activeHtml).toContain('WORKSTATION-PC')
    expect(activeHtml).toContain('192.168.1.42:44312')
    expect(activeHtml).toContain('BA78-16BF')
    expect(activeHtml).toContain('This phone was revoked on Pulsar Desktop.')
    expect(activeHtml).toContain('Cancel Pairing')
  })
})
