// Movement integrator primitives (§4.1 step 3): turn-rate-limited heading, speed
// × dt integration, border clamp. Shared by sim.ts (orders) and bombing.ts (egress).
import { AIRFRAME_STATS, type AirframeKind } from './airframes'
import { DT, MAP_BOUNDS } from './world'
import type { Entity, Vec2 } from './types'

export const DEG2RAD = Math.PI / 180
/** "close enough to the ordered point" */
export const ARRIVE_EPS = 10

export type AirframeStatsLike = (typeof AIRFRAME_STATS)[AirframeKind]

export function moveToPoint(e: Entity, point: Vec2, stats: AirframeStatsLike): void {
  const dx = point.x - e.pos.x
  const dz = point.z - e.pos.z
  const d = Math.sqrt(dx * dx + dz * dz)
  // brake so the unit settles on the point instead of orbiting it
  const brakeDist = (e.speed * e.speed) / (2 * stats.acceleration)
  const desired = d <= brakeDist ? Math.sqrt(2 * stats.acceleration * d) : stats.maxSpeed
  steer(e, dx, dz, desired, stats)
  integrate(e)
}

export function steer(e: Entity, dx: number, dz: number, desiredSpeed: number, stats: AirframeStatsLike): void {
  if (dx * dx + dz * dz > 1e-6) {
    const maxTurn = stats.turnRate * DEG2RAD * DT
    e.heading = turnToward(e.heading, Math.atan2(dz, dx), maxTurn)
  }
  const maxDelta = stats.acceleration * DT
  const diff = Math.min(desiredSpeed, stats.maxSpeed) - e.speed
  e.speed += diff > 0 ? Math.min(diff, maxDelta) : Math.max(diff, -maxDelta)
}

export function face(e: Entity, point: Vec2, stats: AirframeStatsLike): void {
  brake(e, stats)
  const dx = point.x - e.pos.x
  const dz = point.z - e.pos.z
  if (dx * dx + dz * dz > 1e-6) {
    e.heading = turnToward(e.heading, Math.atan2(dz, dx), stats.turnRate * DEG2RAD * DT)
  }
}

export function brake(e: Entity, stats: AirframeStatsLike): void {
  const delta = stats.acceleration * DT
  e.speed = e.speed <= delta ? 0 : e.speed - delta
}

export function turnToward(current: number, target: number, maxTurn: number): number {
  let diff = target - current
  while (diff > Math.PI) diff -= 2 * Math.PI
  while (diff < -Math.PI) diff += 2 * Math.PI
  return current + Math.max(-maxTurn, Math.min(diff, maxTurn))
}

export function integrate(e: Entity): void {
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
export function clampToBorders(e: Entity): void {
  const b = MAP_BOUNDS
  const x = Math.min(Math.max(e.pos.x, b.minX), b.maxX)
  const z = Math.min(Math.max(e.pos.z, b.minZ), b.maxZ)
  if (x !== e.pos.x) e.heading = e.pos.x > b.maxX ? Math.PI : 0
  if (z !== e.pos.z) e.heading = e.pos.z > b.maxZ ? -Math.PI / 2 : Math.PI / 2
  e.pos = { x, z }
}
