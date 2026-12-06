// HUD design tokens (§8.6): one place for chrome colors/typography so the
// panels, buttons and alerts read as one console. Hover/scrollbar behavior
// that inline styles can't express lives in index.css (.vzc-* classes).

export const FONT = "'Segoe UI', system-ui, -apple-system, sans-serif"
export const MONO = "'Cascadia Mono', Consolas, monospace"

export const COLORS = {
  bg: '#060a12',
  text: '#cfe3f5',
  dim: '#7c93ac',
  bright: '#f4f8ff',
  accent: '#41c4ff',
  accentDim: '#2d6ca4',
  warn: '#e8d24b',
  danger: '#ff4b3e',
  ok: '#3fae6a',
  hp: '#12212f',
  neutral: '#5a6a7a',
  ghost: '#6f8199',
} as const

// §8.6-ish: blue = player (0), red = AI (1)
export const SIDE_HEX = [COLORS.accent, COLORS.danger] as const
export type Side = 0 | 1

export const sideColor = (owner: Side): string => SIDE_HEX[owner]

/** Hot rounds read warmer than the team chrome so tracers stay legible in-arc. */
export const TRACER_HEX = ['#ffd166', '#ff8c5a'] as const

export const zoneColor = (z: { owner: number | null; contested: boolean }): string =>
  z.contested && z.owner !== null ? COLORS.warn : z.owner === null ? COLORS.neutral : sideColor(z.owner as Side)

/** Shared panel chrome: cool gradient + inner top light + drop shadow */
export const panel: React.CSSProperties = {
  position: 'fixed',
  fontFamily: FONT,
  color: COLORS.text,
  background: 'linear-gradient(165deg, rgba(13,24,39,0.88), rgba(6,10,18,0.84))',
  border: '1px solid #1d3a56',
  borderRadius: 8,
  boxShadow: '0 10px 28px rgba(0,0,0,0.45), inset 0 1px 0 rgba(120,180,240,0.08)',
  backdropFilter: 'blur(4px)',
  padding: 10,
}

/** Uppercase section label — the console "header voice" */
export const label: React.CSSProperties = {
  fontSize: 10,
  letterSpacing: 1.5,
  textTransform: 'uppercase',
  color: COLORS.dim,
}

export const btn: React.CSSProperties = {
  fontFamily: FONT,
  color: COLORS.text,
  background: 'linear-gradient(180deg, #101c2c, #0b1523)',
  border: '1px solid #1d3a56',
  borderRadius: 6,
  cursor: 'pointer',
}
