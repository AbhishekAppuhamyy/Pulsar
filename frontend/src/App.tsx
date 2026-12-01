import { useCallback, useEffect, useRef, useState } from 'react'
import {
  Activity,
  AudioLines,
  Expand,
  FlaskConical,
  Minimize,
  Monitor,
  Settings2,
} from 'lucide-react'
import { AndroidConnectOverlay } from './components/AndroidConnectOverlay'
import { NowPlayingDashboard } from './components/NowPlayingDashboard'
import { PerformanceDashboard } from './components/PerformanceDashboard'
import { SettingsModal } from './components/SettingsModal'
import { AnimationEngine } from './engine/animationEngine'
import {
  loadAppearance,
  saveAppearance,
  type AppearancePrefs,
} from './state/appearance'
import {
  computeRamPct,
  createInitialConnection,
  createInitialHardware,
  createInitialMedia,
  emptySample,
  sameMediaData,
} from './state/dashboardStore'
import {
  loadMobilePrefs,
  PulsarBridge,
  saveMobilePrefs,
  shouldAcceptStreamEnvelope,
  isAndroidNative,
  type AndroidAppInfo,
  type ConnectionStateEvent,
  type MobileDisplayPrefs,
  type PairingProgressEvent,
  type SavedHostInfo,
} from './transport/androidBridge'
import {
  fixtureBands,
  sample,
  tracks,
  type Sample,
  type Scenario,
} from './transport/fixtures'
import {
  fetchLiveTelemetry,
  openLiveAudioStream,
  postLiveGpuSelection,
  postLiveMediaControl,
  postLiveMediaSessionSelection,
  postLiveNetworkSelection,
} from './transport/liveAdapter'
import {
  metricsDataToSample,
  readLivePreviewToken,
  type LiveSpectrumPayload,
  type MediaControlAction,
  type MediaData,
  type MetricsData,
  type StreamEnvelope,
} from './transport/protocol'

const bootStart = performance.now()
function currentTick(): number {
  return Math.floor((performance.now() - bootStart) / 1000)
}
function initialFixtureHistory(): (Sample | null)[] {
  const t = currentTick()
  return Array.from({ length: 60 }, (_, i) => sample(t + i - 59))
}
function emptyHistory(): (Sample | null)[] {
  return Array.from({ length: 60 }, () => null)
}
function sameJson<T>(a: T, b: T): boolean {
  return JSON.stringify(a) === JSON.stringify(b)
}

function fixtureStereo(seconds: number): [number, number] {
  return [
    0.48 + 0.24 * Math.sin(seconds * 2.7) + 0.19 * Math.sin(seconds * 5.1),
    0.5 + 0.19 * Math.sin(seconds * 2.1 + 1) + 0.23 * Math.cos(seconds * 3.7),
  ]
}

export function App() {
  const [isAndroid] = useState<boolean>(() => isAndroidNative())
  const [liveToken] = useState<string | null>(() => readLivePreviewToken())
  const isLive = liveToken !== null
  const isRemoteLive = isLive || isAndroid

  const [mobilePrefs, setMobilePrefs] = useState<MobileDisplayPrefs>(loadMobilePrefs)
  const [page, setPage] = useState<0 | 1>(() =>
    isAndroidNative() ? loadMobilePrefs().defaultScreen : 0,
  )
  const [appearance, setAppearance] = useState<AppearancePrefs>(loadAppearance)
  const [systemReduced, setSystemReduced] = useState(() =>
    typeof matchMedia !== 'undefined'
      ? matchMedia('(prefers-reduced-motion: reduce)').matches
      : false,
  )
  const [hidden, setHidden] = useState(() =>
    typeof document !== 'undefined' ? document.hidden : false,
  )
  const [isFullscreen, setIsFullscreen] = useState(() =>
    isAndroidNative() ? loadMobilePrefs().fullscreen : false,
  )

  const [hardware, setHardware] = useState(() =>
    createInitialHardware(
      isRemoteLive ? emptyHistory() : initialFixtureHistory(),
      isRemoteLive ? emptySample : sample(currentTick()),
    ),
  )
  const [processorName, setProcessorName] = useState<string | null>(null)
  const [mediaState, setMediaState] = useState(createInitialMedia)
  const [conn, setConn] = useState(() => createInitialConnection(isRemoteLive))

  // Android native transport state
  const [androidHosts, setAndroidHosts] = useState<SavedHostInfo[]>([])
  const [androidConn, setAndroidConn] = useState<ConnectionStateEvent>({
    state: 'disconnected',
    hostId: null,
    computerName: null,
    message: null,
  })
  const [androidPairing, setAndroidPairing] = useState<PairingProgressEvent | null>(null)
  const [showAndroidConnect, setShowAndroidConnect] = useState(false)
  const [androidAppInfo, setAndroidAppInfo] = useState<AndroidAppInfo | null>(null)
  const androidEpochRef = useRef<string | null>(null)
  const androidMetricsSeqRef = useRef<number>(-1)
  const androidMediaSeqRef = useRef<number>(-1)
  const androidSpectrumSeqRef = useRef<number>(-1)

  // Fixture playback state
  const [fixtureTrackIdx, setFixtureTrackIdx] = useState(0)
  const [fixtureClock, setFixtureClock] = useState(() => ({
    playing: true,
    baseSec: 42,
    anchoredAt: performance.now(),
  }))

  const engineRef = useRef<AnimationEngine | null>(null)
  if (!engineRef.current) engineRef.current = new AnimationEngine()
  const engine = engineRef.current

  const settingsDialogRef = useRef<HTMLDialogElement>(null)
  const swipeStartXRef = useRef<number | null>(null)
  const pollNowRef = useRef<(() => Promise<void>) | null>(null)
  const lastGoodTickRef = useRef(currentTick())
  const pageRef = useRef(page)
  pageRef.current = page
  const bufferedHistoryRef = useRef<(Sample | null)[]>(
    isRemoteLive ? emptyHistory() : initialFixtureHistory(),
  )
  const bufferedSampleRef = useRef<Sample>(
    isRemoteLive ? emptySample : sample(currentTick()),
  )
  const bufferedDirtyRef = useRef(false)

  const reduced = systemReduced || appearance.reduce

  // Document title & appearance persistence
  useEffect(() => {
    document.title = isAndroid
      ? 'Pulsar'
      : isLive
        ? 'Pulsar · Live telemetry'
        : 'Pulsar · Fixture preview'
  }, [isAndroid, isLive])

  useEffect(() => {
    saveAppearance(appearance)
  }, [appearance])

  // Apply & persist Android display preferences
  useEffect(() => {
    if (!isAndroid) return
    saveMobilePrefs(mobilePrefs)
    setIsFullscreen(mobilePrefs.fullscreen)
    void PulsarBridge.setDisplayOptions({
      fullscreen: mobilePrefs.fullscreen,
      orientation: mobilePrefs.orientation,
      keepAwake: mobilePrefs.keepAwake,
      brightness: mobilePrefs.brightness,
    }).catch(() => {})
    void PulsarBridge.setAutoReconnect({
      enabled: mobilePrefs.autoReconnect,
    }).catch(() => {})
  }, [isAndroid, mobilePrefs])

  // Start & stop the single coordinated AnimationEngine lifecycle
  useEffect(() => {
    engine.start()
    return () => engine.destroy()
  }, [engine])

  useEffect(() => {
    engine.setActiveScreen(page === 0 ? 'performance' : 'music')
  }, [engine, page])

  useEffect(() => {
    engine.setReducedMotion(reduced)
  }, [engine, reduced])

  // Browser visibility, reduced-motion & fullscreen listeners
  useEffect(() => {
    const mq = matchMedia('(prefers-reduced-motion: reduce)')
    const onMotion = () => setSystemReduced(mq.matches)
    const onVis = () => setHidden(document.hidden)
    const onFs = () => setIsFullscreen(Boolean(document.fullscreenElement))
    mq.addEventListener('change', onMotion)
    document.addEventListener('visibilitychange', onVis)
    document.addEventListener('fullscreenchange', onFs)
    return () => {
      mq.removeEventListener('change', onMotion)
      document.removeEventListener('visibilitychange', onVis)
      document.removeEventListener('fullscreenchange', onFs)
    }
  }, [])

  // Flush buffered live hardware history when switching back to Performance screen
  useEffect(() => {
    if (page !== 0 || !bufferedDirtyRef.current) return
    bufferedDirtyRef.current = false
    setHardware((prev) => ({
      ...prev,
      latest: bufferedSampleRef.current,
      history: [...bufferedHistoryRef.current],
    }))
  }, [page])

  // Seed initial fixture performance targets into AnimationEngine
  useEffect(() => {
    if (isRemoteLive) return
    const s = bufferedSampleRef.current
    engine.setPerformanceTargets(s.cpu, s.gpu, computeRamPct(s))
  }, [isRemoteLive, engine])

  // Fixture 1 Hz hardware sampler
  useEffect(() => {
    if (isRemoteLive || hidden) return
    const lost = conn.scenario === 'disconnected'
    const missing = conn.scenario === 'missing'

    const tickOnce = () => {
      const t = currentTick()
      const pt = lost ? null : sample(t, missing)
      if (pt) {
        lastGoodTickRef.current = t
        engine.setPerformanceTargets(pt.cpu, pt.gpu, computeRamPct(pt))
      } else {
        engine.setPerformanceTargets(null, null, null)
      }
      const nextHist = [...bufferedHistoryRef.current.slice(1), pt]
      bufferedHistoryRef.current = nextHist
      bufferedSampleRef.current = pt ?? emptySample

      setConn((prev) => ({
        ...prev,
        connected: !lost,
        staleAgeSec: lost ? t - lastGoodTickRef.current : 0,
      }))

      if (pageRef.current === 0) {
        bufferedDirtyRef.current = false
        setHardware((prev) => ({
          ...prev,
          latest: pt ?? emptySample,
          history: nextHist,
        }))
      } else {
        bufferedDirtyRef.current = true
      }
    }

    tickOnce()
    const id = window.setInterval(tickOnce, 1000)
    return () => clearInterval(id)
  }, [isRemoteLive, hidden, conn.scenario, engine])

  // Fixture 25 Hz audio & stereo generator (feeds AnimationEngine directly, zero React state!)
  useEffect(() => {
    if (isRemoteLive || hidden || page !== 1) return
    const unavailable =
      conn.scenario === 'noAudio' || conn.scenario === 'disconnected'
    const playing =
      !unavailable && (fixtureClock.playing || conn.scenario === 'noSession')

    setMediaState((prev) =>
      prev.audioUnavailable === unavailable && prev.stereoLayout === 'stereo'
        ? prev
        : { ...prev, audioUnavailable: unavailable, stereoLayout: 'stereo' },
    )

    if (unavailable) {
      engine.setSpectrumFrame('unavailable', [])
      engine.setStereoTargets(0, 0, 'unsupported', true)
      return
    }
    if (!playing) {
      engine.setSpectrumFrame('silence', [])
      engine.setStereoTargets(0, 0, 'stereo', false)
      return
    }

    const pushFrame = () => {
      const now = performance.now()
      const bands = fixtureBands(Math.floor(now / 40) + fixtureTrackIdx * 50)
      engine.setSpectrumFrame('active', bands, now)
      const [l, r] = fixtureStereo(now / 1000)
      engine.setStereoTargets(l, r, 'stereo', false, now)
    }

    pushFrame()
    const id = window.setInterval(pushFrame, 40)
    return () => clearInterval(id)
  }, [isRemoteLive, hidden, page, conn.scenario, fixtureClock.playing, fixtureTrackIdx, engine])

  // Android native SignalR/HTTPS bridge lifecycle & event subscriptions
  useEffect(() => {
    if (!isAndroid) return
    let active = true
    let lastAudioStatus = ''
    const handles: Array<{ remove: () => Promise<void> }> = []

    const applyMetricsSample = (metrics: MetricsData | null) => {
      const pt = metrics ? metricsDataToSample(metrics) : emptySample
      lastGoodTickRef.current = currentTick()
      engine.setPerformanceTargets(pt.cpu, pt.gpu, computeRamPct(pt))
      bufferedSampleRef.current = pt
      const nextHist = [...bufferedHistoryRef.current.slice(1), pt]
      bufferedHistoryRef.current = nextHist
      const nextGpuName = metrics?.gpu?.name ?? null
      if (pageRef.current === 0) {
        bufferedDirtyRef.current = false
        setHardware((prev) => ({
          ...prev,
          latest: pt,
          history: nextHist,
          gpuName: nextGpuName,
        }))
      } else {
        bufferedDirtyRef.current = true
        setHardware((prev) =>
          prev.gpuName === nextGpuName ? prev : { ...prev, gpuName: nextGpuName },
        )
      }
    }

    const applyMedia = (nextMedia: MediaData | null) => {
      setMediaState((prev) => {
        if (sameMediaData(prev.media, nextMedia)) return prev
        return {
          ...prev,
          media: nextMedia,
          anchoredAt: performance.now(),
        }
      })
    }

    const applySpectrum = (payload: LiveSpectrumPayload | null) => {
      if (!payload) {
        engine.setSpectrumFrame('unavailable', [])
        engine.setStereoTargets(0, 0, 'unsupported', true)
        return
      }
      const now = performance.now()
      engine.setSpectrumFrame(payload.state, payload.bands, now)
      const st = payload.stereo
      const layout = st?.channelLayout ?? 'unsupported'
      const isUnavail = payload.state === 'unavailable'
      engine.setStereoTargets(
        st?.leftLevel ?? 0,
        st?.rightLevel ?? 0,
        layout,
        isUnavail,
        now,
      )
      const status = `${layout}:${isUnavail}`
      if (status === lastAudioStatus) return
      lastAudioStatus = status
      setMediaState((prev) =>
        prev.audioUnavailable === isUnavail && prev.stereoLayout === layout
          ? prev
          : { ...prev, audioUnavailable: isUnavail, stereoLayout: layout },
      )
    }

    const setup = async () => {
      try {
        const [info, saved] = await Promise.all([
          PulsarBridge.getAppInfo(),
          PulsarBridge.getSavedHosts(),
        ])
        if (!active) return
        setAndroidAppInfo(info)
        setAndroidHosts(saved.hosts)

        const h1 = await PulsarBridge.addListener('connectionState', (ev) => {
          if (!active) return
          setAndroidConn(ev)
          const isConnected = ev.state === 'connected'
          setConn((prev) => ({
            ...prev,
            connected: isConnected,
            computerName: ev.computerName ?? prev.computerName,
            staleAgeSec: isConnected ? 0 : prev.staleAgeSec,
          }))
          if (isConnected) {
            setShowAndroidConnect(false)
            setAndroidPairing(null)
            void PulsarBridge.getSavedHosts()
              .then((res) => {
                if (active) setAndroidHosts(res.hosts)
              })
              .catch(() => {})
          } else {
            lastAudioStatus = ''
            engine.setPerformanceTargets(null, null, null)
            engine.setSpectrumFrame('unavailable', [])
            engine.setStereoTargets(0, 0, 'unsupported', true)
            if (ev.state === 'revoked' || ev.state === 'pinError') {
              setShowAndroidConnect(true)
            }
          }
        })
        const h2 = await PulsarBridge.addListener('pairingProgress', (ev) => {
          if (!active) return
          setAndroidPairing(ev)
          if (ev.state === 'approved') {
            void PulsarBridge.getSavedHosts()
              .then((res) => {
                if (active) setAndroidHosts(res.hosts)
              })
              .catch(() => {})
          }
        })
        const h3 = await PulsarBridge.addListener('snapshot', ({ json }) => {
          if (!active) return
          try {
            const snap = JSON.parse(json) as {
              epoch?: string
              metrics?: StreamEnvelope<MetricsData>
              media?: StreamEnvelope<MediaData>
              spectrum?: StreamEnvelope<LiveSpectrumPayload>
            }
            const nextEpoch = snap.epoch ?? null
            androidEpochRef.current = nextEpoch
            androidMetricsSeqRef.current = snap.metrics?.seq ?? -1
            androidMediaSeqRef.current = snap.media?.seq ?? -1
            androidSpectrumSeqRef.current = snap.spectrum?.seq ?? -1
            setConn((prev) => ({ ...prev, epoch: nextEpoch }))
            if (snap.metrics?.data) applyMetricsSample(snap.metrics.data)
            if (snap.media) applyMedia(snap.media.data ?? null)
            if (snap.spectrum?.data) applySpectrum(snap.spectrum.data)
          } catch {
            /* Ignore malformed snapshot frame. */
          }
        })
        const h4 = await PulsarBridge.addListener('metricsUpdated', ({ json }) => {
          if (!active) return
          try {
            const env = JSON.parse(json) as StreamEnvelope<MetricsData>
            if (
              !shouldAcceptStreamEnvelope(
                androidEpochRef.current,
                androidMetricsSeqRef.current,
                env.epoch,
                env.seq,
              )
            ) {
              return
            }
            androidMetricsSeqRef.current = env.seq
            applyMetricsSample(env.data ?? null)
          } catch {
            /* Ignore malformed metrics envelope. */
          }
        })
        const h5 = await PulsarBridge.addListener('mediaUpdated', ({ json }) => {
          if (!active) return
          try {
            const env = JSON.parse(json) as StreamEnvelope<MediaData>
            if (
              !shouldAcceptStreamEnvelope(
                androidEpochRef.current,
                androidMediaSeqRef.current,
                env.epoch,
                env.seq,
              )
            ) {
              return
            }
            androidMediaSeqRef.current = env.seq
            applyMedia(env.data ?? null)
          } catch {
            /* Ignore malformed media envelope. */
          }
        })
        const h6 = await PulsarBridge.addListener('spectrumFrame', ({ json }) => {
          if (!active) return
          try {
            const env = JSON.parse(json) as StreamEnvelope<LiveSpectrumPayload>
            if (
              !shouldAcceptStreamEnvelope(
                androidEpochRef.current,
                androidSpectrumSeqRef.current,
                env.epoch,
                env.seq,
              )
            ) {
              return
            }
            androidSpectrumSeqRef.current = env.seq
            applySpectrum(env.data ?? null)
          } catch {
            /* Ignore malformed spectrum envelope. */
          }
        })
        handles.push(h1, h2, h3, h4, h5, h6)

        const prefs = loadMobilePrefs()
        if (saved.hosts.length > 0 && prefs.autoReconnect) {
          setShowAndroidConnect(false)
          void PulsarBridge.connectHost({ hostId: saved.hosts[0].hostId }).catch(
            () => {},
          )
        } else {
          setShowAndroidConnect(true)
        }
      } catch {
        if (active) setShowAndroidConnect(true)
      }
    }

    void setup()
    return () => {
      active = false
      for (const h of handles) {
        void h.remove().catch(() => {})
      }
    }
  }, [isAndroid, engine])

  // Android native spectrum subscription (only active when Now Playing is visible & connected)
  useEffect(() => {
    if (!isAndroid) return
    const wantSpectrum = !hidden && page === 1 && androidConn.state === 'connected'
    void PulsarBridge.setSpectrumEnabled({ enabled: wantSpectrum }).catch(() => {})
    if (!wantSpectrum) {
      engine.setSpectrumFrame('unavailable', [])
      engine.setStereoTargets(0, 0, 'unsupported', true)
    }
  }, [isAndroid, hidden, page, androidConn.state, engine])

  // Live 1 Hz loopback diagnostic poller (strictly token-protected, in-flight guarded)
  useEffect(() => {
    if (!isLive || !liveToken || hidden) return
    let cancelled = false
    let inFlight = false
    let metricsEpoch: string | undefined
    let metricsSequence: number | undefined
    let lastMetricsChange = performance.now()

    const poll = async () => {
      if (inFlight) return
      inFlight = true
      const t = currentTick()
      try {
        const payload = await fetchLiveTelemetry(liveToken, AbortSignal.timeout(3000))
        if (cancelled) return

        setProcessorName(payload.processorName ?? null)
        const envelope = payload.snapshot?.metrics
        if (envelope?.epoch !== metricsEpoch || envelope?.seq !== metricsSequence) {
          metricsEpoch = envelope?.epoch
          metricsSequence = envelope?.seq
          lastMetricsChange = performance.now()
        }
        const metrics = performance.now() - lastMetricsChange < 3000 ? envelope?.data : null
        const pt = metrics ? metricsDataToSample(metrics) : emptySample
        lastGoodTickRef.current = t
        engine.setPerformanceTargets(pt.cpu, pt.gpu, computeRamPct(pt))

        bufferedSampleRef.current = pt
        const nextHist = [...bufferedHistoryRef.current.slice(1), pt]
        bufferedHistoryRef.current = nextHist

        const nextEpoch = payload.snapshot?.epoch ?? null
        setConn((prev) =>
          prev.connected &&
          prev.computerName === payload.computerName &&
          prev.epoch === nextEpoch &&
          prev.staleAgeSec === 0
            ? prev
            : {
                ...prev,
                connected: true,
                computerName: payload.computerName,
                epoch: nextEpoch,
                staleAgeSec: 0,
              },
        )

        const nextGpuName = metrics?.gpu?.name ?? null
        if (pageRef.current === 0) {
          bufferedDirtyRef.current = false
          setHardware((prev) => ({
            latest: pt,
            history: nextHist,
            gpuName: nextGpuName,
            availableGpus: sameJson(prev.availableGpus, payload.availableGpus)
              ? prev.availableGpus
              : payload.availableGpus,
            selectedGpuId: payload.selectedGpuId,
            availableNics: sameJson(
              prev.availableNics,
              payload.availableNetworkAdapters,
            )
              ? prev.availableNics
              : payload.availableNetworkAdapters,
            selectedNicId: payload.selectedNetworkAdapterId,
            cpuTempSource: payload.cpuTemperatureSource ?? null,
          }))
        } else {
          bufferedDirtyRef.current = true
          setHardware((prev) => {
            const gpusSame = sameJson(prev.availableGpus, payload.availableGpus)
            const nicsSame = sameJson(
              prev.availableNics,
              payload.availableNetworkAdapters,
            )
            if (
              gpusSame &&
              nicsSame &&
              prev.selectedGpuId === payload.selectedGpuId &&
              prev.selectedNicId === payload.selectedNetworkAdapterId &&
              prev.gpuName === nextGpuName
            ) {
              return prev
            }
            return {
              ...prev,
              gpuName: nextGpuName,
              availableGpus: gpusSame ? prev.availableGpus : payload.availableGpus,
              selectedGpuId: payload.selectedGpuId,
              availableNics: nicsSame
                ? prev.availableNics
                : payload.availableNetworkAdapters,
              selectedNicId: payload.selectedNetworkAdapterId,
              cpuTempSource: payload.cpuTemperatureSource ?? null,
            }
          })
        }

        const nextMedia = payload.snapshot?.media?.data ?? null
        const nextSessions = payload.availableMediaSessions ?? []
        const nextSessionId = payload.selectedMediaSessionId ?? null
        setMediaState((prev) => {
          const mediaSame = sameMediaData(prev.media, nextMedia)
          const sessionsSame = sameJson(prev.availableSessions, nextSessions)
          if (
            mediaSame &&
            sessionsSame &&
            prev.selectedSessionId === nextSessionId
          ) {
            return prev
          }
          return {
            ...prev,
            media: mediaSame ? prev.media : nextMedia,
            anchoredAt: mediaSame ? prev.anchoredAt : performance.now(),
            availableSessions: sessionsSame ? prev.availableSessions : nextSessions,
            selectedSessionId: nextSessionId,
          }
        })
      } catch {
        if (cancelled) return
        engine.setPerformanceTargets(null, null, null)
        bufferedSampleRef.current = emptySample
        const staleAge = t - lastGoodTickRef.current
        setConn((prev) => ({
          ...prev,
          connected: false,
          staleAgeSec: staleAge,
        }))
        const nextHist = [...bufferedHistoryRef.current.slice(1), null]
        bufferedHistoryRef.current = nextHist
        if (pageRef.current === 0) {
          bufferedDirtyRef.current = false
          setHardware((prev) => ({ ...prev, latest: emptySample, history: nextHist }))
        } else {
          bufferedDirtyRef.current = true
        }
      } finally {
        inFlight = false
      }
    }

    pollNowRef.current = poll
    void poll()
    const id = window.setInterval(() => void poll(), 1000)
    return () => {
      cancelled = true
      if (pollNowRef.current === poll) pollNowRef.current = null
      clearInterval(id)
    }
  }, [isLive, liveToken, hidden, engine])

  // Live 25 Hz WASAPI SSE audio stream (feeds AnimationEngine directly — zero per-frame React state!)
  useEffect(() => {
    if (!isLive) return
    if (!liveToken || hidden || page !== 1 || !conn.connected) {
      engine.setSpectrumFrame('unavailable', [])
      engine.setStereoTargets(0, 0, 'unsupported', true)
      return
    }

    let lastAudioStatus = ''
    return openLiveAudioStream(
      liveToken,
      (payload) => {
        const now = performance.now()
        engine.setSpectrumFrame(payload.state, payload.bands, now)
        const st = payload.stereo
        const layout = st?.channelLayout ?? 'unsupported'
        const isUnavail = payload.state === 'unavailable'
        engine.setStereoTargets(
          st?.leftLevel ?? 0,
          st?.rightLevel ?? 0,
          layout,
          isUnavail,
          now,
        )
        const status = layout + ':' + isUnavail
        if (status === lastAudioStatus) return
        lastAudioStatus = status
        setMediaState((prev) =>
          prev.audioUnavailable === isUnavail && prev.stereoLayout === layout
            ? prev
            : { ...prev, audioUnavailable: isUnavail, stereoLayout: layout },
        )
      },
      () => {
        lastAudioStatus = ''
        engine.setSpectrumFrame('unavailable', [])
        engine.setStereoTargets(0, 0, 'unsupported', true)
        setMediaState((prev) =>
          prev.audioUnavailable && prev.stereoLayout === 'unsupported'
            ? prev
            : { ...prev, audioUnavailable: true, stereoLayout: 'unsupported' },
        )
      },
    )
  }, [isLive, liveToken, hidden, page, conn.connected, engine])

  // Playback command handler (live GSMTC, Android native hub, or fixture mode)
  const controlContextRef = useRef({
    isAndroid,
    isLive,
    liveToken,
    epoch: conn.epoch,
    sessionId: mediaState.media?.sessionId ?? null,
    fixtureTrackIdx,
    fixtureClock,
  })
  controlContextRef.current = {
    isAndroid,
    isLive,
    liveToken,
    epoch: conn.epoch,
    sessionId: mediaState.media?.sessionId ?? null,
    fixtureTrackIdx,
    fixtureClock,
  }

  const handleMediaControl = useCallback((action: MediaControlAction) => {
    const ctx = controlContextRef.current
    if (ctx.isAndroid) {
      if (!ctx.epoch || !ctx.sessionId) {
        setMediaState((prev) => ({
          ...prev,
          commandError: 'No active media session for playback control.',
        }))
        return
      }
      const requestId =
        typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
          ? crypto.randomUUID()
          : `${Date.now()}-${Math.random().toString(16).slice(2)}`
      void PulsarBridge.controlMedia({
        requestId,
        epoch: ctx.epoch,
        sessionId: ctx.sessionId,
        action,
      })
        .then((res) => {
          setMediaState((prev) => ({
            ...prev,
            commandError:
              res.status === 'accepted'
                ? null
                : `Playback command ${res.status}.`,
          }))
        })
        .catch(() => {
          setMediaState((prev) => ({
            ...prev,
            commandError: 'Failed to send playback command to PC.',
          }))
        })
      return
    }
    if (ctx.isLive) {
      if (!ctx.liveToken || !ctx.epoch || !ctx.sessionId) {
        setMediaState((prev) => ({
          ...prev,
          commandError: 'No active media session for playback control.',
        }))
        return
      }
      void postLiveMediaControl(
        ctx.liveToken,
        ctx.epoch,
        ctx.sessionId,
        action,
      ).then((res) => {
        setMediaState((prev) => ({ ...prev, commandError: res.errorMessage }))
        window.setTimeout(() => void pollNowRef.current?.(), 220)
      })
      return
    }

    const now = performance.now()
    const track = tracks[ctx.fixtureTrackIdx]
    if (action === 'previous' || action === 'next') {
      const delta = action === 'previous' ? -1 : 1
      setFixtureTrackIdx(
        (idx) => (idx + delta + tracks.length) % tracks.length,
      )
      setFixtureClock((prev) => ({ ...prev, baseSec: 0, anchoredAt: now }))
    } else {
      setFixtureClock((prev) => {
        const elapsed = prev.playing
          ? Math.max(0, (now - prev.anchoredAt) / 1000)
          : 0
        return {
          playing: action === 'play' ? true : action === 'pause' ? false : !prev.playing,
          baseSec: (prev.baseSec + elapsed) % track.duration,
          anchoredAt: now,
        }
      })
    }
  }, [])

  const handleSelectGpu = useCallback(
    (gpuId: string) => {
      if (!liveToken) return
      setHardware((prev) => ({ ...prev, selectedGpuId: gpuId }))
      void postLiveGpuSelection(liveToken, gpuId).then(() =>
        pollNowRef.current?.(),
      )
    },
    [liveToken],
  )

  const handleSelectNic = useCallback(
    (nicId: string) => {
      if (!liveToken) return
      setHardware((prev) => ({ ...prev, selectedNicId: nicId }))
      void postLiveNetworkSelection(liveToken, nicId).then(() =>
        pollNowRef.current?.(),
      )
    },
    [liveToken],
  )

  const handleSelectMediaSession = useCallback(
    (sessionId: string) => {
      if (!liveToken) return
      setMediaState((prev) => ({
        ...prev,
        selectedSessionId: sessionId === 'auto' ? null : sessionId,
      }))
      void postLiveMediaSessionSelection(liveToken, sessionId).then(() =>
        pollNowRef.current?.(),
      )
    },
    [liveToken],
  )

  const handleScenarioChange = useCallback((scenario: Scenario) => {
    setConn((prev) => ({ ...prev, scenario }))
  }, [])

  const handleAndroidScanQr = useCallback(() => {
    setAndroidPairing(null)
    void PulsarBridge.scanQr()
      .then((res) => {
        if (res.cancelled) return
        if (!res.valid || !res.rawQr) {
          setAndroidPairing({
            state: 'error',
            confirmationCode: null,
            message: res.errorMessage ?? 'Invalid Pulsar pairing QR code.',
          })
          return
        }
        void PulsarBridge.startPairing({ rawQr: res.rawQr }).catch((err: unknown) => {
          setAndroidPairing({
            state: 'error',
            confirmationCode: null,
            message:
              err instanceof Error ? err.message : 'Failed to start pairing.',
          })
        })
      })
      .catch((err: unknown) => {
        setAndroidPairing({
          state: 'error',
          confirmationCode: null,
          message:
            err instanceof Error ? err.message : 'Unable to launch QR scanner.',
        })
      })
  }, [])

  const handleAndroidSubmitManualQr = useCallback((rawQr: string) => {
    setAndroidPairing(null)
    void PulsarBridge.startPairing({ rawQr }).catch((err: unknown) => {
      setAndroidPairing({
        state: 'error',
        confirmationCode: null,
        message:
          err instanceof Error ? err.message : 'Invalid Pulsar pairing code.',
      })
    })
  }, [])

  const handleAndroidCancelPairing = useCallback(() => {
    void PulsarBridge.cancelPairing().catch(() => {})
  }, [])

  const handleAndroidConnectHost = useCallback((hostId: string) => {
    setAndroidPairing(null)
    void PulsarBridge.connectHost({ hostId }).catch(() => {})
  }, [])

  const handleAndroidForgetHost = useCallback((hostId: string) => {
    void PulsarBridge.forgetHost({ hostId })
      .then((res) => {
        setAndroidHosts(res.hosts)
      })
      .catch(() => {})
  }, [])

  const handleAndroidDisconnect = useCallback(() => {
    void PulsarBridge.disconnect().catch(() => {})
    setShowAndroidConnect(true)
  }, [])

  const toggleFullscreen = useCallback(() => {
    if (isAndroid) {
      setMobilePrefs((prev) => ({ ...prev, fullscreen: !prev.fullscreen }))
      return
    }
    if (document.fullscreenElement) {
      void document.exitFullscreen().catch(() => {})
    } else {
      void document.documentElement.requestFullscreen?.().catch(() => {})
    }
  }, [isAndroid])

  // Native lightweight horizontal swipe gesture
  const onPointerDown = (e: React.PointerEvent) => {
    if ((e.target as HTMLElement).closest('button, select, input, dialog')) return
    swipeStartXRef.current = e.clientX
  }
  const onPointerUp = (e: React.PointerEvent) => {
    if (swipeStartXRef.current === null) return
    const dx = e.clientX - swipeStartXRef.current
    swipeStartXRef.current = null
    if (Math.abs(dx) < 55) return
    if (dx < 0 && page === 0) setPage(1)
    else if (dx > 0 && page === 1) setPage(0)
  }

  const activeTrack = tracks[fixtureTrackIdx]

  return (
    <div
      className="cockpit-shell"
      style={{ '--instrument-glow': appearance.glow / 15 + 'px' } as React.CSSProperties}
      data-reduced={reduced}
      onPointerDown={onPointerDown}
      onPointerUp={onPointerUp}
    >
      <header className="cockpit-bar">
        <div className="brand">
          <svg viewBox="0 0 46 28" aria-hidden="true">
            <path d="M1 16h9l5-9 5 17 7-22 4 17 4-7 3 4h7" />
          </svg>
          <span>PULSAR</span>
        </div>

        <nav className="screen-switch" aria-label="Dashboard screens">
          <button
            type="button"
            aria-label="Show Performance"
            aria-pressed={page === 0}
            onClick={() => setPage(0)}
          >
            <Activity />
            <span>Performance</span>
          </button>
          <button
            type="button"
            aria-label="Show Now Playing"
            aria-pressed={page === 1}
            onClick={() => setPage(1)}
          >
            <AudioLines />
            <span>Now Playing</span>
          </button>
        </nav>

        <div className="bar-right">
          <div
            className={isAndroid ? 'host-chip interactive' : 'host-chip'}
            role={isAndroid ? 'button' : 'status'}
            tabIndex={isAndroid ? 0 : undefined}
            onClick={isAndroid ? () => setShowAndroidConnect(true) : undefined}
            onKeyDown={
              isAndroid
                ? (e) => {
                    if (e.key === 'Enter' || e.key === ' ') {
                      e.preventDefault()
                      setShowAndroidConnect(true)
                    }
                  }
                : undefined
            }
          >
            <Monitor />
            <span className="host-name">{conn.computerName}</span>
            <i className={conn.connected ? 'status-dot ok' : 'status-dot warn'} />
            <span className="host-state">
              {conn.connected
                ? 'Connected'
                : isAndroid
                  ? androidConn.state === 'connecting'
                    ? 'Connecting'
                    : androidConn.state === 'reconnecting'
                      ? 'Reconnecting'
                      : androidConn.state === 'revoked'
                        ? 'Revoked'
                        : 'Disconnected'
                  : conn.staleAgeSec >= 3
                    ? `Stale ${conn.staleAgeSec}s`
                    : 'Reconnecting'}
            </span>
          </div>

          <span className="mode-pill">
            {isRemoteLive ? <Activity /> : <FlaskConical />}
            <span>{isAndroid ? 'Android' : isLive ? 'Live' : 'Fixture'}</span>
          </span>

          <button
            type="button"
            className="icon-btn"
            aria-label={isRemoteLive ? 'Telemetry settings' : 'Fixture settings'}
            onClick={() => settingsDialogRef.current?.showModal()}
          >
            <Settings2 />
          </button>

          <button
            type="button"
            className="icon-btn"
            aria-label={isFullscreen ? 'Exit fullscreen' : 'Enter fullscreen'}
            disabled={
              !isAndroid &&
              typeof document !== 'undefined' &&
              !document.fullscreenEnabled
            }
            onClick={toggleFullscreen}
          >
            {isFullscreen ? <Minimize /> : <Expand />}
          </button>
        </div>
      </header>

      <main className="cockpit-stage">
        {page === 0 ? (
          <PerformanceDashboard
            engine={engine}
            appearance={appearance}
            latest={hardware.latest}
            history={hardware.history}
            processorName={isRemoteLive ? processorName : 'Demo processor'}
            gpuName={
              isRemoteLive
                ? (hardware.gpuName ?? 'GPU unavailable')
                : 'GeForce RTX 4060'
            }
            cpuTempSource={hardware.cpuTempSource}
          />
        ) : (
          <NowPlayingDashboard
            engine={engine}
            appearance={appearance}
            active={!hidden && page === 1}
            isLive={isRemoteLive}
            connected={conn.connected}
            media={mediaState.media}
            anchoredAt={mediaState.anchoredAt}
            audioUnavailable={!conn.connected || mediaState.audioUnavailable}
            stereoLayout={mediaState.stereoLayout}
            commandError={mediaState.commandError}
            onControl={handleMediaControl}
            fixtureTitle={activeTrack.title}
            fixtureArtist={activeTrack.artist}
            fixturePlaying={fixtureClock.playing}
            fixtureNoSession={conn.scenario === 'noSession'}
            fixtureBaseSec={fixtureClock.baseSec}
            fixtureAnchoredAt={fixtureClock.anchoredAt}
            fixtureDurationSec={activeTrack.duration}
          />
        )}
      </main>

      <footer className="cockpit-dots" aria-label="Screen indicator">
        <button
          type="button"
          className={page === 0 ? 'dot-btn active' : 'dot-btn'}
          aria-label="Performance screen"
          onClick={() => setPage(0)}
        />
        <button
          type="button"
          className={page === 1 ? 'dot-btn active' : 'dot-btn'}
          aria-label="Now Playing screen"
          onClick={() => setPage(1)}
        />
      </footer>

      <SettingsModal
        dialogRef={settingsDialogRef}
        isLive={isRemoteLive}
        isAndroid={isAndroid}
        appearance={appearance}
        onAppearanceChange={setAppearance}
        scenario={conn.scenario}
        onScenarioChange={handleScenarioChange}
        availableGpus={hardware.availableGpus}
        selectedGpuId={hardware.selectedGpuId}
        onSelectGpu={handleSelectGpu}
        availableNics={hardware.availableNics}
        selectedNicId={hardware.selectedNicId}
        onSelectNic={handleSelectNic}
        availableMediaSessions={mediaState.availableSessions}
        selectedMediaSessionId={mediaState.selectedSessionId}
        onSelectMediaSession={handleSelectMediaSession}
        mobilePrefs={mobilePrefs}
        onMobilePrefsChange={setMobilePrefs}
        onOpenAndroidConnect={() => {
          settingsDialogRef.current?.close()
          setShowAndroidConnect(true)
        }}
        onDisconnectAndroid={handleAndroidDisconnect}
        androidConnected={androidConn.state === 'connected'}
        androidAppInfo={androidAppInfo}
      />

      {isAndroid && showAndroidConnect && (
        <AndroidConnectOverlay
          hosts={androidHosts}
          connState={androidConn}
          pairing={androidPairing}
          onScanQr={handleAndroidScanQr}
          onSubmitManualQr={handleAndroidSubmitManualQr}
          onCancelPairing={handleAndroidCancelPairing}
          onConnectHost={handleAndroidConnectHost}
          onForgetHost={handleAndroidForgetHost}
          onClose={() => setShowAndroidConnect(false)}
          canDismiss={androidConn.state === 'connected'}
        />
      )}
    </div>
  )
}
