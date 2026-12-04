import { describe, expect, it } from 'vitest'
import { applyCommand } from './commands'
import { createMatch } from './sim'
import type { EntityKind, MatchState, PlayerId } from './types'

const freshMatch = (): MatchState => createMatch([11, 22, 33, 44])

const firstKind = (s: MatchState, owner: PlayerId, kind: EntityKind) =>
  [...s.entities.values()].find(e => e.owner === owner && e.kind === kind)!

describe('commands (design.md §8.1/§8.2)', () => {
  it('appends validated orders and caps the queue at 4 entries FIFO', () => {
    const s = freshMatch()
    const f = firstKind(s, 0, 'fighterJet')
    for (let i = 0; i < 6; i++) {
      expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: 100 + i, z: 0 } })).toBe(true)
    }
    expect(f.orderQueue.length).toBe(4)
    expect(f.orderQueue[0]).toEqual({ kind: 'move', point: { x: 102, z: 0 } }) // two oldest dropped
  })

  it('rejects attack/attackMove for unarmed kinds (§8.1 valid-for column)', () => {
    const s = freshMatch()
    const awacs = firstKind(s, 0, 'awacs')
    const ew = firstKind(s, 0, 'ewJammer')
    expect(applyCommand(s, { playerId: 0, kind: 'attackMove', unitIds: [awacs.id, ew.id], point: { x: 0, z: 0 } })).toBe(false)
    expect(awacs.orderQueue.length).toBe(0)
    expect(ew.orderQueue.length).toBe(0)
  })

  it('rejects attack orders at missing or friendly targets', () => {
    const s = freshMatch()
    const f = firstKind(s, 0, 'fighterJet')
    const friendly = firstKind(s, 0, 'interceptor')
    expect(applyCommand(s, { playerId: 0, kind: 'attack', unitIds: [f.id], targetId: friendly.id })).toBe(false)
    expect(applyCommand(s, { playerId: 0, kind: 'attack', unitIds: [f.id], targetId: 999_999 })).toBe(false)
    expect(f.orderQueue.length).toBe(0)

    const foe = firstKind(s, 1, 'stealthBomber')
    expect(applyCommand(s, { playerId: 0, kind: 'attack', unitIds: [f.id], targetId: foe.id })).toBe(true)
    expect(f.orderQueue).toEqual([{ kind: 'attack', targetId: foe.id }])
  })

  it('ignores commands pointed at other players units (§8 interaction model)', () => {
    const s = freshMatch()
    const foe = firstKind(s, 1, 'fighterJet')
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [foe.id], point: { x: 0, z: 0 } })).toBe(false)
    expect(foe.orderQueue.length).toBe(0)
  })

  it('rejects structure orders and unknown unit ids', () => {
    const s = freshMatch()
    const airfield = firstKind(s, 0, 'airfield')
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [airfield.id], point: { x: 0, z: 0 } })).toBe(false)
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [777], point: { x: 0, z: 0 } })).toBe(false)
  })
})
