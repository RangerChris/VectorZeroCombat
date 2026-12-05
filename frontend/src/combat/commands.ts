import { isDetected } from './detection'
import { enqueueBuild } from './economy'
import { enqueueOrder, isStructure } from './units'
import { clampToMap } from './world'
import type { AirframeKind } from './airframes'
import type { Command, CommandKind, EntityKind, Formation, MatchState, Order, OrderClass, PlayerId, Vec2 } from './types'

/** §8.1 valid-for column: move/hold/retreat are universal, attack orders need a
 * weapon, strikeRun is stealth-bomber-only, setFormation is drone-squadron-only */
const UNARMED: readonly AirframeKind[] = ['awacs', 'ewJammer']

export function canOrder(kind: EntityKind, order: CommandKind): boolean {
  if (isStructure(kind)) return false // §8.1: controllables only
  if (order === 'move' || order === 'hold' || order === 'retreat') return true
  if (order === 'strikeRun') return kind === 'stealthBomber' // §8.1
  if (order === 'setFormation') return kind === 'drone' // §8.4
  return !UNARMED.includes(kind as AirframeKind)
}

/** §8.4 formation keys — applied directly (a shape switch is not a queued route) */
const FORMATIONS: ReadonlySet<Formation> = new Set(['wedge', 'line', 'echelon', 'ball'])

const finite = (p: Vec2): boolean => Number.isFinite(p.x) && Number.isFinite(p.z)

/** §4.1 step 1 (input drain): validate + enqueue one command batch. `cls`
 * defaults to MANUAL (player input); the phase-4 AI issues its orders as AUTO
 * (§8.8: "AI-issued orders" are sim-generated), which appends at the tail. */
export function applyCommand(state: MatchState, cmd: Command, cls: OrderClass = 'MANUAL'): boolean {
  // §8.1: build is a base action through the airfield queue, not an entity order
  if (cmd.kind === 'build') return cmd.buildKind !== undefined && enqueueBuild(state, cmd.playerId, cmd.buildKind)
  let applied = false
  for (const unitId of new Set(cmd.unitIds)) { // D4: one selection names a unit once
    const e = state.entities.get(unitId)
    if (!e || e.owner !== cmd.playerId || !canOrder(e.kind, cmd.kind)) continue
    if (cmd.kind === 'setFormation') {
      if (cmd.formation && FORMATIONS.has(cmd.formation)) {
        e.formation = cmd.formation // §8.4: cosmetic geometry switch, immediate
        applied = true
      }
      continue
    }
    const order = buildOrder(state, cmd, cmd.playerId)
    if (!order) continue
    if (enqueueOrder(e, order, cls)) applied = true
  }
  return applied
}

function buildOrder(state: MatchState, cmd: Command, owner: PlayerId): Order | undefined {
  if (cmd.kind === 'move' || cmd.kind === 'attackMove') {
    // D3: a non-finite point would survive clamping as NaN and never resolve
    return cmd.point && finite(cmd.point) ? { kind: cmd.kind, point: clampToMap(cmd.point) } : undefined
  }
  if (cmd.kind === 'attack') {
    const target = cmd.targetId != null ? state.entities.get(cmd.targetId) : undefined
    if (!target || target.owner === owner) return undefined
    if (isDetected(target, owner, state.tick)) return { kind: 'attack', targetId: target.id }
    // §5.6: an attack against a ghost routes to the last-seen position; a
    // never-seen unit is un-orderable (also the AI-honesty gate for phase 4)
    const seen = target.detectedBy?.[owner]
    return seen ? { kind: 'attackMove', point: clampToMap(seen.lastSeen.pos) } : undefined
  }
  if (cmd.kind === 'strikeRun') {
    // §4.5: the target is an enemy structure or a point (point strikes hit what they hit)
    if (cmd.targetId != null) {
      const target = state.entities.get(cmd.targetId)
      if (!target || target.owner === owner || !isStructure(target.kind)) return undefined
      return { kind: 'strikeRun', targetId: target.id }
    }
    return cmd.point && finite(cmd.point) ? { kind: 'strikeRun', point: clampToMap(cmd.point) } : undefined
  }
  if (cmd.kind === 'retreat') return { kind: 'retreat' } // §8.7: fly home and dock
  return { kind: 'hold' }
}
