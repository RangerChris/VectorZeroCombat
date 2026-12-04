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
})
