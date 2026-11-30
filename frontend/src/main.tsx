import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { createRoot } from 'react-dom/client'
import {
  Activity,
  AudioLines,
  Expand,
  FlaskConical,
  Minimize,
  Monitor,
  Settings2,
  X,
} from 'lucide-react'
import { Swiper, SwiperSlide } from 'swiper/react'
import type { Swiper as Slider } from 'swiper'
import 'swiper/css'
import '@fontsource/space-grotesk/latin-500.css'
import '@fontsource/space-grotesk/latin-700.css'
import '@fontsource/jetbrains-mono/latin-400.css'
import './style.css'
import './themes.css'
import { AppearanceSettings } from './AppearanceSettings'
import { readAppearance, storageKey } from './themes'
import { sample, type Sample, type Scenario } from './transport/fixtures'
import {
  emptySample,
  metricsDataToSample,
  PREVIEW_TOKEN_HEADER,
  readLivePreviewToken,
  type GpuAdapterOption,
  type LiveDiagnosticPayload,
  type MediaControlAction,
  type MediaData,
  type MediaSessionOption,
  type NetworkAdapterOption,
} from './transport/protocol'
import { Performance } from './Performance'
import { Player } from './Player'

const labels = ['Performance', 'Now Playing']
const start = performance.now()
function tick() {
  return Math.floor((performance.now() - start) / 1000)
}
function initialFixtureHistory() {
  return Array.from({ length: 60 }, (_, i) => sample(tick() + i - 59))
}
function emptyHistory(): (Sample | null)[] {
  return Array.from({ length: 60 }, () => null)
}
function sameJson<T>(a: T, b: T): boolean {
  return JSON.stringify(a) === JSON.stringify(b)
}
function sameMedia(a: MediaData | null, b: MediaData | null): boolean {
  if (a === b) return true
  if (!a || !b) return false
  return (
    a.availability === b.availability &&
    a.sessionId === b.sessionId &&
    a.sourceApp === b.sourceApp &&
    a.title === b.title &&
    a.artist === b.artist &&
    a.album === b.album &&
    a.playback === b.playback &&
    a.positionMs === b.positionMs &&
    a.durationMs === b.durationMs &&
    a.rate === b.rate &&
    a.canPlay === b.canPlay &&
    a.canPause === b.canPause &&
    a.canNext === b.canNext &&
    a.canPrevious === b.canPrevious
  )
}

function App() {
  const [liveToken] = useState<string | null>(() => readLivePreviewToken())
  const isLive = liveToken !== null
  useEffect(() => {
    document.title = isLive
      ? 'Pulsar · Live telemetry'
      : 'Pulsar · Fixture preview'
  }, [isLive])

  const slider = useRef<Slider | null>(null)
  const settings = useRef<HTMLDialogElement>(null)
  const [page, setPage] = useState(0)
  const [scenario, setScenario] = useState<Scenario>('normal')
  const [hidden, setHidden] = useState(document.hidden)
  const [systemReduce, setSystemReduce] = useState(
    matchMedia('(prefers-reduced-motion: reduce)').matches,
  )
  const [appearance, setAppearance] = useState(readAppearance)
  useEffect(() => {
    try {
      localStorage.setItem(storageKey, JSON.stringify(appearance))
    } catch {
      /* Session-only preferences when storage is unavailable. */
    }
  }, [appearance])
  useEffect(() => {
    slider.current?.updateAutoHeight(0)
  }, [appearance])
  const [full, setFull] = useState(!!document.fullscreenElement)
  const [fullError, setFullError] = useState('')
  const reduced = systemReduce || appearance.reduce

  const [history, setHistory] = useState<(Sample | null)[]>(() =>
    isLive ? emptyHistory() : initialFixtureHistory(),
  )
  const [latestSample, setLatestSample] = useState<Sample>(() =>
    isLive ? emptySample : sample(tick()),
  )
  const [computerName, setComputerName] = useState<string>(
    isLive ? 'Connecting…' : 'PULSAR-DEMO',
  )
  const [availableGpus, setAvailableGpus] = useState<GpuAdapterOption[]>([])
  const [selectedGpuId, setSelectedGpuId] = useState<string | null>(null)
  const [liveGpuName, setLiveGpuName] = useState<string | null>(null)
  const [availableNics, setAvailableNics] = useState<NetworkAdapterOption[]>([])
  const [selectedNicId, setSelectedNicId] = useState<string | null>(null)
  const [liveEpoch, setLiveEpoch] = useState<string | null>(null)
  const [liveMedia, setLiveMedia] = useState<MediaData | null>(null)
  const [liveMediaAnchoredAt, setLiveMediaAnchoredAt] = useState(() =>
    performance.now(),
  )
  const [availableMediaSessions, setAvailableMediaSessions] = useState<
    MediaSessionOption[]
  >([])
  const [selectedMediaSessionId, setSelectedMediaSessionId] = useState<
    string | null
  >(null)
  const [mediaCommandError, setMediaCommandError] = useState<string | null>(
    null,
  )
  const pollNowRef = useRef<(() => Promise<void>) | null>(null)
  const [liveConnected, setLiveConnected] = useState(false)

  const lastTick = useRef(tick())
  const lastGoodTick = useRef(tick())
  const [age, setAge] = useState(0)
  const lost = isLive ? !liveConnected : scenario === 'disconnected'

  useEffect(() => {
    const query = matchMedia('(prefers-reduced-motion: reduce)')
    const motion = () => setSystemReduce(query.matches)
    const visible = () => setHidden(document.hidden)
    const fullscreen = () => setFull(!!document.fullscreenElement)
    query.addEventListener('change', motion)
    document.addEventListener('visibilitychange', visible)
    document.addEventListener('fullscreenchange', fullscreen)
    return () => {
      query.removeEventListener('change', motion)
      document.removeEventListener('visibilitychange', visible)
      document.removeEventListener('fullscreenchange', fullscreen)
    }
  }, [])

  // Fixture-mode 1 Hz sampler (default browser entry point).
  useEffect(() => {
    if (isLive) return
    if (hidden || (page !== 0 && !lost)) return
    function update() {
      const t = tick()
      const elapsed = Math.min(60, Math.max(0, t - lastTick.current))
      const point = lost ? null : sample(t, scenario === 'missing')
      if (point) {
        lastGoodTick.current = t
        setLatestSample(point)
      }
      setAge(t - lastGoodTick.current)
      setHistory((current) => {
        if (elapsed === 0) return [...current.slice(0, -1), point]
        const next = current.slice(elapsed)
        for (let i = elapsed - 1; i > 0; i--) next.push(null)
        return [...next, point]
      })
      lastTick.current = t
    }
    update()
    const id = setInterval(update, 1000)
    return () => clearInterval(id)
  }, [isLive, page, scenario, hidden, lost])

  // Keep latest live telemetry buffered in refs so hidden Performance slide never re-renders while on Now Playing.
  const pageRef = useRef(page)
  pageRef.current = page
  const bufferedHistoryRef = useRef<(Sample | null)[]>(
    isLive ? emptyHistory() : [],
  )
  const bufferedSampleRef = useRef<Sample>(emptySample)
  const bufferedDirtyRef = useRef(false)

  useEffect(() => {
    if (!isLive || page !== 0 || !bufferedDirtyRef.current) return
    bufferedDirtyRef.current = false
    setLatestSample(bufferedSampleRef.current)
    setHistory([...bufferedHistoryRef.current])
  }, [isLive, page])

  // Live loopback diagnostic preview 1 Hz poller (strictly token-authenticated on 127.0.0.1).
  useEffect(() => {
    if (!isLive || !liveToken || hidden) return
    let cancelled = false
    let inFlight = false

    async function poll() {
      if (inFlight) return
      inFlight = true
      const t = tick()
      try {
        const res = await fetch('/api/diagnostic/telemetry', {
          cache: 'no-store',
          headers: { [PREVIEW_TOKEN_HEADER]: liveToken! },
        })
        if (!res.ok) throw new Error(`HTTP ${res.status}`)
        const payload = (await res.json()) as LiveDiagnosticPayload
        if (cancelled) return

        setComputerName((prev) =>
          prev === payload.computerName ? prev : payload.computerName,
        )
        setAvailableGpus((prev) =>
          sameJson(prev, payload.availableGpus) ? prev : payload.availableGpus,
        )
        setSelectedGpuId((prev) =>
          prev === payload.selectedGpuId ? prev : payload.selectedGpuId,
        )
        setAvailableNics((prev) =>
          sameJson(prev, payload.availableNetworkAdapters)
            ? prev
            : payload.availableNetworkAdapters,
        )
        setSelectedNicId((prev) =>
          prev === payload.selectedNetworkAdapterId
            ? prev
            : payload.selectedNetworkAdapterId,
        )
        const nextEpoch = payload.snapshot?.epoch ?? null
        setLiveEpoch((prev) => (prev === nextEpoch ? prev : nextEpoch))

        const nextMedia = payload.snapshot?.media?.data ?? null
        setLiveMedia((prev) => {
          if (sameMedia(prev, nextMedia)) return prev
          setLiveMediaAnchoredAt(performance.now())
          return nextMedia
        })
        const nextSessions = payload.availableMediaSessions ?? []
        setAvailableMediaSessions((prev) =>
          sameJson(prev, nextSessions) ? prev : nextSessions,
        )
        const nextSessionId = payload.selectedMediaSessionId ?? null
        setSelectedMediaSessionId((prev) =>
          prev === nextSessionId ? prev : nextSessionId,
        )
        setLiveConnected((prev) => (prev ? prev : true))

        const metrics = payload.snapshot?.metrics?.data
        const nextGpuName = metrics?.gpu?.name ?? null
        setLiveGpuName((prev) => (prev === nextGpuName ? prev : nextGpuName))
        const point = metrics ? metricsDataToSample(metrics) : emptySample
        lastGoodTick.current = t
        setAge((prev) => (prev === 0 ? prev : 0))

        bufferedSampleRef.current = point
        const nextHistory = [...bufferedHistoryRef.current.slice(1), point]
        bufferedHistoryRef.current = nextHistory
        if (pageRef.current === 0) {
          bufferedDirtyRef.current = false
          setLatestSample(point)
          setHistory(nextHistory)
        } else {
          bufferedDirtyRef.current = true
        }
      } catch {
        if (cancelled) return
        setLiveConnected((prev) => (prev ? false : prev))
        const nextAge = t - lastGoodTick.current
        setAge((prev) => (prev === nextAge ? prev : nextAge))
        const nextHistory = [...bufferedHistoryRef.current.slice(1), null]
        bufferedHistoryRef.current = nextHistory
        if (pageRef.current === 0) {
          bufferedDirtyRef.current = false
          setHistory(nextHistory)
        } else {
          bufferedDirtyRef.current = true
        }
      } finally {
        inFlight = false
      }
    }

    pollNowRef.current = poll
    void poll()
    const id = setInterval(() => void poll(), 1000)
    return () => {
      cancelled = true
      if (pollNowRef.current === poll) pollNowRef.current = null
      clearInterval(id)
    }
  }, [isLive, liveToken, hidden])

  async function selectGpu(gpuId: string) {
    if (!liveToken) return
    setSelectedGpuId(gpuId)
    try {
      await fetch('/api/diagnostic/gpu', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          [PREVIEW_TOKEN_HEADER]: liveToken,
        },
        body: JSON.stringify({ gpuId }),
      })
    } catch {
      /* Next poll reflects server state. */
    }
  }

  async function selectNetworkAdapter(adapterId: string) {
    if (!liveToken) return
    setSelectedNicId(adapterId)
    try {
      await fetch('/api/diagnostic/network', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          [PREVIEW_TOKEN_HEADER]: liveToken,
        },
        body: JSON.stringify({ adapterId }),
      })
    } catch {
      /* Next poll reflects server state. */
    }
  }

  async function selectMediaSession(sessionId: string) {
    if (!liveToken) return
    setSelectedMediaSessionId(sessionId === 'auto' ? null : sessionId)
    try {
      await fetch('/api/diagnostic/media/session', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          [PREVIEW_TOKEN_HEADER]: liveToken,
        },
        body: JSON.stringify({ sessionId }),
      })
    } catch {
      /* Next poll reflects server state. */
    }
  }

  const liveControlContextRef = useRef({ liveToken, liveEpoch, liveMedia })
  liveControlContextRef.current = { liveToken, liveEpoch, liveMedia }

  const controlLiveMedia = useCallback(async (action: MediaControlAction) => {
    const {
      liveToken: token,
      liveEpoch: epoch,
      liveMedia: media,
    } = liveControlContextRef.current
    if (!token || !epoch || !media?.sessionId) {
      setMediaCommandError('No active media session available for playback control.')
      return
    }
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
        body: JSON.stringify({
          requestId,
          epoch,
          sessionId: media.sessionId,
          action,
        }),
      })
      let status = 'unavailable'
      try {
        const body = (await res.json()) as { status?: string }
        if (typeof body?.status === 'string') status = body.status
      } catch {
        /* Ignore non-JSON error body. */
      }

      if (res.ok && status === 'applied') {
        setMediaCommandError(null)
        // Refresh from confirmed Windows GSMTC state shortly after dispatch.
        window.setTimeout(() => void pollNowRef.current?.(), 220)
        return
      }

      const messageByStatus: Record<string, string> = {
        unsupported: `Action "${action}" is not supported by this media player.`,
        sessionChanged: 'Media session changed — please try again.',
        rateLimited: 'Playback command rate limited — wait a moment.',
        invalidRequest: 'Invalid playback command request.',
        conflict: 'Conflicting playback command request.',
        unavailable: `Playback command "${action}" failed in Windows media session.`,
      }
      setMediaCommandError(
        messageByStatus[status] ?? `Playback command failed (${status}).`,
      )
      void pollNowRef.current?.()
    } catch {
      setMediaCommandError('Could not reach live host for playback command.')
    }
  }, [])

  const onControlLiveMedia = useCallback(
    (action: MediaControlAction) => {
      void controlLiveMedia(action)
    },
    [controlLiveMedia],
  )

  const liveMediaProp = useMemo(
    () =>
      isLive
        ? {
            connected: liveConnected,
            token: liveToken,
            media: liveMedia,
            anchoredAt: liveMediaAnchoredAt,
            commandError: mediaCommandError,
            onControl: onControlLiveMedia,
          }
        : undefined,
    [
      isLive,
      liveConnected,
      liveToken,
      liveMedia,
      liveMediaAnchoredAt,
      mediaCommandError,
      onControlLiveMedia,
    ],
  )

  async function fullscreen() {
    try {
      if (document.fullscreenElement) await document.exitFullscreen()
      else await document.documentElement.requestFullscreen()
      setFullError('')
    } catch {
      setFullError('Fullscreen unavailable in this browser.')
    }
  }

  return (
    <main data-reduced={reduced} data-mode={appearance.mode}>
      <header>
        <div className="brand">
          <svg viewBox="0 0 46 28" aria-hidden="true">
            <path d="M1 16h9l5-9 5 17 7-22 4 17 4-7 3 4h7" />
          </svg>
          PULSAR
        </div>
        <nav aria-label="Dashboard">
          {labels.map((label, i) => (
            <button
              key={label}
              aria-pressed={page === i}
              onClick={() => slider.current?.slideTo(i, reduced ? 0 : 280)}
            >
              {i ? <AudioLines /> : <Activity />}
              {label}
            </button>
          ))}
        </nav>
        <div className="tools">
          <span className="badge">
            {isLive ? <Activity /> : <FlaskConical />}
            {isLive ? 'Live PC telemetry' : 'Fixture data'}
          </span>
          <button
            aria-label={isLive ? 'Telemetry settings' : 'Fixture settings'}
            onClick={() => settings.current?.showModal()}
          >
            <Settings2 />
          </button>
          <button
            aria-label={full ? 'Exit fullscreen' : 'Enter fullscreen'}
            disabled={!document.fullscreenEnabled}
            onClick={fullscreen}
          >
            {full ? <Minimize /> : <Expand />}
          </button>
        </div>
      </header>
      {fullError && <p role="status">{fullError}</p>}
      <div className="mast">
        <div>
          <div className="section-id">
            <i />
            {page
              ? isLive
                ? 'WINDOWS MEDIA SESSION'
                : 'AUDIO OUTPUT'
              : isLive
                ? 'LIVE HARDWARE TELEMETRY'
                : 'SYSTEM TELEMETRY'}
          </div>
          <h1>{labels[page]}</h1>
        </div>
        <div className="host">
          <Monitor />
          <div>
            <b>{computerName}</b>
            <span>
              <i />
              <strong role="status">
                {lost ? (age >= 3 ? 'Stale' : 'Reconnecting') : 'Connected'}
              </strong>
              {lost && age >= 3 && ' · ' + age + ' s'}
            </span>
          </div>
        </div>
      </div>
      <Swiper
        slidesPerView={1}
        spaceBetween={20}
        speed={reduced ? 0 : 280}
        onSwiper={(s) => {
          slider.current = s
        }}
        onSlideChange={(s) => setPage(s.activeIndex)}
        simulateTouch
        followFinger={!reduced}
        autoHeight
      >
        <SwiperSlide inert={page !== 0}>
          <Performance
            appearance={appearance}
            history={history}
            latest={latestSample}
            gpuName={isLive ? (liveGpuName ?? 'GPU unavailable') : undefined}
            reduced={reduced || hidden || page !== 0}
          />
        </SwiperSlide>
        <SwiperSlide inert={page !== 1}>
          <Player
            appearance={appearance}
            scenario={isLive ? 'normal' : scenario}
            active={!hidden && page === 1}
            reduced={reduced}
            liveMedia={liveMediaProp}
          />
        </SwiperSlide>
      </Swiper>
      <footer className="deck-footer">
        <span>
          <i />
          {isLive ? 'Live loopback diagnostic' : 'Fixture preview'}
        </span>
        <div className="pager">
          {labels.map((label, i) => (
            <button
              key={label}
              aria-label={'Show ' + label}
              aria-current={page === i ? 'page' : undefined}
              onClick={() => slider.current?.slideTo(i, reduced ? 0 : 280)}
            >
              <i />
            </button>
          ))}
        </div>
        <span>0{page + 1} / 02</span>
      </footer>
      <dialog ref={settings} aria-labelledby="fixture-settings-title">
        <div className="scope-title">
          <h2 id="fixture-settings-title">
            {isLive ? 'Live telemetry settings' : 'Fixture settings'}
          </h2>
          <button
            aria-label="Close settings"
            onClick={() => settings.current?.close()}
          >
            <X />
          </button>
        </div>
        {isLive ? (
          <>
            {availableGpus.length > 0 && (
              <label>
                Monitored GPU
                <select
                  value={selectedGpuId ?? ''}
                  onChange={(e) => void selectGpu(e.target.value)}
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
                  onChange={(e) => void selectNetworkAdapter(e.target.value)}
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
                onChange={(e) => void selectMediaSession(e.target.value)}
              >
                <option value="auto">Auto (active Windows session)</option>
                {availableMediaSessions.map((session) => (
                  <option key={session.sessionId} value={session.sessionId}>
                    {session.displayLabel}
                  </option>
                ))}
              </select>
            </label>
          </>
        ) : (
          <label>
            Simulated state
            <select
              value={scenario}
              onChange={(e) => setScenario(e.target.value as Scenario)}
            >
              <option value="normal">Connected</option>
              <option value="missing">GPU sensors unavailable</option>
              <option value="disconnected">Connection interrupted</option>
              <option value="noAudio">Audio output unavailable</option>
              <option value="noSession">No media session</option>
            </select>
          </label>
        )}
        <AppearanceSettings value={appearance} change={setAppearance} />
      </dialog>
    </main>
  )
}
createRoot(document.getElementById('root')!).render(<App />)
