import { useEffect, useRef } from 'react'
import { AIRFRAME_STATS, CLOUDS, NO_FLY_ZONES, TERRAIN, ZONES } from '../combat'
import { STRUCTURE_STATS } from '../combat'
import { kindLabel } from '../combat'
import type { AiDifficulty, BuildKind, Formation } from '../combat'
import type { Alert, HudView, MinimapView, RosterEntry } from '../combat'
import { COLORS, FONT, MONO, btn, label, panel } from './ui'

// §8.6 HUD chrome — dumb components over the pure hud.ts view models.
// Color/typography tokens come from render/ui.ts; :hover classes in index.css.

const SIDE_HEX = ['#41c4ff', '#ff4b3e', '#5a6a7a'] // blue, red, neutral
const OWNER_HEX = (owner: 0 | 1 | null): string => (owner === null ? SIDE_HEX[2] : SIDE_HEX[owner])

const hpFracColor = (f: number): string => (f > 0.5 ? COLORS.ok : f > 0.25 ? COLORS.warn : COLORS.danger)

/** §10.2: pick a difficulty before the match spawns (defaults to medium) */
export function DifficultySelector({ onStart }: { onStart: (difficulty: AiDifficulty) => void }) {
  return (
    <div
      style={{
        position: 'fixed',
        inset: 0,
        display: 'flex',
        flexDirection: 'column',
        alignItems: 'center',
        justifyContent: 'center',
        gap: 28,
        fontFamily: FONT,
        color: COLORS.text,
        background: COLORS.bg,
      }}
    >
      <div>
        <div style={{ fontSize: 44, letterSpacing: 10, color: COLORS.bright, textShadow: '0 0 24px rgba(65,196,255,0.35)' }}>
          VECTOR ZERO COMBAT
        </div>
        <div style={{ marginTop: 8, textAlign: 'center' }}>
          <span style={{ ...label, letterSpacing: 4 }}>tactical air command · proof of concept</span>
        </div>
      </div>
      <div style={{ ...label, fontSize: 11 }}>choose the enemy AI's difficulty — no resource cheats at any level</div>
      <div style={{ display: 'flex', gap: 16 }}>
        {(['easy', 'medium', 'hard'] as const).map(d => (
          <button
            key={d}
            onClick={() => onStart(d)}
            className="vzc-btn"
            style={{ ...btn, fontSize: 17, letterSpacing: 3, padding: '13px 34px', textTransform: 'uppercase' }}
          >
            {d}
          </button>
        ))}
      </div>
    </div>
  )
}

/** Player unit strip (§8.6): one card per own living unit — name, stats, state.
 * Click a card to select that unit in the world. */
export function UnitRoster({
  roster,
  selected,
  onSelect,
}: {
  roster: RosterEntry[]
  selected: ReadonlySet<number>
  onSelect: (id: number) => void
}) {
  return (
    <div
      className="vzc-scroll"
      style={{
        ...panel,
        left: 12,
        right: 12,
        bottom: 12,
        display: 'flex',
        gap: 8,
        overflowX: 'auto',
        alignItems: 'stretch',
      }}
    >
      {roster.map(r => {
        const isSel = selected.has(r.id)
        return (
          <button
            key={r.id}
            onClick={() => onSelect(r.id)}
            className={isSel ? 'vzc-btn sel' : 'vzc-btn'}
            style={{
              flex: '0 0 210px',
              textAlign: 'left',
              padding: '7px 9px',
              fontFamily: FONT,
              color: COLORS.text,
            }}
          >
            <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 12, fontWeight: 600 }}>
              <span style={{ color: isSel ? COLORS.accent : COLORS.bright }}>
                {r.name}
                {r.aliveCount !== undefined && r.aliveCount > 0 && r.kind === 'drone' ? ` ${r.aliveCount}/12` : ''}
              </span>
              <span style={{ color: COLORS.dim, fontWeight: 400 }}>
                {r.docked && 'DOCK'}
                {r.jammed && <span style={{ color: COLORS.warn }}>JAM</span>}
              </span>
            </div>
            <div style={{ background: COLORS.hp, height: 4, marginTop: 4, borderRadius: 2 }}>
              <div
                style={{
                  width: `${Math.max(0, r.hpFrac) * 100}%`,
                  height: '100%',
                  background: hpFracColor(r.hpFrac),
                  borderRadius: 2,
                }}
              />
            </div>
            <div style={{ fontSize: 10, color: COLORS.dim, marginTop: 3, fontFamily: MONO }}>
              {r.stats.unarmed ? 'unarmed' : `${r.stats.dps} dps @ ${r.stats.range}`} · spd {r.stats.speed}
            </div>
            <div style={{ fontSize: 10, color: '#9db4cc', marginTop: 2 }}>{r.orderLabel}</div>
          </button>
        )
      })}
    </div>
  )
}

/** §8.6 selection panel: type, HP, n/12 strength, order, formation, flags */
export function SelectionPanel({ hud, onFormation }: { hud: HudView; onFormation: (f: Formation) => void }) {
  if (hud.selection.length === 0) return null
  const droneSquads = hud.selection.filter(s => s.kind === 'drone' && !s.docked)
  return (
    <div className="vzc-scroll" style={{ ...panel, left: 12, bottom: 118, width: 300, maxHeight: '38vh', overflowY: 'auto' }}>
      <div style={{ ...label, marginBottom: 6 }}>selection</div>
      {hud.selection.map(s => {
        const squad = s.aliveCount !== undefined && s.aliveCount > 0 && s.kind === 'drone'
        return (
          <div key={s.id} style={{ marginBottom: 10 }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 13, fontWeight: 600 }}>
              <span style={{ color: COLORS.bright }}>{kindLabel(s.kind)}{squad ? ` ${s.aliveCount}/12` : ''}</span>
              <span>
                {s.docked && <span style={{ color: COLORS.dim, fontSize: 10, letterSpacing: 1 }}>DOCKED</span>}
                {s.jammed && <span style={{ color: COLORS.warn, fontSize: 10 }}>JAMMED</span>}
              </span>
            </div>
            <div style={{ background: COLORS.hp, height: 5, marginTop: 4, borderRadius: 2 }}>
              <div
                style={{
                  width: `${Math.max(0, s.hpFrac) * 100}%`,
                  height: '100%',
                  background: hpFracColor(s.hpFrac),
                  borderRadius: 2,
                }}
              />
            </div>
            <div style={{ fontSize: 11, color: COLORS.dim, marginTop: 3 }}>{s.orderLabel}</div>
            {squad && droneSquads.length > 0 && (
              <div style={{ display: 'flex', gap: 4, marginTop: 4 }}>
                {(['wedge', 'line', 'echelon', 'ball'] as const).map(f => (
                  <button
                    key={f}
                    onClick={() => onFormation(f)}
                    className={s.formation === f ? 'vzc-btn sel' : 'vzc-btn'}
                    style={{
                      fontFamily: FONT,
                      fontSize: 10,
                      padding: '2px 7px',
                      textTransform: 'uppercase',
                      letterSpacing: 0.5,
                    }}
                  >
                    {f}
                  </button>
                ))}
              </div>
            )}
          </div>
        )
      })}
    </div>
  )
}

const BUILD_ORDER: readonly { kind: BuildKind; cost: number; seconds: number }[] = [
  ...(['drone', 'helicopter', 'fighterJet', 'ewJammer', 'interceptor', 'awacs', 'stealthBomber'] as const)
    .map(k => ({ kind: k as BuildKind, cost: AIRFRAME_STATS[k].cost, seconds: AIRFRAME_STATS[k].buildSeconds })),
  ...(['radarStation', 'supplyDepot', 'aaBattery'] as const)
    .map(k => ({ kind: k as BuildKind, cost: STRUCTURE_STATS[k].cost, seconds: STRUCTURE_STATS[k].buildSeconds })),
]

/** §8.6 build bar: credits, income, the 7 airframes + 3 structures, queue readout */
export function BuildBar({ hud, onBuild }: { hud: HudView; onBuild: (kind: BuildKind) => void }) {
  const q = hud.queue
  return (
    <div style={{ ...panel, left: '50%', transform: 'translateX(-50%)', bottom: 118, display: 'flex', alignItems: 'center', gap: 10 }}>
      <div style={{ minWidth: 128, textAlign: 'center', padding: '0 6px' }}>
        <div style={{ fontSize: 20, color: COLORS.bright, fontFamily: MONO, fontWeight: 600 }}>{Math.floor(hud.credits)} cr</div>
        <div style={{ fontSize: 11, color: COLORS.ok, fontFamily: MONO }}>+{hud.income}/s</div>
      </div>
      <div style={{ width: 1, alignSelf: 'stretch', background: '#1d3a56', margin: '0 2px' }} />
      {BUILD_ORDER.map(b => (
        <button
          key={b.kind}
          onClick={() => onBuild(b.kind)}
          disabled={hud.credits < b.cost}
          title={b.kind}
          className="vzc-btn"
          style={{
            fontFamily: FONT,
            fontSize: 11,
            padding: 5,
          }}
        >
          <div style={{ color: hud.credits < b.cost ? '#54688a' : COLORS.bright, fontFamily: MONO }}>{b.cost}</div>
          <div style={{ color: COLORS.dim }}>{b.seconds}s</div>
        </button>
      ))}
      <div style={{ width: 1, alignSelf: 'stretch', background: '#1d3a56', margin: '0 2px' }} />
      <div style={{ minWidth: 130, fontSize: 11, color: COLORS.dim }}>
        <div>queue: <span style={{ fontFamily: MONO }}>{q.items}</span></div>
        {q.currentKind && (
          <div>
            {kindLabel(q.currentKind)} {Math.min(100, Math.round(q.currentProgress * 100))}%
            {q.currentSeconds > 0 ? ` · ${Math.ceil(q.currentSeconds)}s` : ''}
            {q.depotBoost ? ' · ×1.25' : ''}
          </div>
        )}
      </div>
    </div>
  )
}

/** §8.6 minimap: 2D top-down of everything minimapView already filtered for us */
export function Minimap({ mini, matchTime }: { mini: MinimapView; matchTime: number }) {
  const ref = useRef<HTMLCanvasElement>(null)
  const W = 300 // map 6000 × 4000 → 300 × 200 px, scale 0.05
  const H = 200
  useEffect(() => {
    const ctx = ref.current?.getContext('2d')
    if (!ctx) return
    const sx = (x: number): number => ((x + 3000) / 6000) * W
    const sy = (z: number): number => ((z + 2000) / 4000) * H
    ctx.clearRect(0, 0, W, H)
    ctx.fillStyle = '#060a12'
    ctx.fillRect(0, 0, W, H)
    for (const t of TERRAIN) {
      ctx.fillStyle = '#122232'
      ctx.beginPath()
      ctx.arc(sx(t.x), sy(t.z), t.r * 0.05, 0, Math.PI * 2)
      ctx.fill()
    }
    for (const c of CLOUDS) {
      ctx.fillStyle = 'rgba(159,199,232,0.25)'
      ctx.beginPath()
      ctx.arc(sx(c.x), sy(c.z), c.r * 0.05, 0, Math.PI * 2)
      ctx.fill()
    }
    for (const n of NO_FLY_ZONES) {
      ctx.strokeStyle = 'rgba(255,75,62,0.6)'
      ctx.beginPath()
      ctx.arc(sx(n.x), sy(n.z), n.r * 0.05, 0, Math.PI * 2)
      ctx.stroke()
    }
    for (const z of mini.zones) {
      const spec = ZONES.find(s => s.id === z.id)!
      // §7.4: contested only reads yellow when an owned zone is being fought over
      ctx.strokeStyle = z.contested && z.owner !== null ? '#e8d24b' : OWNER_HEX(z.owner)
      ctx.beginPath()
      ctx.arc(sx(spec.x), sy(spec.z), spec.r * 0.05, 0, Math.PI * 2)
      ctx.stroke()
    }
    for (const u of mini.units) {
      const ghostDot = u.ghost
      ctx.strokeStyle = ghostDot ? '#6f8199' : OWNER_HEX(u.owner as 0 | 1)
      if (ghostDot) {
        // hollow ghost dot + "last seen" age (§5.6 ruling: age = (tick − lastSeenTick)/10)
        ctx.beginPath()
        ctx.arc(sx(u.x), sy(u.z), 2.5, 0, Math.PI * 2)
        ctx.stroke()
        if (u.lastSeenTick !== undefined) {
          const age = Math.max(0, Math.floor((matchTime - u.lastSeenTick) / 10))
          ctx.fillStyle = '#6f8199'
          ctx.font = '8px monospace'
          ctx.fillText(`${age}s`, sx(u.x) + 4, sy(u.z) - 3)
        }
      } else {
        ctx.fillStyle = OWNER_HEX(u.owner as 0 | 1)
        ctx.beginPath()
        ctx.arc(sx(u.x), sy(u.z), u.kind === 'airfield' ? 5 : 2.5, 0, Math.PI * 2)
        ctx.fill()
      }
    }
    for (const base of mini.airfieldHp) {
      ctx.fillStyle = base.frac > 0.25 ? '#3fae6a' : '#ff4b3e'
      const bx = base.owner === 0 ? 4 : W - 44
      const by = base.owner === 0 ? H - 8 : 4
      ctx.fillRect(bx, by, 40 * base.frac, 4)
    }
  }, [mini, matchTime])
  return (
    <div style={{ ...panel, right: 12, top: 12, padding: 6 }}>
      <div style={{ ...label, fontSize: 9, margin: '0 0 4px 4px' }}>tactical map</div>
      <canvas ref={ref} width={W} height={H} />
    </div>
  )
}

/** §8.6 alerts: the consumer accumulates alertView() output across ticks */
export function Alerts({ alerts }: { alerts: Alert[] }) {
  return (
    <div style={{ position: 'fixed', top: 12, left: '50%', transform: 'translateX(-50%)', display: 'flex', flexDirection: 'column', gap: 4, alignItems: 'center' }}>
      {alerts.slice(-3).map(a => (
        <div
          key={`${a.tick}:${a.text}`}
          style={{ ...panel, position: 'static', padding: '4px 14px', fontSize: 12, background: 'rgba(6,10,18,0.88)', borderLeft: '2px solid #e8d24b' }}
        >
          {a.text}
        </div>
      ))}
    </div>
  )
}
