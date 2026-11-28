import { useEffect, useRef, useState } from 'react'
import { createRoot } from 'react-dom/client'
import { Activity, AudioLines, Cpu, Monitor, MemoryStick, CircuitBoard, ArrowDown, ArrowUp, Play, Pause, SkipBack, SkipForward } from 'lucide-react'
import '@fontsource/space-grotesk/latin-500.css'
import '@fontsource/jetbrains-mono/latin-400.css'
import './style.css'
import { fixtureBands, fixtureLoad, tracks } from './transport/fixtures'

function Gauge({ title, model, value, temp, gpu = false }: { title: string, model: string, value: number, temp: number, gpu?: boolean }) {
  const Icon = gpu ? CircuitBoard : Cpu
  return <article className={'card gauge ' + (gpu ? 'secondary' : '')}><div className="label"><Icon size={18}/>{title}</div>
    <svg viewBox="0 0 200 125" role="img" aria-label={value + '% utilization'}>
      <path className="track" d="M22 99 A78 78 0 0 1 178 99" pathLength="100"/>
      <path className="fill" d="M22 99 A78 78 0 0 1 178 99" pathLength="100" strokeDasharray={value + ' 100'}/>
      <text x="100" y="88">{value}%</text><text className="sub" x="100" y="110">UTILIZATION</text></svg>
    <footer><span>{model}</span><strong>{temp} °C</strong></footer></article>
}

function App() {
  const [media, setMedia] = useState(false)
  const [tick, setTick] = useState(0)
  const [track, setTrack] = useState(0)
  const [playing, setPlaying] = useState(true)
  const [position, setPosition] = useState(0)
  const touch = useRef<[number, number] | null>(null)
  useEffect(() => {
    const timer = window.setInterval(() => setTick(n => n + 1), 1000)
    return () => clearInterval(timer)
  }, [])
  useEffect(() => {
    if (!playing) return
    const timer = window.setInterval(() => setPosition(n => (n + 1) % 240), 1000)
    return () => clearInterval(timer)
  }, [playing])
  function skip(delta: number) {
    setTrack(n => (n + delta + tracks.length) % tracks.length)
    setPosition(0)
  }
  return <main onTouchStart={e => {touch.current = [e.touches[0].clientX, e.touches[0].clientY]}}
    onTouchEnd={e => {if (!touch.current) return
      const dx = e.changedTouches[0].clientX - touch.current[0]
      if (Math.abs(dx) > 55 && Math.abs(dx) > Math.abs(e.changedTouches[0].clientY - touch.current[1])) setMedia(dx < 0)
      touch.current = null}}>
    <header><div className="brand"><Activity/> PULSAR</div><span className="badge">Fixture preview</span></header>
    <div className="mast"><div><small>FEEL YOUR SYSTEM.</small><h1>{media ? 'Now Playing' : 'Performance'}</h1></div><div className="device"><Monitor size={16}/> Demo workstation</div></div>
    <nav aria-label="Dashboard"><button aria-pressed={!media} onClick={() => setMedia(false)}><Activity/>Performance</button><button aria-pressed={media} onClick={() => setMedia(true)}><AudioLines/>Now Playing</button></nav>
    {media ? <section className="card stereo"><div className="label"><AudioLines size={18}/>PC audio output · simulated</div>
      <div className="leds" role="img" aria-label="24 simulated frequency bands">{fixtureBands(playing ? tick : 0).map((v,i) => <i key={i} style={{height: (playing ? v : 2) + '%'}}/>)}</div>
      <h2>{tracks[track].title}</h2><p>{tracks[track].artist} · Demo player</p><progress aria-label="Playback position" max="240" value={position}/><p>{Math.floor(position / 60)}:{String(position % 60).padStart(2,'0')} / 4:00</p>
      <div className="controls"><button aria-label="Previous track" onClick={() => skip(-1)}><SkipBack/></button><button aria-label={playing ? 'Pause' : 'Play'} onClick={() => setPlaying(!playing)}>{playing ? <Pause/> : <Play/>}</button><button aria-label="Next track" onClick={() => skip(1)}><SkipForward/></button></div></section>
    : <section className="grid"><Gauge title="Processor" model="Core i7 · 13650HX" value={fixtureLoad(tick, 0)} temp={54}/><Gauge gpu title="Graphics" model="GeForce RTX 4060" value={fixtureLoad(tick, 3)} temp={48}/>
      <article className="card"><div className="label"><MemoryStick size={18}/>Physical memory</div><h2>7.0 <em>/ 16 GiB</em></h2><div className="segments">{Array.from({length:32},(_,i)=><i key={i} className={i<14?'lit':''}/>)}</div><footer>44% in use</footer></article>
      <article className="card"><div className="label"><Activity size={18}/>Network activity</div><div className="rates"><span><ArrowDown/> {(fixtureLoad(tick, 2)/10).toFixed(1)} MiB/s</span><span><ArrowUp/> 0.8 MiB/s</span></div>
      <svg className="graph" viewBox="0 0 236 64" preserveAspectRatio="none" role="img" aria-label="60 seconds of simulated download activity"><polyline points={Array.from({length:60},(_,i)=>i*4+','+(70-fixtureLoad(tick+i-59,2))).join(' ')}/></svg></article></section>}
  </main>
}
createRoot(document.getElementById('root')!).render(<App/>)
