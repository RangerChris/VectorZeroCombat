import { AIRFRAME_STATS, type AirframeKind } from './airframes'
import { applyCommand } from './commands'
import { multiplier, targetClass } from './effectiveness'
import { tickAnnihilation, tickEconomy, tickZones } from './economy'
import { alive, applyDamage, isSquadron, isStructure, popOrderEntry, pruneDead, spawnEntity, weaponOf } from './units'
import { AA_POS, AIRFIELD_POS, DT, MAP_BOUNDS, ZONES, distance, losBlocked } from './world'
import type { Command, Entity, EntityKind, MatchState, Vec2 } from './types'

const DEG2RAD = Math.PI / 180
const ARRIVE_EPS = 10 // world units ("close enough to the ordered point")
const IDLE_TRIGGER = 1.2 // §8.3: idle auto-defense trigger = 1.2 × weapon range
const ENGAGE_DROP = 1.5 // engagement kept while a target stays within 1.5 × range
const ENGAGE_DROP_TICKS = 30 // ...and only dropped after it has been gone for 3 s
const IDLE_LEASH = 200 // §8.3: idle engagements never pursue past their hold spot
const AUTO_EVADE = 600 // §4.2: unarmed types flee armed enemies inside this
const TAIL_GUN_RANGE = 250 // §4.2: bomber tail gun
const TAIL_GUN_TICKS = 30 // ...only at enemies that hit it within the last 3 s

/**
 * @param seed — u32×4 per §11.1. Phase 1 consumes no randomness at all
 * (no AI tie-break jitter yet); the seed is carried for snapshot fidelity.
 */
export function createMatch(seed: [number, number, number, number]): MatchState {
  const state: MatchState = {
    tick: 0,
    seed,
    players: [
      { credits: 400, buildQueue: [], annihilationTicks: 0 },
      { credits: 400, buildQueue: [], annihilationTicks: 0 },
    ],
    entities: new Map(),
    zones: ZONES.map(z => ({ id: z.id, owner: null, captureTicks: [0, 0], contested: false, holds: [false, false] })),
    nextEntityId: 1,
    events: [],
    winner: null,
  }
  for (const player of [0, 1] as const) {
    spawnEntity(state, { owner: player, kind: 'airfield', pos: AIRFIELD_POS[player] })
    spawnEntity(state, { owner: player, kind: 'aaBattery', pos: AA_POS[player] })
    // Phase 1 has no economy (§6 untouched), so both sides deploy the same
    // symmetric starter force to have something to select, move and fight with.
    for (const [kind, x, z] of PHASE1_START) {
      const side = player === 0 ? 1 : -1 // point-mirror through the origin (§7.1)
      spawnEntity(state, { owner: player, kind, pos: { x: x * side, z: z * side } })
    }
  }
  return state
}

/** Player-0 starting row behind the airfield; player 1 gets the point mirror */
const PHASE1_START: readonly (readonly [AirframeKind, number, number])[] = [
  ['awacs', -1200, -1900],
  ['ewJammer', -900, -1900],
  ['fighterJet', -600, -1900],
  ['fighterJet', -300, -1900],
  ['drone', 0, -1950],
  ['helicopter', 300, -1900],
  ['interceptor', 600, -1900],
  ['stealthBomber', 900, -1900],
]

/** §4.1 fixed tick order: input → economy → orders/movement → damage → zones → win check */
export function step(state: MatchState, commands: Command[]): MatchState {
  state.events = []
  for (const cmd of commands) applyCommand(state, cmd)

  // §4.1 step 2: income, build queues, completions
  tickEconomy(state)

  // §11.1: entity update order = ascending immutable id
  const ids = sortedIds(state)

  for (const id of ids) {
    const e = state.entities.get(id)
    if (e && alive(e)) updateEntity(state, e)
  }

  firePhase(state, ids)

  // TODO(§4.1 step 7): bomb entities tick after the fire phase — a released
  // bomb's blast can kill a unit that already fired this tick (§4.6 note). No
  // bombs exist yet; ordering guard when bombing.ts lands.

  tickZones(state)
  checkWinner(state)
  for (const id of ids) {
    const e = state.entities.get(id)
    if (e) e.targetId = undefined // transient per tick; not serialized
  }
  state.tick++
  return state
}

function sortedIds(state: MatchState): number[] {
  return [...state.entities.keys()].sort((a, b) => a - b)
}

// --- order state machine + movement (§4.1 step 3, §8.3) --------------------

function updateEntity(state: MatchState, e: Entity): void {
  e.targetId = undefined
  if (isStructure(e.kind)) {
    // §4.2: AA batteries always auto-target
    const weapon = weaponOf(e)
    e.targetId = weapon ? bestTarget(state, e, weapon, weapon.range)?.id : undefined
    return
  }

  // §6.2: docked at the pad until the takeoff delay expires, then fly out
  if (e.dockedUntilTick !== undefined) {
    if (e.dockedUntilTick > state.tick) {
      e.orderState = 'DOCKED'
      e.speed = 0
      return
    }
    e.dockedUntilTick = undefined
  }

  const stats = AIRFRAME_STATS[e.kind as AirframeKind] // structure branch returned above
  const weapon = weaponOf(e)
  const head = e.orderQueue[0] // §8.8: entries carry {order, cls, state}
  let order = head?.order ?? null

  // §4.2 unarmed auto-evade. Phase-1 simplification: evasion overrides ordered
  // movement outright (route blending comes with §8.6's full order model).
  if (!weapon) {
    const threat = nearestArmedEnemy(state, e, AUTO_EVADE)
    if (threat) {
      steer(e, e.pos.x - threat.pos.x, e.pos.z - threat.pos.z, stats.maxSpeed, stats)
      integrate(e)
      return
    }
  }

  let engage: Entity | null = null
  if (weapon) {
    const noAuto = e.kind === 'stealthBomber' // §4.2: bombers never auto-engage
    // manual attack overrides auto-target while the target lives (§4.2)
    if (order?.kind === 'attack') {
      const t = state.entities.get(order.targetId)
      if (t && alive(t)) engage = t
      else popOrderEntry(e) // §8.3 target dead → pop; the next entry resumes its retained state
      order = e.orderQueue[0]?.order ?? null
    }
    if (!engage && e.orderState === 'ENGAGING' && !noAuto) {
      const t = bestTarget(state, e, weapon, weapon.range * ENGAGE_DROP)
      if (t) {
        engage = t
        e.lostTargetSinceTick = undefined
      } else if (e.lostTargetSinceTick === undefined) {
        e.lostTargetSinceTick = state.tick // start the disengage grace (§8.3: 3 s)
        brake(e, stats) // hold the engagement; disengage only once the latch elapses
        return
      } else if (state.tick - e.lostTargetSinceTick < ENGAGE_DROP_TICKS) {
        brake(e, stats) // keep the engagement state, nothing to shoot at yet
        return
      }
      // else: drop through to disengage
    }
    if (!engage && order?.kind === 'attackMove' && e.orderState === 'MOVING' && !noAuto) {
      engage = bestTarget(state, e, weapon, weapon.range) // engage along the route
    }
    if (!engage && (!order || order.kind === 'hold') && e.orderState === 'IDLE' && !noAuto) {
      const t = bestTarget(state, e, weapon, weapon.range * IDLE_TRIGGER)
      if (t) {
        engage = t
        e.engageAnchor = { x: e.pos.x, z: e.pos.z } // leash origin (§8.3)
      }
    }
  }

  if (engage && weapon) {
    e.orderState = 'ENGAGING'
    e.targetId = engage.id
    const d = distance(e.pos, engage.pos)
    const leashed = e.engageAnchor !== undefined && distance(e.pos, e.engageAnchor) >= IDLE_LEASH
    if (d > weapon.range && !leashed) moveToPoint(e, engage.pos, stats)
    else face(e, engage.pos, stats)
    return
  }

  if (e.orderState === 'ENGAGING') {
    e.orderState = order?.kind === 'move' || order?.kind === 'attackMove' ? 'MOVING' : 'IDLE'
    e.engageAnchor = undefined
    e.lostTargetSinceTick = undefined
  }

  if (order?.kind === 'move' || order?.kind === 'attackMove') {
    e.orderState = 'MOVING'
    moveToPoint(e, order.point, stats)
    if (distance(e.pos, order.point) <= ARRIVE_EPS) popOrderEntry(e)
    return
  }

  // hold / nothing ordered: park
  if (e.orderState !== 'IDLE') e.orderState = 'IDLE'
  brake(e, stats)
}

// --- targeting & damage (§4.1 step 6, §4.2, §4.6) ---------------------------

interface Shot {
  shooterId: number
  target: Entity
  dmg: number
}

/**
 * §4.6 fire-phase resolution: snapshot → compute shots in ascending shooter id
 * against the snapshot → apply all damage after every shot is computed,
 * accumulated in the same ascending-id order (deterministic float rounding) →
 * deaths resolve at phase end (pruneDead).
 */
function firePhase(state: MatchState, ids: number[]): void {
  const shots: Shot[] = []
  for (const id of ids) {
    const e = state.entities.get(id)
    if (!e || !alive(e)) continue // snapshot-valid shooters only (§4.6 step 2)
    const target = e.targetId != null ? state.entities.get(e.targetId) : undefined
    registerShot(shots, e, target, weaponOf(e))
    if (e.kind === 'stealthBomber') tailGunShot(state, shots, e)
  }
  // §4.6 step 3: accumulate in ascending shooter-id order — shots were
  // registered ascending, so the array order IS the accumulation order.
  for (const shot of shots) applyDamage(state, shot.target, shot.dmg, shot.shooterId)
  pruneDead(state) // §4.6 step 4: deaths resolve at phase end
}

/** §4.2 targeting gate against the (pre-phase) snapshot: range + unblocked LOS */
function registerShot(shots: Shot[], e: Entity, target: Entity | undefined, weapon: { dps: number; range: number } | null): void {
  if (!weapon || !target || !alive(target) || target.owner === e.owner) return
  if (distance(e.pos, target.pos) > weapon.range) return
  if (losBlocked(e.pos, target.pos, altOf(e), altOf(target))) return
  // §4.3: a squadron's combat power is aliveCount × per-drone dps
  const dps = weapon.dps * (isSquadron(e) ? (e.aliveCount ?? 1) : 1)
  shots.push({ shooterId: e.id, target, dmg: dps * multiplier(e.kind, targetClass(target.kind)) * DT })
}

/** §4.2: the tail gun — 250 m, only at whoever shot the bomber in the last 3 s;
 * eligibility (lastDamagedBy) is read at snapshot time, before any damage applies. */
function tailGunShot(state: MatchState, shots: Shot[], e: Entity): void {
  const hit = e.lastDamagedBy
  if (!hit || state.tick - hit.tick > TAIL_GUN_TICKS || hit.id >= state.nextEntityId) return
  const shooter = state.entities.get(hit.id)
  if (!shooter || !alive(shooter) || shooter.owner === e.owner) return
  if (distance(e.pos, shooter.pos) > TAIL_GUN_RANGE) return
  if (losBlocked(e.pos, shooter.pos, altOf(e), altOf(shooter))) return
  shots.push({ shooterId: e.id, target: shooter, dmg: AIRFRAME_STATS.stealthBomber.weaponDps * multiplier('stealthBomber', targetClass(shooter.kind)) * DT })
}

/** §4.2 auto-target: (dps × class mult) / targetHP, ties to lowest id */
function bestTarget(state: MatchState, e: Entity, weapon: { dps: number; range: number }, radius: number): Entity | null {
  let best: Entity | null = null
  let bestScore = -Infinity
  // §4.3: score by the squadron's *current* effective output, not the per-drone figure
  const baseDps = weapon.dps * (isSquadron(e) ? (e.aliveCount ?? 1) : 1)
  for (const id of sortedIds(state)) {
    const t = state.entities.get(id)
    if (!t || t.owner === e.owner || !alive(t)) continue
    const mult = multiplier(e.kind, targetClass(t.kind))
    if (mult <= 0) continue // never "engage" something we can't hurt
    if (distance(e.pos, t.pos) > radius) continue
    if (losBlocked(e.pos, t.pos, altOf(e), altOf(t))) continue
    const score = (baseDps * mult) / t.maxHp
    if (score > bestScore || (score === bestScore && (best === null || t.id < best.id))) {
      best = t
      bestScore = score
    }
  }
  return best
}

function nearestArmedEnemy(state: MatchState, e: Entity, radius: number): Entity | null {
  let best: Entity | null = null
  let bestD = radius
  for (const id of sortedIds(state)) {
    const t = state.entities.get(id)
    if (!t || t.owner === e.owner || !alive(t) || !weaponOf(t)) continue
    const d = distance(e.pos, t.pos)
    if (d < bestD) {
      best = t
      bestD = d
    }
  }
  return best
}

function altOf(e: Entity): number {
  return isStructure(e.kind) ? 0 : AIRFRAME_STATS[e.kind as AirframeKind].cruiseAlt
}

// --- movement integrator (§4.1 step 3: heading turn-limited, speed × dt) ----

function moveToPoint(e: Entity, point: Vec2, stats: (typeof AIRFRAME_STATS)[AirframeKind]): void {
  const dx = point.x - e.pos.x
  const dz = point.z - e.pos.z
  const d = Math.sqrt(dx * dx + dz * dz)
  // brake so the unit settles on the point instead of orbiting it
  const brakeDist = (e.speed * e.speed) / (2 * stats.acceleration)
  const desired = d <= brakeDist ? Math.sqrt(2 * stats.acceleration * d) : stats.maxSpeed
  steer(e, dx, dz, desired, stats)
  integrate(e)
}

function steer(e: Entity, dx: number, dz: number, desiredSpeed: number, stats: (typeof AIRFRAME_STATS)[AirframeKind]): void {
  if (dx * dx + dz * dz > 1e-6) {
    const maxTurn = stats.turnRate * DEG2RAD * DT
    e.heading = turnToward(e.heading, Math.atan2(dz, dx), maxTurn)
  }
  const maxDelta = stats.acceleration * DT
  const diff = Math.min(desiredSpeed, stats.maxSpeed) - e.speed
  e.speed += diff > 0 ? Math.min(diff, maxDelta) : Math.max(diff, -maxDelta)
}

function face(e: Entity, point: Vec2, stats: (typeof AIRFRAME_STATS)[AirframeKind]): void {
  brake(e, stats)
  const dx = point.x - e.pos.x
  const dz = point.z - e.pos.z
  if (dx * dx + dz * dz > 1e-6) {
    e.heading = turnToward(e.heading, Math.atan2(dz, dx), stats.turnRate * DEG2RAD * DT)
  }
}

function brake(e: Entity, stats: (typeof AIRFRAME_STATS)[AirframeKind]): void {
  const delta = stats.acceleration * DT
  e.speed = e.speed <= delta ? 0 : e.speed - delta
}

function turnToward(current: number, target: number, maxTurn: number): number {
  let diff = target - current
  while (diff > Math.PI) diff -= 2 * Math.PI
  while (diff < -Math.PI) diff += 2 * Math.PI
  return current + Math.max(-maxTurn, Math.min(diff, maxTurn))
}

function integrate(e: Entity): void {
  if (e.speed <= 0) {
    e.speed = 0
    return
  }
  const nx = e.pos.x + Math.cos(e.heading) * e.speed * DT
  const nz = e.pos.z + Math.sin(e.heading) * e.speed * DT
  e.pos = { x: nx, z: nz }
  clampToBorders(e)
}

/** §7.1/§7.6: hard border — positions clamp, heading flips to the inward cardinal */
function clampToBorders(e: Entity): void {
  const b = MAP_BOUNDS
  const x = Math.min(Math.max(e.pos.x, b.minX), b.maxX)
  const z = Math.min(Math.max(e.pos.z, b.minZ), b.maxZ)
  if (x !== e.pos.x) e.heading = e.pos.x > b.maxX ? Math.PI : 0
  if (z !== e.pos.z) e.heading = e.pos.z > b.maxZ ? -Math.PI / 2 : Math.PI / 2
  e.pos = { x, z }
}

// --- win conditions (§10.1) --------------------------------------------------

/**
 * Primary: enemy airfield down = immediate loss. Fallback: annihilation
 * (annihilationTicks reaching the window). Same-tick double loss = draw.
 */
function checkWinner(state: MatchState): void {
  if (state.winner !== null) return
  const standing = [false, false] as [boolean, boolean]
  for (const e of state.entities.values()) {
    if (e.kind === 'airfield') standing[e.owner] = true
  }
  let out0 = !standing[0]
  let out1 = !standing[1]
  // the fallback is only meaningful while both airfields still stand (precedence)
  if (!out0 && !out1) {
    out0 = tickAnnihilation(state, 0)
    out1 = tickAnnihilation(state, 1)
  }
  if (out0 && out1) state.winner = 'draw'
  else if (out0) state.winner = 1
  else if (out1) state.winner = 0
}

// --- serialization (§11.4 lite): canonical JSON for determinism/replay tests --

export function serializeState(state: MatchState): string {
  const entities = [...state.entities.values()].sort((a, b) => a.id - b.id)
  return JSON.stringify({
    tick: state.tick,
    seed: state.seed,
    players: state.players,
    zones: state.zones,
    nextEntityId: state.nextEntityId,
    winner: state.winner,
    entities,
  })
}

export function deserializeState(serialized: string): MatchState {
  const raw = JSON.parse(serialized) as Omit<MatchState, 'entities'> & { entities: Entity[] }
  return { ...raw, entities: new Map(raw.entities.map(e => [e.id, e])) }
}

// Re-exports so the R3F layer only ever imports from './sim' (+ types)
export { isSquadron, isStructure, spawnEntity } from './units'
export type { EntityKind }
