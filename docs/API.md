# V1 local protocol

The production client is the native Android bridge. It connects to the exact IPv4 address and port in the desktop QR. HTTPS handles enrollment and access tickets. SignalR over WSS carries live state and media commands. Version 1 uses JSON, UTF-8, camelCase and UTC RFC 3339 timestamps with milliseconds. Opaque IDs are UUID strings. Durations and positions are milliseconds. Integers fit within JavaScript's safe range.

## HTTPS surface

| Method and path | Required credential | Success and effect |
| --- | --- | --- |
| `POST /api/v1/pairings` | `Authorization: Pairing <inviteSecret>` over pinned TLS | Body `{deviceId, deviceSecret, deviceName}`. Atomically consume the invite and reserve the new ID. Return 202 with `{state:"pending", expiresAt, retryAfterMs:2000}`. The phone and PC display the confirmation code defined in [Security](SECURITY.md). |
| `POST /api/v1/sessions` | `Authorization: Device <deviceId>.<deviceSecret>` over pinned TLS | Empty body. Pending returns 202 as above. Approved returns 200 with `{tokenType:"Bearer", accessToken, expiresAt, deviceId}`. The grant on the phone survives reconnects. |
| `GET /api/v1/snapshot` | `Authorization: Bearer <accessToken>` | 200 with `Snapshot`. Used for diagnostics or resync. Pairing and session issuance return no telemetry. |
| `/hubs/v1/dashboard` | Same bearer header on every enabled transport request | Authenticated WebSocket upgrade. Native client selects WebSockets and skips negotiation. Disable other transports. If the host exposes the standard SignalR negotiate endpoint it requires the same authorization. |

QR generation, pending approval, device listing, revocation and startup settings are local WPF operations. The hub exposes only the two client methods below. Use `Cache-Control: no-store` on HTTP results. Bound JSON bodies to 4 KiB, names to 64 characters, and reject invalid types, IDs, sizes and unknown command kinds.

HTTP errors use `application/problem+json` with `status`, `title` and stable `code`. Use 400 `invalidRequest`, 401 `invalidCredential` for absent, expired, unrecognized or revoked credentials, 409 `deviceIdInUse` for a valid invite attempting to claim an existing ID, 413 `tooLarge` and 429 `rateLimited` with `Retry-After`. Never overwrite a pairing on ID collision. The phone polls the session route using its pre-saved credential if the pairing response is lost. On an unrecognized credential after a lost response, restart with a fresh invite.

## State messages

Each event is one object with `{epoch, seq, sampledAt, data}`. The host generates a fresh epoch UUID on each process start. Sequence numbers increase per stream within an epoch. A snapshot has `{protocolVersion:1, epoch, computerName, metrics, media}`. Both stream entries hold their latest complete envelopes, or null before the first sample. The name travels only after authentication.

| Server → phone event | Data fields and meaning | Delivery |
| --- | --- | --- |
| `MetricsUpdated` | `cpu:{usagePct,tempC}`, `gpu:{name,usagePct,tempC}`, `ram:{usedBytes,totalBytes}`, `network:{adapterName,rxBytesPerSec,txBytesPerSec}`, `unavailable` | Approximately 1 Hz. All numeric readings are finite or null. Usage is 0–100. RAM usage percentage is derived on the phone. |
| `MediaUpdated` | `availability`, `sessionId`, `title`, `artist`, `album` (optional), `sourceApp`, `playback`, `positionMs`, `durationMs`, `rate`, `canPrevious`, `canPlay`, `canPause`, `canNext` | Full replacement on changes and periodic position correction while playing (target 5 s). At capture, project the Windows timeline to `sampledAt`. On receipt the phone anchors interpolation to its monotonic clock and clamps to known duration. |
| `SpectrumFrame` | `state`, `bands` (24 integers 0–255 low-to-high) and optional `stereo` (`channelLayout`, `leftRmsDbfs`, `rightRmsDbfs`, `leftPeakDbfs`, `rightPeakDbfs`, `leftLevel`, `rightLevel`, `integrationWindowMs`, `silenceFloorDbfs`) | 25 Hz target on a subscribed view. A healthy silent endpoint has `state:"silence"` and zero levels. `unavailable` sends a zero frame on transition and at subscription while unavailable. `active` carries measured energy. Drop old spectrum frames under load. |

A metrics example with a sleeping GPU and a valid zero transmit rate follows.

```json
{
  "epoch": "03f28b25-9f69-4acb-9430-20283ccee682",
  "seq": 42,
  "sampledAt": "2026-11-29T08:10:00.000Z",
  "data": {
    "cpu": { "usagePct": 17.5, "tempC": 54 },
    "gpu": { "name": "NVIDIA GeForce RTX 4060 Laptop GPU", "usagePct": null, "tempC": null },
    "ram": { "usedBytes": 7516192768, "totalBytes": 17179869184 },
    "network": { "adapterName": "Wi-Fi", "rxBytesPerSec": 125000, "txBytesPerSec": 0 },
    "unavailable": { "gpu.usagePct": "noReading", "gpu.tempC": "noReading" }
  }
}
```

`unavailable` maps each missing numeric field's dotted path to `noReading`, `accessDenied`, `warmingUp` or `providerError`. Use `noReading` when Windows cannot distinguish causes. An unknown adapter/GPU name is null. RAM total must be positive to derive a percentage. Temperature can be a valid zero.

Media availability is `available | noSession | unavailable`. Playback is `playing | paused | stopped | unknown`. Text, session ID and timeline fields allow null. An absent session clears metadata, sets playback to unknown and disables all controls. An unknown duration yields an indeterminate timeline. Advance only while playing with a valid rate and position. A source app may be a friendly name or the Windows app ID.

## Phone → server hub invocations

| Method | Argument | Completion |
| --- | --- | --- |
| `Subscribe` | `{spectrum:boolean}` | Returns the current `Snapshot` and replaces this connection's subscription. All subscribers receive metrics and media. Enable spectrum only while Now Playing is visible. |
| `ControlMedia` | `{requestId, epoch, sessionId, action}` with action `previous`, `play`, `pause` or `next` | Returns `{requestId, status}`. Status is one of `applied`, `unsupported`, `sessionChanged`, `unavailable`, `conflict`, `rateLimited` or `invalidRequest`. The play/pause button sends the explicit desired command. The next media event supplies authoritative playback state. |

Register event handlers before subscribing. On the host, register the subscription and capture its initial state under one ordering boundary. Events can arrive before the invocation result. Merge the snapshot and events by (epoch, stream, seq), discarding older or equal versions. Accept a new epoch only from the new connection's snapshot and isolate callbacks by connection generation. Retry transient connection failures with jitter and exponentially increasing delays capped at five seconds. Renew an expired ticket through the session route. Stop automatic retries on pin failure or a rejected device credential and show the re-pair action. Reconnect with a new subscription and snapshot.

The server authorizes every invocation, validates the expected session and epoch just before dispatch, then calls the corresponding GSMTC Try method. Serialize commands and retain the completion by (deviceId, requestId) for two minutes. Reserve an in-flight key before invoking Windows so concurrent retries share the original result. Reusing the key with different arguments returns `conflict`. A false result or exception returns `unavailable` unless a new check identifies an unsupported action or changed session. `applied` means the media session accepted the request. After a dropped reply, the phone refreshes state and never automatically resends a skip. A revoked or expired credential closes the connection.

Additional optional fields may be introduced within V1. Readers ignore unknown fields, reject malformed band arrays and handle unknown state values as unavailable. Breaking changes require a new route version.

## Phase 3 implementation notes

All V1 HTTPS routes (`/api/v1/pairings`, `/api/v1/sessions`, `/api/v1/snapshot`) and the WebSockets-only SignalR hub (`/hubs/v1/dashboard` with `Subscribe` and `ControlMedia`) are implemented in `Pulsar.Server` against the V1 wire types in `Pulsar.Core` using `DeterministicFixtureProvider` until Phases 4–6 connect live Windows providers. Browser-origin requests (`Origin` header) and non-on-link remote addresses are rejected with `application/problem+json`.

The authenticated loopback diagnostic telemetry response optionally includes `processorName`, the Windows processor display name or null when unavailable. This is desktop presentation metadata outside the V1 SignalR metrics envelope.
