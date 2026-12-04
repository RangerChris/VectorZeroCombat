import { describe, expect, it } from 'vitest'
import {
  AA_POS,
  AIRFIELD_POS,
  CLOUDS,
  MAP_BOUNDS,
  NO_FLY_ZONES,
  TERRAIN,
  clampToMap,
  losBlocked,
  segmentCircleHit,
} from './world'
import type { Vec2 } from './types'

const mirror = (p: Vec2): Vec2 => ({ x: -p.x, z: -p.z })

describe('world (design.md §7)', () => {
  it('uses the §7.1 map rectangle', () => {
    expect(MAP_BOUNDS).toEqual({ minX: -3000, maxX: 3000, minZ: -2000, maxZ: 2000 })
    expect(clampToMap({ x: 99999, z: 0 })).toEqual({ x: 3000, z: 0 })
    expect(clampToMap({ x: 0, z: -99999 })).toEqual({ x: 0, z: -2000 })
    expect(clampToMap({ x: 42, z: -17 })).toEqual({ x: 42, z: -17 })
  })

  it('bases are point-mirror symmetric (§7.1)', () => {
    for (const slots of [AIRFIELD_POS, AA_POS]) {
      expect(slots[1].x).toBeCloseTo(mirror(slots[0]).x)
      expect(slots[1].z).toBeCloseTo(mirror(slots[0]).z)
    }
    expect(AIRFIELD_POS[0]).toEqual({ x: 0, z: -1800 })
  })

  it('every environmental feature has its point mirror (§7.3)', () => {
    const all = [...TERRAIN, ...CLOUDS, ...NO_FLY_ZONES]
    for (const c of all) {
      const mirrored = { x: -c.x, z: -c.z, r: c.r }
      const hit = all.find(o => o.x === mirrored.x && o.z === mirrored.z && o.r === mirrored.r)
      expect(hit, `no mirror for circle at (${c.x}, ${c.z})`).toBeDefined()
    }
  })

  it('terrain is the §7.3 ridge pair at height 800', () => {
    expect(TERRAIN).toEqual([
      { x: -850, z: 850, r: 350 },
      { x: 850, z: -850, r: 350 },
    ])
  })

  it('segments through a terrain circle hit, clear segments do not (§5.2 gate)', () => {
    expect(segmentCircleHit({ x: -850, z: 0 }, { x: -850, z: 1700 }, TERRAIN[0])).toBe(true)
    expect(segmentCircleHit({ x: 0, z: 0 }, { x: 1000, z: 0 }, TERRAIN[0])).toBe(false)
  })

  it('blocks weapon/LOS across ridges, but AWACS cruise altitude over-flies them (§5.2)', () => {
    expect(losBlocked({ x: 600, z: -300 }, { x: 1100, z: -1000 })).toBe(true)
    expect(losBlocked({ x: 600, z: -300 }, { x: 1100, z: -1000 }, 900, 900)).toBe(false)
    expect(losBlocked({ x: 0, z: 0 }, { x: 500, z: 500 })).toBe(false)
  })
})
