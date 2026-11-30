import { afterEach, expect, it, vi } from 'vitest'
import { AnimationEngine } from '../engine/animationEngine'
import { openLiveAudioStream, postLiveMediaControl } from '../transport/liveAdapter'
import { canvasSize, observeCanvases } from '../renderers/canvasSize'
import { loadAppearance, saveAppearance, DEFAULT_APPEARANCE } from '../state/appearance'

afterEach(() => {
  vi.unstubAllGlobals()
  vi.useRealTimers()
})

it('redraws on resize without frame-time layout reads and disconnects its observer', () => {
  let deliver!: (entries: unknown[]) => void
  const disconnect = vi.fn()
  vi.stubGlobal('ResizeObserver', class {
    constructor(callback: typeof deliver) { deliver = callback }
    observe() {}
    disconnect = disconnect
  })
  const canvas = { clientWidth: 200, clientHeight: 110 } as HTMLCanvasElement
  const draw = vi.fn()
  const stop = observeCanvases([canvas], draw)
  expect(canvasSize(canvas)).toEqual({ width: 200, height: 110 })
  deliver([{ target: canvas, contentRect: { width: 376, height: 180 } }])
  expect(canvasSize(canvas).width).toBe(376)
  expect(draw).toHaveBeenCalledOnce()
  stop()
  expect(disconnect).toHaveBeenCalledOnce()
})

it('cancels the single frame and removes visibility listeners across remounts', () => {
  const doc = Object.assign(new EventTarget(), { hidden: false })
  const frames = new Map<number, FrameRequestCallback>()
  let next = 0
  vi.stubGlobal('document', doc)
  vi.stubGlobal('requestAnimationFrame', (cb: FrameRequestCallback) => {
    frames.set(++next, cb)
    return next
  })
  vi.stubGlobal('cancelAnimationFrame', (id: number) => frames.delete(id))
  const eng = new AnimationEngine()
  eng.start()
  eng.start()
  expect(frames.size).toBe(1)
  doc.hidden = true
  doc.dispatchEvent(new Event('visibilitychange'))
  expect(frames.size).toBe(0)
  doc.hidden = false
  doc.dispatchEvent(new Event('visibilitychange'))
  expect(frames.size).toBe(1)
  eng.destroy()
  doc.dispatchEvent(new Event('visibilitychange'))
  expect(frames.size).toBe(0)
})

it('rejects invalid levels and clears disconnected instruments', () => {
  const engine = new AnimationEngine()
  engine.setSpectrumFrame('active', [NaN, Infinity, -1, 256])
  expect(Array.from(engine.spectrum.targets.slice(0, 4))).toEqual([0, 0, 0, 1])
  engine.setPerformanceTargets(NaN, Infinity, 50)
  expect(engine.perf.cpuTarget).toBeNull()
  expect(engine.perf.gpuTarget).toBeNull()
  engine.setSpectrumFrame('unavailable', [])
  engine.stepSpectrum(10, 50, false)
  expect(engine.spectrum.peaks.every(v => v === 0)).toBe(true)
})

it('reconnects on EOF, ignores replayed sequences and cancels a pending retry', async () => {
  vi.useFakeTimers()
  const stream = (seqs: number[]) => new Response(seqs.map(seq =>
    'data: ' + JSON.stringify({ epoch: 'a', seq, data: { state: 'active', bands: Array(24).fill(seq) } }) + '\n\n'
  ).join(''))
  const fetch = vi.fn().mockResolvedValueOnce(stream([1, 1])).mockResolvedValueOnce(stream([1, 2]))
  vi.stubGlobal('fetch', fetch)
  const received: number[] = []
  const unavailable = vi.fn()
  const stop = openLiveAudioStream('test', p => received.push(p.bands[0]), unavailable)
  await vi.advanceTimersByTimeAsync(1010)
  expect(received).toEqual([1, 2])
  expect(unavailable).toHaveBeenCalledTimes(2)
  stop()
  await vi.advanceTimersByTimeAsync(3000)
  expect(fetch).toHaveBeenCalledTimes(2)
})

it('propagates a rejected Windows command to the dashboard', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(Response.json({ status: 'sessionChanged' })))
  const outcome = await postLiveMediaControl('test', 'epoch', 'session', 'play')
  expect(outcome.ok).toBe(false)
  expect(outcome.errorMessage).toContain('session changed')
})

it('persists independent instruments and motion preferences across reloads', () => {
  const values = new Map<string, string>()
  vi.stubGlobal('localStorage', {
    getItem: (key: string) => values.get(key) ?? null,
    setItem: (key: string, value: string) => values.set(key, value),
  })
  const appearance = { ...DEFAULT_APPEARANCE, reduce: true, glow: 73 }
  saveAppearance(appearance)
  expect(loadAppearance()).toEqual(appearance)
})
