import { enqueueBuild } from './economy'
import { enqueueOrder, isStructure } from './units'
import { clampToMap } from './world'
import type { AirframeKind } from './airframes'
import type { Command, CommandKind, EntityKind, MatchState, Order, PlayerId, Vec2 } from './types'

/** §8.1 valid-for column: move/hold are universal, attack orders need a weapon */
const UNARMED: readonly AirframeKind[] = ['awacs', 'ewJammer']

export function canOrder(kind: EntityKind, order: CommandKind): boolean {
  if (isStructure(kind)) return false // §8.1: controllables only
  if (order === 'move' || order === 'hold') return true
  return !UNARMED.includes(kind as AirframeKind)
}

const finite = (p: Vec2): boolean => Number.isFinite(p.x) && Number.isFinite(p.z)

/** §4.1 step 1 (input drain): validate + enqueue one manual command batch (§8.8) */
export function applyCommand(state: MatchState, cmd: Command): boolean {
  // §8.1: build is a base action through the airfield queue, not an entity order
  if (cmd.kind === 'build') return cmd.buildKind !== undefined && enqueueBuild(state, cmd.playerId, cmd.buildKind)
  let applied = false
  for (const unitId of new Set(cmd.unitIds)) { // D4: one selection names a unit once
    const e = state.entities.get(unitId)
    if (!e || e.owner !== cmd.playerId || !canOrder(e.kind, cmd.kind)) continue

    const order = buildOrder(state, cmd, cmd.playerId)
    if (!order) continue
    if (enqueueOrder(e, order, 'MANUAL')) applied = true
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
    return { kind: 'attack', targetId: target.id }
  }
  return { kind: 'hold' }
}
