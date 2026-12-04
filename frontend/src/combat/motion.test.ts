// Motion integrator edges (§4.1 step 3): stopped units and the §7.1 border flip.
import { describe, expect, it } from 'vitest'
import { AIRFRAME_STATS } from './airframes'
import { clampToBorders, integrate, turnToward } from './motion'
import { spawnEntity } from './units'
import { createMatch } from './sim'
import type { MatchState } from './types'

const arena = (): MatchState => {
  const s = createMatch([2, 4, 6, 8])
  s.entities.clear()
  return s
}

describe('motion primitives', () => {
  it('integrate on a stopped unit is a no-op (settled units do not drift)', () => {
    const s = arena()
    const f = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 100, z: 100 } })
    f.speed = 0
    integrate(f)
    expect(f.pos).toEqual({ x: 100, z: 100 })
    expect(f.speed).toBe(0)
  })

  it('border clamp flips the heading to the inward cardinal per axis (§7.1)', () => {
    const s = arena()
    const east = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 10, z: 0 } })
    east.pos = { x: 3001, z: 0 } // past the +X edge
    clampToBorders(east)
    expect(east.pos.x).toBe(3000)
    expect(east.heading).toBe(Math.PI) // flipped west
    const south = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: 10 } })
    south.pos = { x: 0, z: 2001 }
    clampToBorders(south)
    expect(south.pos.z).toBe(2000)
    expect(south.heading).toBe(-Math.PI / 2) // flipped south
    const north = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: -10 } })
    north.pos = { x: 0, z: -2001 }
    clampToBorders(north)
    expect(north.pos.z).toBe(-2000)
    expect(north.heading).toBe(Math.PI / 2) // flipped north
  })

  it('turnToward caps at the per-turn allowance in either direction', () => {
    const stats = AIRFRAME_STATS.fighterJet // 90°/s
    const maxTurn = stats.turnRate * (Math.PI / 180) * 0.1
    expect(turnToward(0, 2, maxTurn)).toBeCloseTo(maxTurn, 9)
    expect(turnToward(0, -2, maxTurn)).toBeCloseTo(-maxTurn, 9)
    expect(turnToward(0, 0.01, maxTurn)).toBeCloseTo(0.01, 9)
  })
})
