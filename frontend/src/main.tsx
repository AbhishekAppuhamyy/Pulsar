import { useEffect, useRef, useState } from 'react'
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
import { Performance } from './Performance'
import { Player } from './Player'

const labels = ['Performance', 'Now Playing']
const start = performance.now()
function tick() {
  return Math.floor((performance.now() - start) / 1000)
}
function initialHistory() {
  return Array.from({ length: 60 }, (_, i) => sample(tick() + i - 59))
}
function App() {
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
  const [history, setHistory] = useState<(Sample | null)[]>(initialHistory)
  const lastTick = useRef(tick())
  const lastGood = useRef({ sample: history[59]!, tick: lastTick.current })
  const [age, setAge] = useState(0)
  const lost = scenario === 'disconnected'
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
  useEffect(() => {
    if (hidden || (page !== 0 && !lost)) return
    function update() {
      const t = tick()
      const elapsed = Math.min(60, Math.max(0, t - lastTick.current))
      const point = lost ? null : sample(t, scenario === 'missing')
      if (point) lastGood.current = { sample: point, tick: t }
      setAge(t - lastGood.current.tick)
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
  }, [page, scenario, hidden, lost])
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
            <FlaskConical />
            Fixture data
          </span>
          <button
            aria-label="Fixture settings"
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
            {page ? 'AUDIO OUTPUT' : 'SYSTEM TELEMETRY'}
          </div>
          <h1>{labels[page]}</h1>
        </div>
        <div className="host">
          <Monitor />
          <div>
            <b>PULSAR-DEMO</b>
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
            latest={lastGood.current.sample}
            reduced={reduced || hidden || page !== 0}
          />
        </SwiperSlide>
        <SwiperSlide inert={page !== 1}>
          <Player
            appearance={appearance}
            scenario={scenario}
            active={!hidden && page === 1}
            reduced={reduced}
          />
        </SwiperSlide>
      </Swiper>
      <footer className="deck-footer">
        <span>
          <i />
          Fixture preview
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
          <h2 id="fixture-settings-title">Fixture settings</h2>
          <button
            aria-label="Close settings"
            onClick={() => settings.current?.close()}
          >
            <X />
          </button>
        </div>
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
        <AppearanceSettings value={appearance} change={setAppearance} />
      </dialog>
    </main>
  )
}
createRoot(document.getElementById('root')!).render(<App />)
