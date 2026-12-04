// Defect fixes D3/D4 (§8.1/§8.2): command-issue validation.
// D3 — non-finite coordinates are invalid orders, rejected at issue time.
// D4 — a duplicate id inside one command batch must not enqueue the order twice.
import { describe, expect, it } from 'vitest'
import { applyCommand } from './commands'
import { createMatch } from './sim'
import type { EntityKind, MatchState, PlayerId } from './types'

const freshMatch = (): MatchState => createMatch([11, 22, 33, 44])

const firstKind = (s: MatchState, owner: PlayerId, kind: EntityKind) =>
  [...s.entities.values()].find(e => e.owner === owner && e.kind === kind)!

describe('command validation (D3: non-finite points)', () => {
  it('rejects a move with a NaN coordinate', () => {
    const s = freshMatch()
    const f = firstKind(s, 0, 'fighterJet')
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: Number.NaN, z: 0 } })).toBe(false)
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: 10, z: Number.NaN } })).toBe(false)
    expect(f.orderQueue.length).toBe(0)
  })

  it('rejects a point containing Infinity on either axis', () => {
    const s = freshMatch()
    const f = firstKind(s, 0, 'fighterJet')
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: Number.POSITIVE_INFINITY, z: 0 } })).toBe(false)
    expect(applyCommand(s, { playerId: 0, kind: 'attackMove', unitIds: [f.id], point: { x: 10, z: Number.NEGATIVE_INFINITY } })).toBe(false)
    expect(f.orderQueue.length).toBe(0)
  })

  it('still accepts finite out-of-bounds points (§7.1 clamping stays the mechanism)', () => {
    const s = freshMatch()
    const f = firstKind(s, 0, 'fighterJet')
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: 5000, z: -5000 } })).toBe(true)
  })
})

describe('command validation (D4: duplicate ids in one batch)', () => {
  it('enqueues the order once for a batch repeating a unitId', () => {
    const s = freshMatch()
    const f = firstKind(s, 0, 'fighterJet')
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id, f.id, f.id], point: { x: 10, z: 0 } })).toBe(true)
    expect(f.orderQueue.length).toBe(1)
  })

  it('treats distinct ids in one batch as distinct recipients', () => {
    const s = freshMatch()
    const f = firstKind(s, 0, 'fighterJet')
    const g = firstKind(s, 0, 'interceptor')
    expect(applyCommand(s, { playerId: 0, kind: 'hold', unitIds: [f.id, g.id] })).toBe(true)
    expect(f.orderQueue.length).toBe(1)
    expect(g.orderQueue.length).toBe(1)
  })
})
