import {
  defaults,
  musicStyles,
  performanceStyles,
  themeTokens,
  type Appearance,
} from './themes'

function Preview({ id }: { id: string }) {
  if (id === 'defi')
    return (
      <svg viewBox="0 0 64 28" aria-hidden="true">
        <g transform="translate(32 21)">
          <circle cx="0" cy="-4" r="14" fill="#F4F8FE" stroke="#0B66FF" strokeWidth="2" />
          <path
            d="M-11 0 A11 11 0 1 1 11 0"
            stroke="#0B3B8C"
            fill="none"
            strokeDasharray="2 1.2"
          />
          <path d="M0 -3 L7 -12" stroke="#0B66FF" strokeWidth="2.2" />
        </g>
      </svg>
    )
  if (['classic', 'jdm', 'chrono', 'analog'].includes(id))
    return (
      <svg viewBox="0 0 64 28" aria-hidden="true">
        {(id === 'analog' ? [17, 47] : [32]).map((x) => (
          <g key={x} transform={`translate(${x} 21)`}>
            <path
              d="M-13 1 A13 13 0 1 1 13 1"
              stroke="var(--theme-ink)"
              fill="none"
              strokeDasharray="2 1"
            />
            <path
              d="M0 0 L7 -11"
              stroke="var(--theme-accent)"
              strokeWidth="2"
            />
          </g>
        ))}
      </svg>
    )
  if (['cyber', 'digital', 'formula'].includes(id))
    return (
      <svg viewBox="0 0 64 28" aria-hidden="true">
        <path
          d={
            id === 'formula'
              ? 'M5 14H59'
              : id === 'digital'
                ? 'M5 22L19 8H57'
                : 'M7 21L18 7H47L57 17'
          }
          fill="none"
          stroke="var(--theme-accent)"
          strokeWidth="5"
          strokeDasharray={id === 'formula' ? '3 2' : 'none'}
        />
      </svg>
    )
  return (
    <svg viewBox="0 0 64 28" aria-hidden="true">
      {[3, 5, 4, 2, 3, 5, 6, 4, 3, 2, 4].map((n, i) => (
        <path
          key={i}
          d={`M${5 + i * 5} 24v-${3 * n}`}
          stroke={i % 4 === 2 ? 'var(--theme-ink)' : 'var(--theme-accent)'}
          strokeWidth="4"
          strokeDasharray={id === 'alpine' ? 'none' : '2 1'}
        />
      ))}
    </svg>
  )
}

export function AppearanceSettings({
  value,
  change,
}: {
  value: Appearance
  change: (next: Appearance) => void
}) {
  return (
    <section className="appearance">
      <h2>Appearance</h2>
      {(['performance', 'music'] as const).map((group) => (
        <fieldset key={group}>
          <legend>
            {group === 'performance' ? 'Performance style' : 'Music style'}
          </legend>
          <div className="preset-list">
            {Object.entries(
              group === 'performance' ? performanceStyles : musicStyles,
            ).map(([id, style]) => (
              <button
                type="button"
                key={id}
                style={themeTokens(style, 0)}
                aria-pressed={value[group] === id}
                onClick={() => change({ ...value, [group]: id })}
              >
                <Preview id={id} />
                {style.name}
              </button>
            ))}
          </div>
        </fieldset>
      ))}
      <label>
        Color treatment
        <select
          value={value.mode}
          onChange={(e) =>
            change({ ...value, mode: e.target.value as Appearance['mode'] })
          }
        >
          <option value="original">Original</option>
          <option value="gradient">Gradient</option>
        </select>
      </label>
      <label>
        Glow intensity · {value.glow}%
        <input
          type="range"
          min="0"
          max="100"
          value={value.glow}
          onChange={(e) => change({ ...value, glow: Number(e.target.value) })}
        />
      </label>
      <label className="check">
        <input
          type="checkbox"
          checked={value.reduce}
          onChange={(e) => change({ ...value, reduce: e.target.checked })}
        />
        Reduce motion
      </label>
      <button className="reset" onClick={() => change(defaults)}>
        Reset appearance to defaults
      </button>
    </section>
  )
}
