// Pure cosmetic animation math for the render layer (design.md §11.5: rendering
// must never feed back into sim state). Every helper here is deterministic so
// screenshots and tests stay reproducible.
import { describe, expect, it } from 'vitest'
import { burst, bobY, drift, pulse, ridgeDecor, skyMix } from './ambience'

describe('bobY', () => {
  it('is periodic and bounded', () => {
    for (let t = 0; t < 60; t += 0.37) {
      const y = bobY(t, 450)
      expect(Math.abs(y)).toBeLessThanOrEqual(22 + 1e-9)
    }
    expect(bobY(0, 450)).toBe(0)
    expect(bobY(5, 450)).toBeCloseTo(bobY(0, 450), 9)
  })

  it('scales amplitude with altitude', () => {
    expect(Math.abs(bobY(Math.PI / 2, 900))).toBeCloseTo(2 * Math.abs(bobY(Math.PI / 2, 450)), 6)
  })
})

describe('pulse', () => {
  it('stays in 0…1 and is periodic', () => {
    for (let t = 0; t < 3; t += 0.13) {
      const p = pulse(t, 1.6)
      expect(p).toBeGreaterThanOrEqual(0)
      expect(p).toBeLessThanOrEqual(1)
    }
    expect(pulse(1.6, 1.6)).toBeCloseTo(pulse(0, 1.6), 9)
  })
})

describe('drift', () => {
  it('wraps the cloud inside the map bounds', () => {
    const wrapped = drift({ x: 2900, z: 350 }, 12 * 60) // 12 min at speed 1 u/s… way past -3000
    expect(Math.abs(wrapped.x)).toBeLessThanOrEqual(3000)
    expect(wrapped.z).toBe(350)
  })
  it('creeps slowly for small t', () => {
    const a = drift({ x: -1100, z: -350 }, 0)
    const b = drift({ x: -1100, z: -350 }, 10)
    expect(Math.abs(b.x - a.x)).toBeGreaterThan(0)
    expect(Math.abs(b.x - a.x)).toBeLessThan(30)
  })
})

describe('burst', () => {
  it('starts dense, ends at zero, monotone fade', () => {
    const a = burst(0)
    expect(a.opacity).toBeCloseTo(1, 9)
    const mid = burst(0.4)
    const end = burst(0.8)
    expect(end.opacity).toBe(0)
    expect(mid.opacity).toBeGreaterThan(end.opacity)
    expect(mid.opacity).toBeLessThan(a.opacity)
    // shockwave grows while it lives
    expect(burst(0.6).scale).toBeGreaterThan(burst(0.1).scale)
  })
  it('stays clamped past its life', () => {
    const late = burst(5)
    expect(late.opacity).toBe(0)
    expect(late.scale).toBeGreaterThanOrEqual(0)
  })
})

describe('ridgeDecor', () => {
  it('is deterministic for identical input', () => {
    const inA = [{ x: -850, z: 850, r: 350 }]
    expect(ridgeDecor(inA)).toEqual(ridgeDecor(inA))
    expect(ridgeDecor(inA)).not.toEqual(ridgeDecor([{ x: 851, z: 850, r: 350 }]))
  })
  it('sits its foothills inside/near the parent footprint', () => {
    const hills = ridgeDecor([{ x: -850, z: 850, r: 350 }])
    expect(hills.length).toBeGreaterThan(0)
    for (const h of hills) {
      expect(Math.abs(h.x + 850)).toBeLessThan(350 + h.r)
      expect(Math.abs(h.z - 850)).toBeLessThan(350 + h.r)
      expect(h.h).toBeLessThan(800) // never taller than the parent ridge
    }
  })
  it('produces nothing for empty input', () => {
    expect(ridgeDecor([])).toEqual([])
  })
})

describe('skyMix', () => {
  it('darkens from horizon glow to zenith', () => {
    const zen = skyMix(0)
    const hor = skyMix(1)
    expect(zen).not.toEqual(hor)
    expect(zen.b).toBeLessThanOrEqual(hor.b) // zenith is the deep end
  })
  it('is clamped outside 0…1', () => {
    expect(skyMix(-3)).toEqual(skyMix(0))
    expect(skyMix(9)).toEqual(skyMix(1))
  })
  it('fades below the horizon without snapping at the seam', () => {
    expect(skyMix(1, 0)).toEqual(skyMix(1))
    expect(skyMix(1, 1).r).toBeLessThan(skyMix(1).r)
    expect(skyMix(1, 5)).toEqual(skyMix(1, 1))
  })
})
