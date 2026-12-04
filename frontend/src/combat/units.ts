import { AIRFRAME_STATS, type AirframeKind } from './airframes'
import { STRUCTURE_STATS } from './world'
import type { Entity, EntityKind, MatchState, PlayerId, StructureKind, Vec2 } from './types'

export function isStructure(kind: EntityKind): boolean {
  return kind === 'airfield' || kind === 'aaBattery'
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
