// §6 economy, §7.4 zone capture, §6.2 build queue & spawning.
import { AIRFRAME_STATS, type AirframeKind } from './airframes'
import {
  AIRFIELD_POS,
  DT,
  STRUCTURE_SLOTS,
  STRUCTURE_STATS,
  ZONES,
  aaSlot,
  distance,
} from './world'
import { enqueueOrder, isStructure, spawnEntity } from './units'
import type { BuildKind, MatchState, PlayerId, ZoneId, Vec2 } from './types'
import type { ZoneSpec } from './world'

export const TRICKLE = 12 // §6.1 credits/s, always on
/** §7.4: 5 contiguous hold-seconds at 10 Hz */
export const CAPTURE_TICKS = 50
/** §10.2: capture stays disabled during the 45 s build-up phase */
export const CAPTURE_START_TICK = 450
/** §6.2: completed airframes dock 3 s before flying out */
export const DOCK_TICKS = 30
/** §2.2: build queue speed ×1.25 while a supply depot stands */
export const DEPOT_BUILD_MULT = 1.25
/** §2.2 (RULING, QA phase 3): max 2 standing AA batteries per base, counting
 * the pre-built starter — the starter's slot sits inside the budget. */
export const MAX_AA_STANDING = 2
/** §6.2: fly-out rally point, 250 m in front of the airfield */
export const RALLY_DISTANCE = 250
/** §10.1: cheapest buildable — derived from the roster (min airframe cost) */
export const CHEAPEST_BUILD = Math.min(...Object.values(AIRFRAME_STATS).map(s => s.cost))
/** §10.1: 30 contiguous sim-seconds (300 ticks) of annihilation state */
export const ANNIHILATION_TICKS = 300

/** Build time converted to integer ticks (exact progress, §11.1) */
function buildTicks(kind: BuildKind): number {
  return isStructure(kind)
    ? STRUCTURE_STATS[kind].buildSeconds * 10
    : AIRFRAME_STATS[kind as AirframeKind].buildSeconds * 10
}

/** §7.5: structures occupy fixed slots; caps: AA 2 standing (incl. starter, §2.2
 * RULING QA phase 3), radar 1, depot 1.
 * D-P2-1 (§6.2 model): the cap counts standing + in-queue items so it rejects at
 * enqueue and a queue can never overflow the standing budget. */
function structureCapReached(state: MatchState, owner: PlayerId, kind: BuildKind): boolean {
  const standing = [...state.entities.values()].filter(e => e.owner === owner && e.kind === kind && e.hp > 0).length
  const queued = state.players[owner].buildQueue.filter(q => q.kind === kind).length
  const limit = kind === 'aaBattery' ? MAX_AA_STANDING : 1 // radar / depot: max 1; rebuildable after destruction
  return standing + queued >= limit
}

/** Not purchasable by anyone — runtime belt to match the BuildKind type */
const NON_BUILDABLE: ReadonlySet<string> = new Set(['airfield'])

/** §8.1 build: pay up front, reject-at-enqueue on insufficient credits or structure caps */
export function enqueueBuild(state: MatchState, playerId: PlayerId, kind: BuildKind): boolean {
  if (NON_BUILDABLE.has(kind)) return false
  if (isStructure(kind) && structureCapReached(state, playerId, kind)) return false
  const cost = isStructure(kind) ? STRUCTURE_STATS[kind].cost : AIRFRAME_STATS[kind].cost
  const player = state.players[playerId]
  if (player.credits < cost) return false
  player.credits -= cost
  player.buildQueue.push({ kind, remainingTicks: buildTicks(kind) })
  return true
}

function hasDepot(state: MatchState, owner: PlayerId): boolean {
  return [...state.entities.values()].some(e => e.owner === owner && e.kind === 'supplyDepot' && e.hp > 0)
}

/** §4.1 step 2 — economy: accrue income, advance queues, spawn completions */
export function tickEconomy(state: MatchState): void {
  state.players.forEach((player, i) => {
    const owner = i as PlayerId
    let rate = TRICKLE
    // §7.4 garrison-to-earn: income needs the owner's OWN hold (previous tick's
    // tickZones, per the documented one-tick lag); contested both-hold earns nobody
    for (const z of state.zones) if (z.owner === owner && z.holds[owner] && !z.contested) rate += zoneIncome(z.id)
    player.credits += rate * DT

    const queue = player.buildQueue
    if (queue.length === 0) return
    queue[0].remainingTicks -= hasDepot(state, owner) ? DEPOT_BUILD_MULT : 1
    if (queue[0].remainingTicks <= 0) {
      const [done] = queue.splice(0, 1)
      spawnCompleted(state, owner, done.kind)
    }
  })
}

function zoneIncome(id: ZoneId): number {
  return ZONES.find(z => z.id === id)!.income
}

/** §8.6 HUD: the player's current credits/s — mirrors tickEconomy's accrual
 * (trickle + income of zones the player owns and holds, un-contested) */
export function incomeRate(state: MatchState, player: PlayerId): number {
  let rate = TRICKLE
  for (const z of state.zones) if (z.owner === player && z.holds[player] && !z.contested) rate += zoneIncome(z.id)
  return rate
}

function rallyPoint(owner: PlayerId): Vec2 {
  const pad = AIRFIELD_POS[owner]
  return { x: pad.x, z: pad.z + (owner === 0 ? RALLY_DISTANCE : -RALLY_DISTANCE) }
}

/** Completions: structures at their fixed slot; airframes dock at the pad (§6.2) */
function spawnCompleted(state: MatchState, owner: PlayerId, kind: BuildKind): void {
  if (isStructure(kind)) {
    // the starting battery occupies AA slot 0; further batteries line up east/west
    const pos = kind === 'aaBattery'
      ? aaSlot(owner, [...state.entities.values()].filter(e => e.owner === owner && e.kind === 'aaBattery').length)
      : STRUCTURE_SLOTS[kind][owner]
    spawnEntity(state, { owner, kind, pos })
    return
  }
  const built = spawnEntity(state, { owner, kind, pos: { ...AIRFIELD_POS[owner] } })
  built.dockedUntilTick = state.tick + DOCK_TICKS
  // fly out; the player's later orders supersede (§8.8 front-insertion)
  enqueueOrder(built, { kind: 'move', point: rallyPoint(owner) }, 'AUTO')
}

/** Presence test (§7.4): ≥1 alive, airborne, non-docked, non-ghost unit inside
 * the zone. Ghosts are a per-player *view* concept (visibility filtering in
 * detection.ts): a player's own units are never ghosts for that player, so the
 * conservative reading — ghosts cannot hold zones — is true by construction
 * here: only real, airborne, non-docked entities can satisfy the test. */
function holder(state: MatchState, owner: PlayerId, spec: ZoneSpec): boolean {
  for (const e of state.entities.values()) {
    if (e.owner !== owner || isStructure(e.kind)) continue
    if (e.dockedUntilTick !== undefined && e.dockedUntilTick > state.tick) continue
    if (e.retreatDocked) continue
    if (distance(e.pos, spec) <= spec.r) return true
  }
  return false
}

/** §4.1 step 8 — zones: hold flags, contested detection, per-side capture timers, ownership (§7.4) */
export function tickZones(state: MatchState): void {
  if (state.tick < CAPTURE_START_TICK) return
  state.zones.forEach((zone, i) => {
    const spec = ZONES[i]
    const holdA = holder(state, 0, spec)
    const holdB = holder(state, 1, spec)
    zone.holds = [holdA, holdB] // garrison-to-earn (§7.4): economy reads these next step
    if (holdA && holdB) {
      // genuine both-hold ⇒ CONTESTED (§7.4 last ruling): nobody earns,
      // BOTH side timers scrub to zero
      zone.contested = true
      zone.captureTicks = [0, 0]
      return
    }
    // empty / un-held: an income-gating contested flag is kept (§7.4's allowed
    // implementation shape) but timers must NOT scrub on these ticks — banked
    // progress survives an owner simply walking away
    zone.contested = !holdA && !holdB
    if (!holdA && !holdB) return // owner unchanged, timers frozen, nobody accrues
    // per-side timers (§7.4 QA phase-3 ruling): a holder swap never inherits the
    // previous holder's progress; a side resumes only its own accumulated value
    const side = holdA ? 0 : 1
    if (zone.owner === side) return // owner already holds: nothing to capture
    zone.captureTicks[side] += 1
    if (zone.captureTicks[side] >= CAPTURE_TICKS) {
      state.events.push({ type: 'zoneCaptured', tick: state.tick, zone: zone.id, owner: side })
      zone.owner = side
      zone.captureTicks[side] = 0 // the window is consumed
    }
  })
}

/** §10.1 fallback check for one player; true = annihilated (30 contiguous s) */
export function tickAnnihilation(state: MatchState, player: PlayerId): boolean {
  const p = state.players[player]
  // §10.1 (QA phase-2 amendment): zero alive-or-docked airframes AND an empty
  // build queue — no credits condition. Any break resets the counter.
  const hasAirframe = [...state.entities.values()].some(e => e.owner === player && !isStructure(e.kind))
  const doomed = !hasAirframe && p.buildQueue.length === 0
  p.annihilationTicks = doomed ? p.annihilationTicks + 1 : 0
  return p.annihilationTicks >= ANNIHILATION_TICKS
}
