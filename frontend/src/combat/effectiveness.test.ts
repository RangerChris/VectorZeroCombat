import { describe, expect, it } from 'vitest'
import { AIRFRAME_STATS, type AirframeKind } from './airframes'
import { BASE_DPS, WEAPON_ROWS, damage, multiplier, targetClass, type TargetClass } from './effectiveness'
import { STRUCTURE_STATS } from './world'

const CLASSES: TargetClass[] = ['LIGHT', 'FIGHTER', 'HELI', 'STEALTH', 'ITC', 'SUPPORT', 'STRUCT']

describe('effectiveness (design.md §3)', () => {
  it('classifies every entity kind', () => {
    expect(targetClass('drone')).toBe('LIGHT')
    expect(targetClass('ewJammer')).toBe('LIGHT')
    expect(targetClass('fighterJet')).toBe('FIGHTER')
    expect(targetClass('helicopter')).toBe('HELI')
    expect(targetClass('stealthBomber')).toBe('STEALTH')
    expect(targetClass('interceptor')).toBe('ITC')
    expect(targetClass('awacs')).toBe('SUPPORT')
    expect(targetClass('airfield')).toBe('STRUCT')
    expect(targetClass('aaBattery')).toBe('STRUCT')
  })

  it('is total for every armed row × target class and inside the sanity bounds', () => {
    for (const attacker of WEAPON_ROWS) {
      for (const cls of CLASSES) {
        const d = damage(attacker, cls)
        expect(Number.isFinite(d), `${attacker} vs ${cls}`).toBe(true)
        if (attacker === 'aaBattery' && cls === 'STRUCT') {
          expect(d).toBe(0) // §3: AA never shoots structures
        } else {
          expect(d, `${attacker} vs ${cls}`).toBeGreaterThan(0)
          const mult = d / BASE_DPS[attacker]
          expect(mult).toBeGreaterThanOrEqual(0.2)
          expect(mult).toBeLessThanOrEqual(2.5)
        }
      }
    }
  })

  it('unarmed support types cannot deal damage at all', () => {
    expect(damage('awacs', 'FIGHTER')).toBe(0)
    expect(damage('ewJammer', 'LIGHT')).toBe(0)
  })

  it('agrees with the catalogue DPS columns', () => {
    for (const kind of Object.keys(AIRFRAME_STATS) as AirframeKind[]) {
      const dps = AIRFRAME_STATS[kind].weaponDps
      if (dps > 0) expect(BASE_DPS[kind as keyof typeof BASE_DPS], `row for ${kind}`).toBe(dps)
    }
    expect(BASE_DPS.aaBattery).toBe(STRUCTURE_STATS.aaBattery.weaponDps)
  })

  it('holds the §3 counterplay triangle numerically', () => {
    // fighter shreds a 12-drone squadron in ~5 s: 30 × 1.6 × 5 = 240 = 12 × 20 HP
    expect(damage('fighterJet', 'LIGHT')).toBe(48)
    expect(damage('fighterJet', 'LIGHT') * 5).toBe(12 * 20)
    // interceptor kills a 110 HP helicopter in ~2.3–2.5 s
    expect(damage('interceptor', 'HELI')).toBeCloseTo(48.4)
    expect(damage('interceptor', 'HELI') * 2.5).toBeGreaterThan(110)
    // interceptors lose the straight fighter fight
    expect(damage('interceptor', 'FIGHTER')).toBeLessThan(damage('fighterJet', 'FIGHTER') / 2)
    // drones are the best non-bomber structure damage; the bomber tail gun is near-useless into armor
    expect(multiplier('drone', 'STRUCT')).toBe(1.4)
    expect(damage('stealthBomber', 'STRUCT')).toBe(6 * 0.2)
    // AA is roughly even vs jets but shreds lights/helis
    expect(multiplier('aaBattery', 'FIGHTER')).toBe(1.0)
    expect(multiplier('aaBattery', 'LIGHT')).toBe(1.9)
    expect(multiplier('aaBattery', 'STEALTH')).toBe(1.3)
  })
})
