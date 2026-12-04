import type { StructureKind, Vec2 } from './types'

/** Fixed sim step (§11.1): 100 ms / 10 Hz */
export const DT = 0.1
export const TICKS_PER_SECOND = 10

/** §7.1: X ∈ [−3000, +3000], Z ∈ [−2000, +2000] */
export const MAP_BOUNDS = { minX: -3000, maxX: 3000, minZ: -2000, maxZ: 2000 } as const

export interface Circle {
  x: number
  z: number
  r: number
}

/** §7.3 terrain ridges (LOS blocks + cosmetic mountaintops) */
export const TERRAIN: readonly Circle[] = [
  { x: -850, z: 850, r: 350 },
  { x: 850, z: -850, r: 350 },
]
export const TERRAIN_HEIGHT = 800

/** §7.3 clouds — rendering decor in phase 1; detection mods arrive with fog-of-war */
export const CLOUDS: readonly Circle[] = [
  { x: -1100, z: -350, r: 320 },
  { x: 1100, z: 350, r: 320 },
  { x: 0, z: 0, r: 280 },
]

/** §7.3 no-fly zones — rendering decor + geometry in phase 1; path steering is later-phase */
export const NO_FLY_ZONES: readonly Circle[] = [
  { x: 0, z: 1150, r: 380 },
  { x: 0, z: -1150, r: 380 },
]

/** §2.2 static structures */
export interface StructureStats {
  readonly kind: StructureKind
  readonly hp: number
  readonly radar: number
  readonly sight: number
  readonly weaponDps: number
  readonly weaponRange: number
  /** credits (§2.2); 0 = not purchasable (pre-built airfield) */
  readonly cost: number
  /** build seconds (§2.2); 0 for the pre-built airfield */
  readonly buildSeconds: number
}

export const STRUCTURE_STATS: Record<StructureKind, StructureStats> = {
  airfield: { kind: 'airfield', hp: 1800, radar: 700, sight: 700, weaponDps: 0, weaponRange: 0, cost: 0, buildSeconds: 0 },
  // weapon range 750 per §3's AA rationale ("at range 750")
  aaBattery: { kind: 'aaBattery', hp: 260, radar: 800, sight: 500, weaponDps: 34, weaponRange: 750, cost: 320, buildSeconds: 25 },
  radarStation: { kind: 'radarStation', hp: 150, radar: 2400, sight: 700, weaponDps: 0, weaponRange: 0, cost: 280, buildSeconds: 20 },
  supplyDepot: { kind: 'supplyDepot', hp: 200, radar: 0, sight: 0, weaponDps: 0, weaponRange: 0, cost: 240, buildSeconds: 20 },
}

/** §7.5 base layout: airfield at (0, ±1800), starting AA 300 east of it */
export const AIRFIELD_POS: readonly [Vec2, Vec2] = [
  { x: 0, z: -1800 },
  { x: 0, z: 1800 },
]
export const AA_POS: readonly [Vec2, Vec2] = [
  { x: 300, z: -1800 },
  { x: -300, z: 1800 },
]

/** §7.5 fixed build slots (per player, ruled): radar 300 m west, depot 150 m
 * behind the airfield on the base row (Blue (0, −1950), Red (0, +1950)). */
export const STRUCTURE_SLOTS: Record<'radarStation' | 'supplyDepot', readonly [Vec2, Vec2]> = {
  radarStation: [
    { x: -300, z: -1800 },
    { x: 300, z: 1800 },
  ],
  supplyDepot: [
    { x: 0, z: -1950 },
    { x: 0, z: 1950 },
  ],
}

/**
 * §7.5 defines one AA slot (starting battery 300 m east of the pad); the two
 * additional batteries line up east (player 0) / west (player 1) in fixed slots.
 */
export function aaSlot(player: 0 | 1, index: number): Vec2 {
  const offset = 300 + 200 * index
  return player === 0 ? { x: offset, z: -1800 } : { x: -offset, z: 1800 }
}

/** §7.2 capture objectives; MatchState.zones stays index-aligned with this table */
export interface ZoneSpec {
  readonly id: 'W' | 'E' | 'N' | 'S' | 'C'
  readonly x: number
  readonly z: number
  readonly r: number
  /** credits/s while the owner garrisons it (§6.1 garrison-to-earn, §7.4) */
  readonly income: number
}

export const ZONES: readonly ZoneSpec[] = [
  { id: 'W', x: -1400, z: 0, r: 250, income: 6 },
  { id: 'E', x: 1400, z: 0, r: 250, income: 6 },
  { id: 'N', x: 0, z: 800, r: 250, income: 8 },
  { id: 'S', x: 0, z: -800, r: 250, income: 8 },
  { id: 'C', x: 0, z: 0, r: 300, income: 10 },
]

const clamp = (v: number, lo: number, hi: number): number => Math.min(Math.max(v, lo), hi)

export function clampToMap(p: Vec2): Vec2 {
  return { x: clamp(p.x, MAP_BOUNDS.minX, MAP_BOUNDS.maxX), z: clamp(p.z, MAP_BOUNDS.minZ, MAP_BOUNDS.maxZ) }
}

/** §11.1: explicit sqrt, never Math.hypot */
export function distance(a: Vec2, b: Vec2): number {
  const dx = a.x - b.x
  const dz = a.z - b.z
  return Math.sqrt(dx * dx + dz * dz)
}

/** Distance from circle center to segment ab stays within r */
export function segmentCircleHit(a: Vec2, b: Vec2, c: Circle): boolean {
  const abx = b.x - a.x
  const abz = b.z - a.z
  const len2 = abx * abx + abz * abz
  const t = len2 === 0 ? 0 : clamp(((c.x - a.x) * abx + (c.z - a.z) * abz) / len2, 0, 1)
  const px = a.x + abx * t - c.x
  const pz = a.z + abz * t - c.z
  const d2 = px * px + pz * pz
  return d2 <= c.r * c.r
}

/**
 * §5.2 LOS gate (weapon fire shares the rule): any terrain footprint
 * intersecting the segment blocks, unless both endpoints cruise above the block.
 */
export function losBlocked(a: Vec2, b: Vec2, aAlt = 0, bAlt = 0): boolean {
  if (aAlt > TERRAIN_HEIGHT && bAlt > TERRAIN_HEIGHT) return false
  return TERRAIN.some(t => segmentCircleHit(a, b, t))
}
