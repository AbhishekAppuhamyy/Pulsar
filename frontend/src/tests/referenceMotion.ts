// Independent acceptance oracle from the approved demonstration. Test use only.
const GAUGE_TAU_MS = 240;

interface GaugeState {
    target: number;
    displayed: number;
    initialized: boolean;
}

export function createGaugeState(): GaugeState {
    return {
        target: 0,
        displayed: 0,
        initialized: false
    };
}

export function clamp(
    value: number,
    minimum: number,
    maximum: number
): number {
    return Math.max(minimum, Math.min(maximum, value));
}

export function setGaugeTarget(
    state: GaugeState,
    value: number
): void {
    if (!Number.isFinite(value)) return;

    state.target = clamp(value, 0, 100);

    if (!state.initialized) {
        state.displayed = state.target;
        state.initialized = true;
    }
}

export function updateGauge(
    state: GaugeState,
    deltaTimeMs: number,
    tauMs = GAUGE_TAU_MS
): number {
    const dt = clamp(deltaTimeMs, 0, 50);

    const alpha =
        1 - Math.exp(-dt / tauMs);

    state.displayed +=
        (state.target - state.displayed) * alpha;

    if (
        Math.abs(state.target - state.displayed)
        < 0.0001
    ) {
        state.displayed = state.target;
    }

    return state.displayed;
}

export function gaugeAngle(
    displayedValue: number
): number {
    return 135 + displayedValue * 2.7;
}

export function referenceAnalyzer() {
  const BAND_COUNT = 24;
  const SEGMENT_COUNT = 20;

  const ATTACK_MS = 75;
  const RELEASE_MS = 200;
  const PEAK_HOLD_MS = 220;
  const PEAK_DECAY_PER_MS = 0.0008;

  const levels = new Float32Array(BAND_COUNT);
  const targets = new Float32Array(BAND_COUNT);
  const peaks = new Float32Array(BAND_COUNT);

  const holdUntil =
      new Float64Array(BAND_COUNT);

  let previousTime: number | null = null;

  function clamp01(value: number): number {
      return Math.max(0, Math.min(1, value));
  }

  function setSpectrumFrame(
      bands: ArrayLike<number>
  ): void {
      for (let i = 0; i < BAND_COUNT; i++) {
          const value = bands[i] ?? 0;

          targets[i] = Number.isFinite(value)
              ? clamp01(value)
              : 0;
      }
  }

  function renderSpectrum(
      timestamp: number,
      ctx: CanvasRenderingContext2D,
      width: number,
      height: number
  ): void {
      const dt =
          previousTime === null
              ? 0
              : Math.max(
                  0,
                  Math.min(
                      50,
                      timestamp - previousTime
                  )
              );

      previousTime = timestamp;

      ctx.clearRect(0, 0, width, height);

      const bandWidth =
          width / BAND_COUNT;

      const segmentPitch =
          (height - 10) / SEGMENT_COUNT;

      const segmentHeight =
          segmentPitch * 0.72;

      const bottom =
          height - segmentHeight - 2;

      for (let i = 0; i < BAND_COUNT; i++) {
          const target = targets[i];

          const tau =
              target > levels[i]
                  ? ATTACK_MS
                  : RELEASE_MS;

          const alpha =
              1 - Math.exp(-dt / tau);

          levels[i] +=
              (target - levels[i]) * alpha;

          if (levels[i] > peaks[i]) {
              peaks[i] = levels[i];

              holdUntil[i] =
                  timestamp + PEAK_HOLD_MS;
          } else if (
              timestamp > holdUntil[i]
          ) {
              peaks[i] = Math.max(
                  levels[i],
                  peaks[i] -
                      dt * PEAK_DECAY_PER_MS
              );
          }

          const x =
              i * bandWidth + 1;

          const barWidth =
              Math.max(1, bandWidth - 3);

          for (
              let j = 0;
              j < SEGMENT_COUNT;
              j++
          ) {
              const y =
                  bottom - j * segmentPitch;

              const intensity = clamp01(
                  levels[i] *
                      SEGMENT_COUNT - j
              );

              ctx.globalAlpha = 1;

              ctx.fillStyle = "#14281F";

              ctx.fillRect(
                  x,
                  y,
                  barWidth,
                  segmentHeight
              );

              if (intensity > 0) {
                  ctx.globalAlpha = intensity;

                  ctx.fillStyle =
                      j >= 17
                          ? "#FF493B"
                          : j >= 13
                              ? "#F4DB46"
                              : "#26DB73";

                  ctx.fillRect(
                      x,
                      y,
                      barWidth,
                      segmentHeight
                  );
              }
          }

          ctx.globalAlpha = 1;

          if (peaks[i] > 0.01) {
              const peakY = Math.max(
                  0,
                  bottom +
                      segmentHeight -
                      peaks[i] *
                      SEGMENT_COUNT *
                      segmentPitch
              );

              ctx.fillStyle = "#C7FFE0";

              ctx.fillRect(
                  x,
                  peakY,
                  barWidth,
                  2
              );
          }
      }
  }
  return { setSpectrumFrame, renderSpectrum, levels, peaks }
}

export function generateReferenceSpectrum(
    timestampMs: number,
    output: Float32Array,
    active: boolean
): void {
    for (let i = 0; i < 24; i++) {
        output[i] = active
            ? Math.max(
                0,
                Math.min(
                    1,
                    0.42 +
                    0.23 * Math.sin(
                        timestampMs * 0.006 +
                        i * 0.6
                    ) +
                    0.19 * Math.sin(
                        timestampMs * 0.012 -
                        i * 0.9
                    ) +
                    0.12 * Math.cos(
                        timestampMs * 0.021 +
                        i * 1.8
                    )
                )
            )
            : 0;
    }
}
