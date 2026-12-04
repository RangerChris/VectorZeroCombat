import { describe, expect, it } from 'vitest'
import { createMatch } from './sim'
import { alive, applyDamage, pruneDead, spawnEntity, weaponOf } from './units'
import type { EntityKind, MatchState, PlayerId } from './types'

const freshMatch = (): MatchState => createMatch([11, 22, 33, 44])

const firstKind = (s: MatchState, owner: PlayerId, kind: EntityKind) =>
  [...s.entities.values()].find(e => e.owner === owner && e.kind === kind)!

describe('units (design.md §4.3)', () => {
  it('spawns with ascending ids and sane defaults', () => {
    const s = freshMatch()
    const f = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: 0 } })
    const g = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 10, z: 0 } })
    expect(g.id).toBeGreaterThan(f.id)
    expect(f.hp).toBe(130)
    expect(f.orderState).toBe('IDLE')
    expect(f.orderQueue).toEqual([])

    const sq = spawnEntity(s, { owner: 0, kind: 'drone', pos: { x: 0, z: 0 } })
    expect(sq.aliveCount).toBe(12)
    expect(sq.hp).toBe(20) // per-slot HP
    expect(sq.formation).toBe('wedge')

    const aa = spawnEntity(s, { owner: 0, kind: 'aaBattery', pos: { x: 0, z: 0 } })
    expect(aa.hp).toBe(260)
  })

  it('kills single airframes at 0 HP; overkill damage is wasted (§4.3)', () => {
    const s = freshMatch()
    const f = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: 0 } })
    expect(applyDamage(s, f, 500, 1)).toBe(true) // overkill: 500 into 130, remainder lost
    expect(alive(f)).toBe(false)
    pruneDead(s)
    expect(s.entities.has(f.id)).toBe(false)
    expect(s.events).toContainEqual(expect.objectContaining({ type: 'entityDestroyed', id: f.id }))
  })

  it('squadrons take damage via carryDamage without drift (§4.3)', () => {
    const s = freshMatch()
    const sq = spawnEntity(s, { owner: 0, kind: 'drone', pos: { x: 0, z: 0 } })
    // 45 damage = 2 drones dead, 5 carried
    expect(applyDamage(s, sq, 45, 1)).toBe(false)
    expect(sq.aliveCount).toBe(10)
    expect(sq.carryDamage).toBeCloseTo(5)
    // 5 carried + 15 = exactly one more drone, no residue
    expect(applyDamage(s, sq, 15, 1)).toBe(false)
    expect(sq.aliveCount).toBe(9)
    expect(sq.carryDamage).toBeCloseTo(0)
    // annihilation
    expect(applyDamage(s, sq, 400, 1)).toBe(true)
    pruneDead(s)
    expect(s.entities.has(sq.id)).toBe(false)
  })

  it('exposes the right weapons per kind (§2/§3)', () => {
    const s = freshMatch()
    const aa = firstKind(s, 0, 'aaBattery')
    expect(weaponOf(aa)).toEqual({ dps: 34, range: 750 })
    expect(weaponOf(firstKind(s, 0, 'airfield'))).toBeNull()
    expect(weaponOf(firstKind(s, 0, 'awacs'))).toBeNull()
    expect(weaponOf(firstKind(s, 0, 'fighterJet'))).toEqual({ dps: 30, range: 450 })
    // structures never inherit airframe movement
    expect(firstKind(s, 0, 'airfield').speed).toBe(0)
  })
})
