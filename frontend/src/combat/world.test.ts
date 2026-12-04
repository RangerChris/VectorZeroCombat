import { describe, expect, it } from 'vitest'
import {
  AA_POS,
  AIRFIELD_POS,
  CLOUDS,
  MAP_BOUNDS,
  NO_FLY_ZONES,
  STRUCTURE_SLOTS,
  STRUCTURE_STATS,
  TERRAIN,
  ZONES,
  aaSlot,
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

  // --- phase 2: zones (§7.2) + structure build slots (§7.5) ---

  it('zones match the §7.2 table exactly', () => {
    expect(ZONES).toEqual([
      { id: 'W', x: -1400, z: 0, r: 250, income: 6 },
      { id: 'E', x: 1400, z: 0, r: 250, income: 6 },
      { id: 'N', x: 0, z: 800, r: 250, income: 8 },
      { id: 'S', x: 0, z: -800, r: 250, income: 8 },
      { id: 'C', x: 0, z: 0, r: 300, income: 10 },
    ])
  })

  it('extra AA battery slots keep the line-up point-mirror symmetric (§7.5)', () => {
    for (let i = 0; i < 3; i++) {
      expect(aaSlot(0, i)).toEqual({ x: -aaSlot(1, i).x, z: -aaSlot(1, i).z })
    }
    expect(aaSlot(0, 0)).toEqual({ x: 300, z: -1800 }) // matches AA_POS[0]
  })

  it('every zone and build slot is point-mirror symmetric (§7.1/§7.5)', () => {
    for (const z of ZONES) {
      // Center mirrors itself; the other four pair up across the origin
      const mirror = ZONES.find(o => o.id === z.id || (o.x === -z.x && o.z === -z.z))
      expect(mirror, `no mirror zone for ${z.id}`).toBeDefined()
      expect(mirror?.income).toBe(z.income)
    }
    for (const [kind, slots] of Object.entries(STRUCTURE_SLOTS)) {
      const [a, b] = slots as [Vec2, Vec2]
      // summed to dodge Object.is distinguishing ±0 on the axis-aligned slots
      expect(b.x + a.x, `${kind} slot mirror x`).toBe(0)
      expect(b.z + a.z, `${kind} slot mirror z`).toBe(0)
    }
  })

  it('STRUCTURE_STATS carries §2.2 costs and build times for all four kinds', () => {
    expect(STRUCTURE_STATS.aaBattery).toMatchObject({ cost: 320, buildSeconds: 25 })
    expect(STRUCTURE_STATS.radarStation).toMatchObject({ cost: 280, buildSeconds: 20 })
    expect(STRUCTURE_STATS.supplyDepot).toMatchObject({ cost: 240, buildSeconds: 20 })
    expect(STRUCTURE_STATS.airfield).toMatchObject({ cost: 0, buildSeconds: 0 }) // pre-built
  })
})
