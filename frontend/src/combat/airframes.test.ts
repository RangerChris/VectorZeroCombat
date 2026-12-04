import { describe, expect, it } from 'vitest'
import { AIRFRAME_STATS, getAirframe, type AirframeKind } from './airframes'

const ALL_KINDS: AirframeKind[] = ['drone', 'fighterJet', 'helicopter', 'stealthBomber']

describe('airframes', () => {
  it('has stats for every airframe kind', () => {
    for (const kind of ALL_KINDS) {
      expect(AIRFRAME_STATS[kind], `missing stats for ${kind}`).toBeDefined()
    }
  })

  it('getAirframe returns the matching catalogue entry', () => {
    expect(getAirframe('stealthBomber').kind).toBe('stealthBomber')
  })

  // --- Phase 1 extensions (additive), docs/design/design.md §2.1/§2.3 ---

  it('exposes the full 7-kind roster', () => {
    expect(Object.keys(AIRFRAME_STATS).sort()).toEqual(
      ['awacs', 'drone', 'ewJammer', 'fighterJet', 'helicopter', 'interceptor', 'stealthBomber'],
    )
  })

  it('keeps the original kinds on their design-doc cost/speed values', () => {
    expect(AIRFRAME_STATS.drone).toMatchObject({ cost: 140, maxSpeed: 55 })
    expect(AIRFRAME_STATS.fighterJet).toMatchObject({ cost: 260, maxSpeed: 110 })
    expect(AIRFRAME_STATS.helicopter).toMatchObject({ cost: 220, maxSpeed: 45 })
    expect(AIRFRAME_STATS.stealthBomber).toMatchObject({ cost: 520, maxSpeed: 80 })
  })

  it('carries the §2.1 stat columns for every kind', () => {
    const expected: Record<AirframeKind, { buildSeconds: number; hp: number; turnRate: number; weaponDps: number; weaponRange: number; sight: number; radar: number; cruiseAlt: number }> = {
      drone: { buildSeconds: 24, hp: 20, turnRate: 240, weaponDps: 5, weaponRange: 300, sight: 350, radar: 0, cruiseAlt: 250 },
      fighterJet: { buildSeconds: 30, hp: 130, turnRate: 90, weaponDps: 30, weaponRange: 450, sight: 600, radar: 900, cruiseAlt: 450 },
      helicopter: { buildSeconds: 26, hp: 110, turnRate: 120, weaponDps: 20, weaponRange: 400, sight: 500, radar: 0, cruiseAlt: 120 },
      stealthBomber: { buildSeconds: 60, hp: 90, turnRate: 45, weaponDps: 6, weaponRange: 250, sight: 600, radar: 0, cruiseAlt: 500 },
      interceptor: { buildSeconds: 34, hp: 120, turnRate: 90, weaponDps: 22, weaponRange: 950, sight: 600, radar: 1000, cruiseAlt: 550 },
      awacs: { buildSeconds: 48, hp: 160, turnRate: 45, weaponDps: 0, weaponRange: 0, sight: 800, radar: 2600, cruiseAlt: 900 },
      ewJammer: { buildSeconds: 32, hp: 60, turnRate: 240, weaponDps: 0, weaponRange: 0, sight: 400, radar: 600, cruiseAlt: 250 },
    }
    for (const kind of Object.keys(expected) as AirframeKind[]) {
      expect(AIRFRAME_STATS[kind], `stat mismatch for ${kind}`).toEqual({
        kind,
        cost: AIRFRAME_STATS[kind].cost,
        maxSpeed: AIRFRAME_STATS[kind].maxSpeed,
        acceleration: AIRFRAME_STATS[kind].acceleration,
        ...expected[kind],
      })
    }
  })

  it('has positive finite numbers everywhere; unarmed types carry no weapon', () => {
    for (const kind of Object.keys(AIRFRAME_STATS) as AirframeKind[]) {
      const s = AIRFRAME_STATS[kind]
      for (const num of [s.cost, s.hp, s.maxSpeed, s.acceleration, s.turnRate, s.sight]) {
        expect(num, `${kind}.${num}`).toBeGreaterThan(0)
        expect(Number.isFinite(num)).toBe(true)
      }
      expect(s.cruiseAlt).toBeGreaterThanOrEqual(0)
      const unarmed = kind === 'awacs' || kind === 'ewJammer'
      if (unarmed) expect(s.weaponDps).toBe(0)
      else expect(s.weaponDps).toBeGreaterThan(0)
    }
  })

  it('interceptor has the longest weapon range among airframes (§2.1 answer key)', () => {
    for (const kind of Object.keys(AIRFRAME_STATS) as AirframeKind[]) {
      if (kind === 'awacs' || kind === 'ewJammer') continue
      expect(AIRFRAME_STATS.interceptor.weaponRange).toBeGreaterThanOrEqual(AIRFRAME_STATS[kind].weaponRange)
    }
  })
})
