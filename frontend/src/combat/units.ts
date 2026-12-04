import { AIRFRAME_STATS, type AirframeKind } from './airframes'
import { STRUCTURE_STATS } from './world'
import type { Entity, EntityKind, MatchState, Order, OrderClass, PlayerId, StructureKind, Vec2 } from './types'

export function isStructure(kind: EntityKind): kind is StructureKind {
  return (
    kind === 'airfield' || kind === 'aaBattery' || kind === 'radarStation' || kind === 'supplyDepot'
  )
}

/** A drone squadron is one entity (§8.4): 12 slots of 20 HP behind the leader */
export function isSquadron(entity: Entity): boolean {
  return entity.kind === 'drone'
}

export function alive(entity: Entity): boolean {
  return isSquadron(entity) ? (entity.aliveCount ?? 0) > 0 : entity.hp > 0
}

export function baseHp(kind: EntityKind): number {
  // the isStructure guard above already proved which record we're in
  return isStructure(kind) ? STRUCTURE_STATS[kind as StructureKind].hp : AIRFRAME_STATS[kind as AirframeKind].hp
}

/** Weapon for the immediate-damage model (§4.1); null = cannot shoot */
export function weaponOf(entity: Entity): { dps: number; range: number } | null {
  if (isStructure(entity.kind)) {
    const s = STRUCTURE_STATS[entity.kind as StructureKind]
    return s.weaponDps > 0 ? { dps: s.weaponDps, range: s.weaponRange } : null
  }
  const s = AIRFRAME_STATS[entity.kind as AirframeKind]
  return s.weaponDps > 0 ? { dps: s.weaponDps, range: s.weaponRange } : null
}

export interface SpawnOptions {
  owner: PlayerId
  kind: EntityKind
  pos: Vec2
  heading?: number
}

export function spawnEntity(state: MatchState, opts: SpawnOptions): Entity {
  const maxHp = baseHp(opts.kind)
  const entity: Entity = {
    id: state.nextEntityId++,
    owner: opts.owner,
    kind: opts.kind,
    pos: { x: opts.pos.x, z: opts.pos.z },
    heading: opts.heading ?? Math.atan2(-opts.pos.z, -opts.pos.x), // face the map middle
    speed: 0,
    hp: maxHp,
    maxHp,
    orderQueue: [],
    orderState: 'IDLE',
  }
  if (isSquadron(entity)) {
    entity.aliveCount = 12
    entity.carryDamage = 0
    entity.formation = 'wedge'
  }
  if (isStructure(entity.kind)) {
    entity.heading = 0
    entity.speed = 0
  }
  state.entities.set(entity.id, entity)
  return entity
}

/** §8.8: hold/retreat abort the in-progress order instead of waiting.
 * TODO(§8.7): `retreat` orders (and the released-bomb egress deference) arrive
 * with §8.7/§4.5; the interrupt mechanism applies to them the same way. */
export const INTERRUPTING_ORDERS: ReadonlySet<string> = new Set(['hold', 'retreat'])
/** §8.8: AUTO orders enter only while AUTO entries < 4 (else dropped, re-offered) */
export const AUTO_QUEUE_CAP = 4
/** §8.8: queue length caps at 5 — only reachable via manual front-insertion */
export const QUEUE_MAX = 5

/** §8.8 order-queue precedence:
 * - MANUAL non-interrupting: front-insert (position 0); the in-progress head is
 *   pushed back to position 1 with its orderState retained and resumes on return.
 * - MANUAL interrupting (hold/retreat): abort the in-progress order immediately.
 * - AUTO: append at the tail only while AUTO entries < 4, else dropped. */
export function enqueueOrder(entity: Entity, order: Order, cls: OrderClass): boolean {
  if (cls === 'AUTO') {
    if (entity.orderQueue.filter(e => e.cls === 'AUTO').length >= AUTO_QUEUE_CAP) return false
    entity.orderQueue.push({ order, cls })
    return true
  }
  if (INTERRUPTING_ORDERS.has(order.kind)) {
    entity.orderQueue.shift() // discarded, not pushed back (§8.8)
    entity.orderQueue.unshift({ order, cls })
    entity.orderState = 'IDLE'
    entity.engageAnchor = undefined
    entity.lostTargetSinceTick = undefined
    return true
  }
  const head = entity.orderQueue[0]
  if (head) {
    head.state = entity.orderState
    head.lostTargetSinceTick = entity.lostTargetSinceTick
  }
  entity.orderQueue.unshift({ order, cls })
  entity.orderState = 'IDLE' // the new order takes over at once
  entity.engageAnchor = undefined
  entity.lostTargetSinceTick = undefined
  while (entity.orderQueue.length > QUEUE_MAX) entity.orderQueue.pop() // overflow: oldest tail drops
  return true
}

/** Shift the head entry (completed/abandoned order) and resume the next entry's
 * retained state, if any (§8.8); an empty queue parks the unit. */
export function popOrderEntry(entity: Entity): void {
  entity.orderQueue.shift()
  entity.engageAnchor = undefined
  const next = entity.orderQueue[0]
  if (!next) {
    entity.orderState = 'IDLE'
    entity.lostTargetSinceTick = undefined
    return
  }
  if (next.state !== undefined) {
    entity.orderState = next.state
    entity.lostTargetSinceTick = next.lostTargetSinceTick
    next.state = undefined
    next.lostTargetSinceTick = undefined
  }
}

/** §4.3 damage: HP subtraction, no shields/armor. Squadrons fill carryDamage first. */
export function applyDamage(state: MatchState, target: Entity, dmg: number, attackerId: number): boolean {
  target.lastDamagedBy = { id: attackerId, tick: state.tick }
  if (isSquadron(target)) {
    target.carryDamage = (target.carryDamage ?? 0) + dmg
    while ((target.carryDamage ?? 0) >= target.hp && (target.aliveCount ?? 0) > 0) {
      target.carryDamage = (target.carryDamage ?? 0) - target.hp
      target.aliveCount = (target.aliveCount ?? 0) - 1
    }
    return (target.aliveCount ?? 0) <= 0
  }
  target.hp -= dmg
  return target.hp <= 0
}

/** §4.3: resolve deaths — removal + kill-log event */
export function pruneDead(state: MatchState): void {
  for (const id of [...state.entities.keys()].sort((a, b) => a - b)) {
    const e = state.entities.get(id)
    if (!e || alive(e)) continue
    state.entities.delete(id)
    state.events.push({ type: 'entityDestroyed', tick: state.tick, id, kind: e.kind, owner: e.owner })
  }
}
