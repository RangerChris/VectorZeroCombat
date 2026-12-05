// §5 detection & fog-of-war: the per-tick detection graph, §5.4 jamming, §5.7
// AWACS aura, §5.6 ghost bookkeeping and the §11.2 per-player filtered view.
// Pure: rendering and the phase-4 AI read only visibleStateFor for the enemy side.
import { AIRFRAME_STATS, type AirframeKind } from './airframes'
import { alive, altitudeOf, isSquadron, isStructure } from './units'
import { CLOUDS, STRUCTURE_STATS, distance, losBlocked } from './world'
import type { DetectedInfo, Entity, MatchState, PlayerId, Vec2, ViewEntity, WreckView } from './types'

export const STEALTH_BASE_SIG = 0.3
export const STEALTH_EXPOSED_SIG = 0.6
/** §5.5 cloud multipliers */
export const CLOUD_TARGET_MOD = 0.5
export const CLOUD_DETECTOR_MOD = 0.75
/** §5.4 jam circle radius; radar degradation factor (sight never degrades) */
export const JAM_RADIUS = 1400
export const JAM_RADAR_MULT = 0.5
export const AWACS_AURA_RADIUS = 1500
export const AWACS_AURA_RADAR = 500
/** §5.6: detection stays live 5 s (50 ticks) past the last sighting */
export const DETECTION_HYST_TICKS = 50

export type Visibility = 'VISIBLE' | 'GHOST' | 'HIDDEN'

/** §5.4: true if pos sits inside any alive jammer circle of jamOwner's side */
export function inJamCircle(state: MatchState, pos: Vec2, jamOwner: PlayerId): boolean {
  for (const e of state.entities.values()) {
    if (e.kind !== 'ewJammer' || e.owner !== jamOwner || !alive(e)) continue
    if (distance(e.pos, pos) <= JAM_RADIUS) return true
  }
  return false
}

const rival = (p: PlayerId): PlayerId => (p === 0 ? 1 : 0)

/** §5.4 AA suppression: battery center inside ≥ 1 enemy jam circle ⇒ battery OFF */
export function isAaSuppressed(state: MatchState, battery: Entity): boolean {
  return inJamCircle(state, battery.pos, rival(battery.owner))
}

function sightRange(e: Entity): number {
  return isStructure(e.kind) ? STRUCTURE_STATS[e.kind].sight : AIRFRAME_STATS[e.kind as AirframeKind].sight
}

function radarRange(e: Entity): number {
  return isStructure(e.kind) ? STRUCTURE_STATS[e.kind].radar : AIRFRAME_STATS[e.kind as AirframeKind].radar
}

/** §5.7: the best (single) friendly AWACS within 1500 grants radar + 500; no stacking */
function auraBonus(state: MatchState, owner: PlayerId, pos: Vec2): number {
  for (const e of state.entities.values()) {
    if (e.kind === 'awacs' && e.owner === owner && alive(e) && distance(e.pos, pos) <= AWACS_AURA_RADIUS) {
      return AWACS_AURA_RADAR
    }
  }
  return 0
}

/** §5.2/§5.4: detector radar with jam halving (AWACS hardened) and aura folded in */
function detectorRadar(state: MatchState, detector: Entity): number {
  const jammed = inJamCircle(state, detector.pos, rival(detector.owner))
  const hardened = detector.kind === 'awacs'
  const base = radarRange(detector) + auraBonus(state, detector.owner, detector.pos)
  return jammed && !hardened ? base * JAM_RADAR_MULT : base
}

function inCloud(pos: Vec2): boolean {
  return CLOUDS.some(c => distance(pos, c) <= c.r)
}

/** §5.2 §5.3: target signature multiplier (does not stack with clouds) */
export function signatureMod(target: Entity, tick: number): number {
  if (isSquadron(target)) return 0.5 + 0.5 * ((target.aliveCount ?? 12) / 12)
  if (target.kind === 'stealthBomber') {
    const exposed = target.exposedUntilTick !== undefined && tick < target.exposedUntilTick
    return exposed ? STEALTH_EXPOSED_SIG : STEALTH_BASE_SIG
  }
  return 1
}

function refresh(target: Entity, watcher: PlayerId, tick: number): void {
  target.detectedBy ??= {}
  const info: DetectedInfo = {
    untilTick: tick + DETECTION_HYST_TICKS,
    lastSeen: { pos: { ...target.pos }, heading: target.heading, aliveCount: target.aliveCount ?? 1 },
    lastSeenTick: tick,
  }
  target.detectedBy[watcher] = info
}

/** §5.2 effective range of one detector–target pair (base × clouds × signature) */
export function detectRange(state: MatchState, detector: Entity, target: Entity, tick: number): number {
  const base = Math.max(sightRange(detector), detectorRadar(state, detector))
  return base * signatureMod(target, tick) * (inCloud(target.pos) ? CLOUD_TARGET_MOD : 1) * (inCloud(detector.pos) ? CLOUD_DETECTOR_MOD : 1)
}

/** §4.1 step 4: recompute the detection graph for both players */
export function updateDetection(state: MatchState): void {
  const tick = state.tick
  const targets = [...state.entities.values()]
  for (const watcher of [0, 1] as const) {
    const detectors: { entity: Entity; alt: number }[] = []
    for (const e of state.entities.values()) {
      if (e.owner !== watcher || !alive(e)) continue
      detectors.push({ entity: e, alt: altitudeOf(e) })
    }
    for (const target of targets) {
      if (target.owner === watcher) continue
      const alt = altitudeOf(target)
      for (const det of detectors) {
        if (distance(det.entity.pos, target.pos) > detectRange(state, det.entity, target, tick)) continue
        if (losBlocked(det.entity.pos, target.pos, det.alt, alt)) continue
        refresh(target, watcher, tick)
        break
      }
    }
  }
}

/** §5.6: per-(player, entity) rendering/sim state */
export function visibilityOf(entity: Entity, player: PlayerId, tick: number): Visibility {
  if (entity.owner === player) return 'VISIBLE'
  const info = entity.detectedBy?.[player]
  if (!info) return 'HIDDEN'
  return tick <= info.untilTick ? 'VISIBLE' : 'GHOST'
}

/** targetability gate (§4.2): ghosts and hidden units are not detected */
export function isDetected(entity: Entity, player: PlayerId, tick: number): boolean {
  return visibilityOf(entity, player, tick) === 'VISIBLE'
}

/** §11.2: the filtered per-player view — enemy truth never leaves this module */
export function visibleStateFor(
  state: MatchState,
  player: PlayerId,
): { entities: ViewEntity[]; wrecks: WreckView[] } {
  const entities: ViewEntity[] = []
  for (const e of state.entities.values()) {
    const v = visibilityOf(e, player, state.tick)
    if (v === 'HIDDEN') continue
    if (v === 'VISIBLE') {
      entities.push({
        id: e.id,
        owner: e.owner,
        kind: e.kind,
        pos: { x: e.pos.x, z: e.pos.z },
        heading: e.heading,
        hp: e.hp,
        aliveCount: e.aliveCount,
        formation: e.formation,
        lastSeenTick: state.tick, // §11.2 ruling: a live view is age 0 at this tick
        visibility: v,
      })
    } else {
      const info = e.detectedBy?.[player]
      if (!info) continue // GHOST implies a last-seen snapshot; the guard keeps tsc honest
      entities.push({
        id: e.id,
        owner: e.owner,
        kind: e.kind,
        pos: { x: info.lastSeen.pos.x, z: info.lastSeen.pos.z },
        heading: info.lastSeen.heading,
        aliveCount: info.lastSeen.aliveCount,
        lastSeenTick: info.lastSeenTick,
        visibility: 'GHOST',
      })
    }
  }
  const wrecks = state.wrecks
    .filter(w => w.seenBy[player] && w.untilTick > state.tick)
    .map(w => ({ id: w.id, owner: w.owner, kind: w.kind, pos: { x: w.pos.x, z: w.pos.z } }))
  return { entities, wrecks }
}
