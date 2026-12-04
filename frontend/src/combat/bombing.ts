// §4.5 bombing strike-run: bomb entities (spawn at release 300 m from the
// target, 60 u/s along the run heading, 160 m blast) and the bomber's
// STRIKE_INGRESS/STRIKE_EGRESS order state machine. §4.1 step 7 runs the bombs
// after the fire phase (§4.6 note: a blast may kill a unit that already fired).
import { DEG2RAD, type AirframeStatsLike, brake, integrate, turnToward } from './motion'
import { isDetected, visibilityOf } from './detection'
import { bombDamage, targetClass } from './effectiveness'
import { alive, applyDamage, popOrderEntry, pruneDead } from './units'
import { DT, distance } from './world'
import type { Bomb, Entity, MatchState, Vec2 } from './types'

export const BOMB_SPEED = 60 // §4.5: bomb velocity = bomber heading × 60 u/s
export const RELEASE_DIST = 300 // §4.5: release point along the ingress line
export const STRIKE_DIVE_DIST = 1200 // §4.5 shallow-dive marker (cosmetic only)
/** Egress length: the run continues 1200 m along the release heading past the
 * target, then reverts to the next order (§4.5 leaves egress unbounded; this
 * mirrors the dive marker to keep the run bounded and readable). */
export const EGRESS_DIST = 1200
export const BOMB_COOLDOWN_TICKS = 100 // §4.5: min 10 s between releases, per bomber
export const BOMB_BLAST_RADIUS = 160 // §4.5
export const BOMB_EXPOSE_TICKS = 150 // §4.5/§5.2: firing exposes the bomber 15 s

/** §8.5: the run aborts to egress if its structure target dies en route. */
function targetGone(state: MatchState, order: { kind: string; targetId?: number }): boolean {
  return order.targetId != null && !state.entities.has(order.targetId)
}

/** §4.5/§8.5 strike-run step for a bomber whose queue head is a strikeRun. */
export function strikeRunStep(state: MatchState, e: Entity, stats: AirframeStatsLike): void {
  const head = e.orderQueue[0]
  const order = head?.order
  if (!order || order.kind !== 'strikeRun') return
  if (e.strikeImpact === undefined) {
    const impact = order.point ?? resolveTarget(state, order.targetId)
    e.strikeImpact = impact ? { x: impact.x, z: impact.z } : { x: e.pos.x, z: e.pos.z }
    e.orderState = 'STRIKE_INGRESS'
  }
  const impact = e.strikeImpact

  if (e.orderState === 'STRIKE_EGRESS') {
    if (distance(e.pos, impact) >= EGRESS_DIST) {
      popOrderEntry(e) // §4.5: revert to (or execute) the next order
      return
    }
    // continue along the run heading: no steering, cruise ahead
    e.speed = Math.min(e.speed + stats.acceleration * DT, stats.maxSpeed)
    integrate(e)
    return
  }

  if (targetGone(state, order)) {
    e.orderState = 'STRIKE_EGRESS' // §8.5: abort to egress, run heading preserved
    return
  }

  const d = distance(e.pos, impact)
  if (d <= RELEASE_DIST) {
    // §4.5 cooldown floor: hold the release point until 10 s have passed since
    // the previous release (prevents bomb-pongs from one aircraft)
    const cooling = e.lastBombTick !== undefined && state.tick - e.lastBombTick < BOMB_COOLDOWN_TICKS
    if (cooling) {
      brake(e, stats)
      return
    }
    releaseBomb(state, e, e.strikeImpact)
    e.orderState = 'STRIKE_EGRESS'
    return
  }

  // §4.5 ingress: steer at the target past the 1200 m dive marker (cosmetic alt)
  steerAt(e, impact, stats)
}

function resolveTarget(state: MatchState, targetId: number | undefined): Vec2 | null {
  const t = targetId != null ? state.entities.get(targetId) : undefined
  return t ? t.pos : null
}

function steerAt(e: Entity, point: Vec2, stats: AirframeStatsLike): void {
  const dx = point.x - e.pos.x
  const dz = point.z - e.pos.z
  if (dx * dx + dz * dz > 1e-6) {
    e.heading = turnToward(e.heading, Math.atan2(dz, dx), stats.turnRate * DEG2RAD * DT)
  }
  const diff = stats.maxSpeed - e.speed
  e.speed += diff > 0 ? Math.min(diff, stats.acceleration * DT) : Math.max(diff, -stats.acceleration * DT)
  integrate(e)
}

/** §4.5 release step: bomb entity at the bomber's position, aimed at the
 * impact; the bomber is exposed 15 s at 0.6 signature starting this tick. */
export function releaseBomb(state: MatchState, bomber: Entity, impact: Vec2): Bomb {
  const dx = impact.x - bomber.pos.x
  const dz = impact.z - bomber.pos.z
  const bomb: Bomb = {
    owner: bomber.owner,
    pos: { x: bomber.pos.x, z: bomber.pos.z },
    heading: Math.atan2(dz, dx),
    impact: { x: impact.x, z: impact.z },
    bomberId: bomber.id,
    visibleTo: [
      bomber.owner === 0 || visibilityOf(bomber, 0, state.tick) === 'VISIBLE',
      bomber.owner === 1 || visibilityOf(bomber, 1, state.tick) === 'VISIBLE',
    ],
  }
  state.bombs.push(bomb)
  bomber.lastBombTick = state.tick
  bomber.exposedUntilTick = state.tick + BOMB_EXPOSE_TICKS
  return bomb
}

/** §4.1 step 7: fly the bombs, detonate on arrival, apply the blast (§4.5). */
export function tickBombs(state: MatchState): void {
  if (state.bombs.length === 0) return
  const flown: Bomb[] = []
  for (const bomb of state.bombs) {
    updateBombVisibility(state, bomb)
    bomb.pos = {
      x: bomb.pos.x + Math.cos(bomb.heading) * BOMB_SPEED * DT,
      z: bomb.pos.z + Math.sin(bomb.heading) * BOMB_SPEED * DT,
    }
    if (distance(bomb.pos, bomb.impact) <= BOMB_SPEED * DT) detonate(state, bomb)
    else flown.push(bomb)
  }
  state.bombs = flown
}

/** A bomb stays visible to a player while its launcher is being tracked; once
 * the bomber leaves live detection the stamp freezes at its last state (§5.6
 * applies to entities — the bomb inherits its launcher's visibility). */
function updateBombVisibility(state: MatchState, bomb: Bomb): void {
  const bomber = state.entities.get(bomb.bomberId)
  if (bomber && alive(bomber)) {
    bomb.visibleTo = [
      bomber.owner === 0 || isDetected(bomber, 0, state.tick),
      bomber.owner === 1 || isDetected(bomber, 1, state.tick),
    ]
  }
}

/** §4.5: blast on arrival — every live entity within 160 m of the impact takes
 * bomb damage from the §3 matrix row. Friendly fire is applied. */
function detonate(state: MatchState, bomb: Bomb): void {
  for (const id of [...state.entities.keys()].sort((a, b) => a - b)) {
    const t = state.entities.get(id)
    if (!t || !alive(t)) continue
    if (distance(t.pos, bomb.impact) > BOMB_BLAST_RADIUS) continue
    applyDamage(state, t, bombDamage(targetClass(t.kind)), bomb.owner)
  }
  pruneDead(state) // §4.1 step 7: deaths resolve right after the bombs
}
