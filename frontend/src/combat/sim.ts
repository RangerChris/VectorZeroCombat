import { AIRFRAME_STATS, type AirframeKind } from './airframes'
import { aiCommands } from './ai'
import { strikeRunStep, tickBombs } from './bombing'
import { applyCommand } from './commands'
import { isAaSuppressed, isDetected, updateDetection } from './detection'
import { multiplier, targetClass } from './effectiveness'
import { tickAnnihilation, tickEconomy, tickZones } from './economy'
import { ARRIVE_EPS, brake, face, integrate, moveToPoint, steer } from './motion'
import { alive, altitudeOf, applyDamage, isDocked, isSquadron, isStructure, popOrderEntry, pruneDead, spawnEntity, weaponOf } from './units'
import { AA_POS, AIRFIELD_POS, DT, ZONES, distance, losBlocked } from './world'
import type { AiDifficulty, Command, Entity, EntityKind, MatchState } from './types'

const IDLE_TRIGGER = 1.2 // §8.3: idle auto-defense trigger = 1.2 × weapon range
const ENGAGE_DROP = 1.5 // engagement kept while a target stays within 1.5 × range
const ENGAGE_DROP_TICKS = 30 // ...and only dropped after it has been gone for 3 s
const IDLE_LEASH = 200 // §8.3: idle engagements never pursue past their hold spot
const AUTO_EVADE = 600 // §4.2: unarmed types flee armed enemies inside this
const TAIL_GUN_RANGE = 250 // §4.2: bomber tail gun
const TAIL_GUN_TICKS = 30 // ...only at enemies that hit it within the last 3 s
const RETREAT_PAD_R = 250 // §8.7: dock inside the airfield pad radius

/**
 * @param seed — u32×4 per §11.1. The sim consumes no randomness (AI tie-breaks
 * resolve by enum index, §9.3/§11.1); the seed is carried for snapshot fidelity.
 * @param opts.difficulty — §9.5 knob for the player-1 strategic AI (default medium)
 */
export function createMatch(seed: [number, number, number, number], opts?: { difficulty?: AiDifficulty }): MatchState {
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
    bombs: [],
    wrecks: [],
    shots: [],
    ai: { difficulty: opts?.difficulty ?? 'medium', memory: { strikeFailures: {} } },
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

/** §4.1 fixed tick order: input → economy → orders/movement → detection →
 * damage → bombs → zones → win check (§4.1 steps 1–9) */
export function step(state: MatchState, commands: Command[]): MatchState {
  state.events = []
  state.shots = [] // cosmetic fx channel is per-tick, never accumulates
  // §9.4: the AI decides over the PRE-tick view and never sees player input
  const ai = aiCommands(state)
  for (const cmd of commands) applyCommand(state, cmd)
  for (const cmd of ai) applyCommand(state, cmd, 'AUTO') // §8.8: AI-issued = AUTO

  // §4.1 step 2: income, build queues, completions
  tickEconomy(state)

  // §11.1: entity update order = ascending immutable id
  const ids = sortedIds(state)

  for (const id of ids) {
    const e = state.entities.get(id)
    if (e && alive(e)) updateEntity(state, e)
  }

  // §4.1 step 4: detection before the fire phase, so §4.2's "among detected
  // enemies" and §5's gates read this tick's fresh graph
  updateDetection(state)

  firePhase(state, ids)

  // §4.1 step 7: bombs detonate after the fire phase (§4.6 note)
  tickBombs(state)

  tickZones(state)
  state.wrecks = state.wrecks.filter(w => w.untilTick > state.tick) // §5.6 expiry
  checkWinner(state)
  for (const id of ids) {
    const e = state.entities.get(id)
    if (e) e.targetId = undefined // transient per tick; serialized for replay stability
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
    // §4.2: AA batteries always auto-target; §5.4: a jammed battery fires nothing
    const weapon = weaponOf(e)
    e.targetId = weapon && !isAaSuppressed(state, e) ? bestTarget(state, e, weapon, weapon.range)?.id : undefined
    return
  }

  // §6.2/§8.7: docked at the pad — build dock until the delay expires (then a
  // rally fly-out), or a §8.7 retreat dock until a new order ends it
  if (e.retreatDocked) {
    e.orderState = 'DOCKED'
    e.speed = 0
    return
  }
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

  // §4.5/§8.5: the strike-run owns the bomber while its entry is the head
  if (order?.kind === 'strikeRun') {
    strikeRunStep(state, e, stats)
    return
  }

  // §8.7 retreat: fly the own pad, dock, remain until a new order
  if (order?.kind === 'retreat') {
    e.orderState = 'RETREATING'
    moveToPoint(e, AIRFIELD_POS[e.owner], stats)
    if (distance(e.pos, AIRFIELD_POS[e.owner]) <= RETREAT_PAD_R) {
      e.retreatDocked = true
      popOrderEntry(e)
      e.orderState = 'DOCKED'
    }
    return
  }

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
    // manual attack overrides auto-target while the target is live AND
    // detected; if the ordered target drops out of detection, fall back to
    // auto until re-acquired (§4.2 targeting)
    if (order?.kind === 'attack') {
      const t = state.entities.get(order.targetId)
      if (t && alive(t)) {
        if (isDetected(t, e.owner, state.tick)) engage = t
      } else popOrderEntry(e) // §8.3 target dead → pop; the next entry resumes its retained state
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

interface PendingShot {
  shooterId: number
  target: Entity
  dmg: number
}

/** §4.1 cosmetic fx: the tracer blob for one real shot. Intel-honest like the
 * bombs (§11.2): a viewer sees the tracer only if it sees the SHOOTER. */
function weaponFx(state: MatchState, shooter: Entity, target: Entity): void {
  state.shots.push({
    from: { x: shooter.pos.x, z: shooter.pos.z },
    to: { x: target.pos.x, z: target.pos.z },
    attackerKind: shooter.kind,
    targetKind: target.kind,
    owner: shooter.owner,
    visibleTo: [
      shooter.owner === 0 || isDetected(shooter, 0, state.tick),
      shooter.owner === 1 || isDetected(shooter, 1, state.tick),
    ],
  })
}

/**
 * §4.6 fire-phase resolution: snapshot → compute shots in ascending shooter id
 * against the snapshot → apply all damage after every shot is computed,
 * accumulated in the same ascending-id order (deterministic float rounding) →
 * deaths resolve at phase end (pruneDead).
 */
function firePhase(state: MatchState, ids: number[]): void {
  const pending: PendingShot[] = []
  for (const id of ids) {
    const e = state.entities.get(id)
    if (!e || !alive(e)) continue // snapshot-valid shooters only (§4.6 step 2)
    const target = e.targetId != null ? state.entities.get(e.targetId) : undefined
    registerShot(state, pending, e, target, weaponOf(e))
    if (e.kind === 'stealthBomber') tailGunShot(state, pending, e)
  }
  // §4.6 step 3: accumulate in ascending shooter-id order — shots were
  // registered ascending, so the array order IS the accumulation order.
  for (const shot of pending) applyDamage(state, shot.target, shot.dmg, shot.shooterId)
  pruneDead(state) // §4.6 step 4: deaths resolve at phase end
}

/** §4.2 targeting gate against the (pre-phase) snapshot: detected, in range,
 * unblocked LOS, and structures never fire at docked airframes (§2.2). */
function registerShot(state: MatchState, shots: PendingShot[], e: Entity, target: Entity | undefined, weapon: { dps: number; range: number } | null): void {
  if (!weapon || !target || !alive(target) || target.owner === e.owner) return
  if (!isDetected(target, e.owner, state.tick)) return // §4.2: among detected enemies
  if (isStructure(e.kind) && isDocked(target, state.tick)) return // §2.2 AA: non-docked only
  if (distance(e.pos, target.pos) > weapon.range) return
  if (losBlocked(e.pos, target.pos, altitudeOf(e), altitudeOf(target))) return
  weaponFx(state, e, target)
  // §4.3: a squadron's combat power is aliveCount × per-drone dps
  const dps = weapon.dps * (isSquadron(e) ? (e.aliveCount ?? 1) : 1)
  shots.push({ shooterId: e.id, target, dmg: dps * multiplier(e.kind, targetClass(target.kind)) * DT })
}

/** §4.2: the tail gun — 250 m, only at whoever shot the bomber in the last 3 s;
 * eligibility (lastDamagedBy) is read at snapshot time, before any damage applies. */
function tailGunShot(state: MatchState, shots: PendingShot[], e: Entity): void {
  const hit = e.lastDamagedBy
  if (!hit || state.tick - hit.tick > TAIL_GUN_TICKS || hit.id >= state.nextEntityId) return
  const shooter = state.entities.get(hit.id)
  if (!shooter || !alive(shooter) || shooter.owner === e.owner) return
  if (distance(e.pos, shooter.pos) > TAIL_GUN_RANGE) return
  if (losBlocked(e.pos, shooter.pos, altitudeOf(e), altitudeOf(shooter))) return
  weaponFx(state, e, shooter)
  shots.push({ shooterId: e.id, target: shooter, dmg: AIRFRAME_STATS.stealthBomber.weaponDps * multiplier('stealthBomber', targetClass(shooter.kind)) * DT })
}

/** §4.2 auto-target: among DETECTED enemies, (dps × class mult) / targetHP,
 * ties to lowest id. Structures additionally ignore docked airframes (§2.2). */
function bestTarget(state: MatchState, e: Entity, weapon: { dps: number; range: number }, radius: number): Entity | null {
  let best: Entity | null = null
  let bestScore = -Infinity
  // §4.3: score by the squadron's *current* effective output, not the per-drone figure
  const baseDps = weapon.dps * (isSquadron(e) ? (e.aliveCount ?? 1) : 1)
  for (const id of sortedIds(state)) {
    const t = state.entities.get(id)
    if (!t || t.owner === e.owner || !alive(t)) continue
    if (!isDetected(t, e.owner, state.tick)) continue // §4.2: detected enemies only
    if (isStructure(e.kind) && isDocked(t, state.tick)) continue
    const mult = multiplier(e.kind, targetClass(t.kind))
    if (mult <= 0) continue // never "engage" something we can't hurt
    if (distance(e.pos, t.pos) > radius) continue
    if (losBlocked(e.pos, t.pos, altitudeOf(e), altitudeOf(t))) continue
    const score = (baseDps * mult) / t.maxHp
    if (score > bestScore || (score === bestScore && (best === null || t.id < best.id))) {
      best = t
      bestScore = score
    }
  }
  return best
}

/** §4.2 (phase-1 form): only a DETECTED armed enemy triggers the evasion */
function nearestArmedEnemy(state: MatchState, e: Entity, radius: number): Entity | null {
  let best: Entity | null = null
  let bestD = radius
  for (const id of sortedIds(state)) {
    const t = state.entities.get(id)
    if (!t || t.owner === e.owner || !alive(t) || !weaponOf(t)) continue
    if (!isDetected(t, e.owner, state.tick)) continue
    const d = distance(e.pos, t.pos)
    if (d < bestD) {
      best = t
      bestD = d
    }
  }
  return best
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
    ai: state.ai,
    zones: state.zones,
    nextEntityId: state.nextEntityId,
    winner: state.winner,
    bombs: state.bombs,
    wrecks: state.wrecks,
    entities,
    // state.shots deliberately omitted: cosmetic fx never enters the replay hash (§11.4)
  })
}

export function deserializeState(serialized: string): MatchState {
  const raw = JSON.parse(serialized) as Omit<MatchState, 'entities'> & { entities: Entity[] }
  return { ...raw, entities: new Map(raw.entities.map(e => [e.id, e])), shots: [] } // fx channel starts empty
}

// Re-exports so the R3F layer only ever imports from './sim' (+ types)
export { isSquadron, isStructure, spawnEntity } from './units'
export type { EntityKind }
