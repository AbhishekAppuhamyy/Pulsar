interface CanvasSize { width: number; height: number }
const sizes = new WeakMap<HTMLCanvasElement, CanvasSize>()

export function canvasSize(canvas: HTMLCanvasElement): CanvasSize {
  let size = sizes.get(canvas)
  if (!size) {
    size = { width: canvas.clientWidth, height: canvas.clientHeight }
    sizes.set(canvas, size)
  }
  return size
}

export function observeCanvases(canvases: (HTMLCanvasElement | null)[], draw: () => void) {
  const observer = new ResizeObserver(entries => {
    for (const entry of entries) {
      sizes.set(entry.target as HTMLCanvasElement, entry.contentRect)
    }
    draw()
  })
  for (const canvas of canvases) if (canvas) observer.observe(canvas)
  return () => observer.disconnect()
}
