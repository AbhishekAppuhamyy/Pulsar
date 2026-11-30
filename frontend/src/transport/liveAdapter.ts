import {
  isValidSpectrumPayload,
  PREVIEW_TOKEN_HEADER,
  type LiveDiagnosticPayload,
  type LiveSpectrumPayload,
  type MediaControlAction,
  type StreamEnvelope,
} from './protocol'

export interface LiveCommandOutcome {
  ok: boolean
  status: string
  errorMessage: string | null
}

const ERROR_MESSAGES: Record<string, string> = {
  unsupported: 'Action is not supported by this media player.',
  sessionChanged: 'Media session changed — please try again.',
  rateLimited: 'Playback command rate limited — wait a moment.',
  invalidRequest: 'Invalid playback command request.',
  conflict: 'Conflicting playback command request.',
  unavailable: 'Playback command failed in Windows media session.',
}

export async function fetchLiveTelemetry(
  token: string,
  signal?: AbortSignal,
): Promise<LiveDiagnosticPayload> {
  const res = await fetch('/api/diagnostic/telemetry', {
    cache: 'no-store',
    headers: { [PREVIEW_TOKEN_HEADER]: token },
    signal,
  })
  if (!res.ok) throw new Error(`HTTP ${res.status}`)
  return (await res.json()) as LiveDiagnosticPayload
}

export async function postLiveGpuSelection(
  token: string,
  gpuId: string,
): Promise<void> {
  await fetch('/api/diagnostic/gpu', {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      [PREVIEW_TOKEN_HEADER]: token,
    },
    body: JSON.stringify({ gpuId }),
  })
}

export async function postLiveNetworkSelection(
  token: string,
  adapterId: string,
): Promise<void> {
  await fetch('/api/diagnostic/network', {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      [PREVIEW_TOKEN_HEADER]: token,
    },
    body: JSON.stringify({ adapterId }),
  })
}

export async function postLiveMediaSessionSelection(
  token: string,
  sessionId: string,
): Promise<void> {
  await fetch('/api/diagnostic/media/session', {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      [PREVIEW_TOKEN_HEADER]: token,
    },
    body: JSON.stringify({ sessionId }),
  })
}

export async function postLiveMediaControl(
  token: string,
  epoch: string,
  sessionId: string,
  action: MediaControlAction,
): Promise<LiveCommandOutcome> {
  const requestId =
    typeof crypto !== 'undefined' && 'randomUUID' in crypto
      ? crypto.randomUUID()
      : String(Date.now())
  try {
    const res = await fetch('/api/diagnostic/media/control', {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        [PREVIEW_TOKEN_HEADER]: token,
      },
      body: JSON.stringify({ requestId, epoch, sessionId, action }),
    })
    let status = 'unavailable'
    try {
      const body = (await res.json()) as { status?: string }
      if (typeof body?.status === 'string') status = body.status
    } catch {
      /* Ignore non-JSON body. */
    }
    if (res.ok && status === 'applied') {
      return { ok: true, status, errorMessage: null }
    }
    return {
      ok: false,
      status,
      errorMessage:
        ERROR_MESSAGES[status] ?? `Playback command failed (${status}).`,
    }
  } catch {
    return {
      ok: false,
      status: 'networkError',
      errorMessage: 'Could not reach live host for playback command.',
    }
  }
}

/**
 * Connects to the token-protected 25 Hz WASAPI loopback SSE stream.
 * Pushes incoming payloads directly into the callback with zero React state overhead.
 */
export function openLiveAudioStream(
  token: string,
  onPayload: (payload: LiveSpectrumPayload) => void,
  onUnavailable: () => void,
): () => void {
  let controller: AbortController
  let cancelled = false
  let retry: ReturnType<typeof setTimeout>
  let epoch = ''
  let seq = -1

  async function run() {
    controller = new AbortController()
    let lastFrame = performance.now()
    const watchdog = setInterval(() => {
      if (performance.now() - lastFrame > 2000) controller.abort()
    }, 500)
    try {
      const response = await fetch('/api/diagnostic/audio', {
        cache: 'no-store',
        headers: { [PREVIEW_TOKEN_HEADER]: token },
        signal: controller.signal,
      })
      if (!response.ok || !response.body) {
        throw new Error(`HTTP ${response.status}`)
      }
      const reader = response.body.getReader()
      const decoder = new TextDecoder()
      let buffer = ''

      while (!cancelled) {
        const { value, done } = await reader.read()
        if (done) break
        buffer += decoder.decode(value, { stream: true })
        let boundary = buffer.indexOf('\n\n')
        while (boundary >= 0) {
          const chunk = buffer.slice(0, boundary)
          buffer = buffer.slice(boundary + 2)
          boundary = buffer.indexOf('\n\n')
          for (const line of chunk.split('\n')) {
            if (!line.startsWith('data: ')) continue
            try {
              const env = JSON.parse(
                line.slice(6),
              ) as StreamEnvelope<LiveSpectrumPayload>
              if (isValidSpectrumPayload(env?.data) && Number.isSafeInteger(env.seq) &&
                  (env.epoch !== epoch || env.seq > seq)) {
                epoch = env.epoch
                seq = env.seq
                lastFrame = performance.now()
                onPayload(env.data)
              }
            } catch {
              /* Ignore malformed chunk. */
            }
          }
        }
      }
    } catch {
      // HTTP failure, closed connection or frame timeout. Retry while visible.
    } finally {
      clearInterval(watchdog)
      if (!cancelled) {
        onUnavailable()
        retry = setTimeout(() => void run(), 1000)
      }
    }
  }

  void run()
  return () => {
    cancelled = true
    clearTimeout(retry)
    controller.abort()
  }
}
