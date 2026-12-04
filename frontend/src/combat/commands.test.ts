import { describe, expect, it } from 'vitest'
import { applyCommand } from './commands'
import { createMatch, step } from './sim'
import { enqueueOrder, spawnEntity } from './units'
import { distance } from './world'
import type { EntityKind, MatchState, PlayerId } from './types'

const freshMatch = (): MatchState => createMatch([11, 22, 33, 44])

/** roster cleared, id counter kept — a minimal deterministic scene */
const emptyMatch = (): MatchState => {
  const s = createMatch([11, 22, 33, 44])
  s.entities.clear()
  return s
}

const firstKind = (s: MatchState, owner: PlayerId, kind: EntityKind) =>
  [...s.entities.values()].find(e => e.owner === owner && e.kind === kind)!

describe('commands (design.md §8.1/§8.2)', () => {
  // §8.8: manual orders front-insert (the most recent is the in-progress one);
  // the only way to 5 is manual overflow, which drops the oldest tail entry.
  it('manual orders front-insert and overflow drops the oldest tail at 5 (§8.8)', () => {
    const s = freshMatch()
    const f = firstKind(s, 0, 'fighterJet')
    for (let i = 0; i < 6; i++) {
      expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: 100 + i, z: 0 } })).toBe(true)
    }
    expect(f.orderQueue.length, 'the queue never grows past 5 (§8.8)').toBe(5)
    expect(f.orderQueue[0].order, 'the latest manual order is the in-progress one').toEqual({ kind: 'move', point: { x: 105, z: 0 } })
    expect(f.orderQueue[4].order, 'the first-issued order was dropped as the oldest tail').toEqual({ kind: 'move', point: { x: 101, z: 0 } })
    for (const entry of f.orderQueue) expect(entry.cls, 'player commands are MANUAL').toBe('MANUAL')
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

    const foe = spawnEntity(s, { owner: 1, kind: 'stealthBomber', pos: { x: -500, z: -1750 } }) // 180 m from the fighter: inside the 0.3 gate (§5.2)
    step(s, []) // fog: one detection pass so the freshly spawned foe is visible
    expect(applyCommand(s, { playerId: 0, kind: 'attack', unitIds: [f.id], targetId: foe.id })).toBe(true)
    expect(f.orderQueue[0].order).toEqual({ kind: 'attack', targetId: foe.id })
  })

  it('ignores commands pointed at other players units (§8 interaction model)', () => {
    const s = freshMatch()
    const foe = firstKind(s, 1, 'fighterJet')
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [foe.id], point: { x: 0, z: 0 } })).toBe(false)
    expect(foe.orderQueue.length).toBe(0)
  })

  it('rejects structure orders and unknown unit ids', () => {
    const s = freshMatch()
    const airfield = spawnEntity(s, { owner: 0, kind: 'airfield', pos: { x: 0, z: 0 } })
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [airfield.id], point: { x: 0, z: 0 } })).toBe(false)
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [777], point: { x: 0, z: 0 } })).toBe(false)
  })
})

describe('§8.8 order-queue precedence (QA finding, phase 1)', () => {
  const stepTo = (s: MatchState, ticks: number): void => {
    for (let t = 0; t < ticks; t++) step(s, [])
  }

  it('retained state: an interrupted MOVING order resumes its route after the manual order completes', () => {
    const s = emptyMatch()
    // fog era: the manual attack needs a detected target — the parked bomber is
    // exposed-rigged (§5.2 0.6 row) and rides inside the fighter's 900 radar
    const mover = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: -350 } })
    const parked = spawnEntity(s, { owner: 1, kind: 'stealthBomber', pos: { x: 500, z: -350 } })
    parked.exposedUntilTick = Number.MAX_SAFE_INTEGER // exposure rig for a parked target
    applyCommand(s, { playerId: 0, kind: 'move', unitIds: [mover.id], point: { x: 2000, z: -350 } })
    stepTo(s, 20)
    applyCommand(s, { playerId: 0, kind: 'attack', unitIds: [mover.id], targetId: parked.id })
    expect(mover.orderQueue[0].order, 'manual attack inserted at the FRONT').toEqual({ kind: 'attack', targetId: parked.id })
    expect(mover.orderQueue[1].order.kind).toBe('move')
    expect(mover.orderQueue[1].state, 'the in-progress route keeps its MOVING state (§8.8)').toBe('MOVING')
    expect(mover.orderState).toBe('IDLE') // paused: control hands to the inserted order at once
    stepTo(s, 400)
    expect(s.entities.has(parked.id), 'the side trip actually happened').toBe(false)
    expect(mover.orderQueue.length).toBe(0)
    expect(distance(mover.pos, { x: 2000, z: -350 }), 'route resumed and completed').toBeLessThan(15)
  })

  it('retained state: the ENGAGING 3 s disengage latch pauses and resumes (§8.8)', () => {
    const s = emptyMatch()
    const mover = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: -350 } })
    // a parked bomber never returns fire and never auto-engages: the attackMove
    // along the route engages it (radar 900 × 0.3 = 270 gate), and the 3 s latch
    // starts when it dies
    const parked = spawnEntity(s, { owner: 1, kind: 'stealthBomber', pos: { x: 400, z: -350 } })
    applyCommand(s, { playerId: 0, kind: 'attackMove', unitIds: [mover.id], point: { x: 2000, z: -350 } })
    let latchTick = -1
    for (let t = 0; t < 300 && latchTick < 0; t++) {
      step(s, [])
      if (mover.lostTargetSinceTick !== undefined) latchTick = mover.lostTargetSinceTick
    }
    expect(latchTick, 'the duel reached the disengage-latch phase').toBeGreaterThanOrEqual(0)
    expect(s.entities.has(parked.id)).toBe(false)
    expect(mover.orderState).toBe('ENGAGING')
    // issue a manual order mid-engagement: state + latch are retained on the pushed-back head
    applyCommand(s, { playerId: 0, kind: 'move', unitIds: [mover.id], point: { x: 300, z: -350 } })
    expect(mover.orderQueue[0].order.kind).toBe('move')
    expect(mover.orderQueue[1].order.kind, 'the attackMove is retained, not discarded').toBe('attackMove')
    expect(mover.orderQueue[1].state).toBe('ENGAGING')
    expect(mover.orderQueue[1].lostTargetSinceTick, 'the latch is part of the retained state').toBe(latchTick)
    // the short nearby move completes; the resumed engagement must not reset its clock
    for (let i = 0; i < 60 && mover.orderQueue[0]?.order.kind === 'move'; i++) step(s, [])
    expect(mover.orderQueue[0]?.state, 'retained state is consumed on resume').toBeUndefined()
    expect(mover.orderState, 'resumed the paused ENGAGING with the latch intact').toBe('ENGAGING')
    expect(mover.lostTargetSinceTick, 'the latch was NOT restarted from zero on resume').toBe(latchTick)
    stepTo(s, 500) // latch elapses → back to the route (§8.3), then the attackMove completes
    expect(mover.orderQueue.length).toBe(0)
    expect(distance(mover.pos, { x: 2000, z: -350 }), 'route resumed and completed').toBeLessThan(15)
  })

  it('a locked target that died while paused resumes via §8.3 target-dead → pop (§8.8)', () => {
    const s = emptyMatch()
    const f = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: -350 } })
    const foe = spawnEntity(s, { owner: 1, kind: 'fighterJet', pos: { x: 850, z: -350 } }) // inside the 900 radar: a valid (detectable) lock
    step(s, []) // fog: one detection pass so the freshly spawned foe is visible
    applyCommand(s, { playerId: 0, kind: 'attack', unitIds: [f.id], targetId: foe.id })
    applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: 500, z: -350 } })
    expect(f.orderQueue[1].order.kind, 'the attack (with its target lock) is pushed back').toBe('attack')
    s.entities.delete(foe.id) // the locked target dies while paused
    for (let t = 0; t < 100 && f.orderQueue.length > 0; t++) step(s, [])
    expect(f.orderQueue.length, 'the dead-lock attack popped on resume').toBe(0)
    expect(f.orderState).toBe('IDLE')
  })

  it('AUTO orders append at the tail, cap at 4 and are dropped when the cap blocks (§8.8)', () => {
    const s = emptyMatch()
    const f = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: 0 } })
    for (let i = 0; i < 4; i++) {
      expect(enqueueOrder(f, { kind: 'move', point: { x: 10 * i, z: 0 } }, 'AUTO')).toBe(true)
    }
    expect(f.orderQueue.length).toBe(4)
    expect(
      enqueueOrder(f, { kind: 'move', point: { x: 999, z: 0 } }, 'AUTO'),
      'the 5th AUTO entry is dropped (re-offered next cycle)',
    ).toBe(false)
    expect(f.orderQueue.length).toBe(4)
    expect(f.orderQueue[3].order, 'the append-only tail is untouched by a drop').toEqual({ kind: 'move', point: { x: 30, z: 0 } })
    // and MANUAL front-insertion onto the full AUTO queue reaches 5 (the only
    // way to reach 5); a further manual insert is the overflow that drops the
    // OLDEST TAIL entry (§8.8)
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: 1, z: 1 } })).toBe(true)
    expect(f.orderQueue.length).toBe(5)
    expect(f.orderQueue[0].order).toEqual({ kind: 'move', point: { x: 1, z: 1 } })
    expect(f.orderQueue[4].order).toEqual({ kind: 'move', point: { x: 30, z: 0 } }) // oldest tail intact at 5
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: 2, z: 1 } })).toBe(true)
    expect(f.orderQueue.length, 'overflow never exceeds 5').toBe(5)
    expect(f.orderQueue.some(e => e.order.kind === 'move' && e.order.point.x === 30), 'oldest tail entry dropped').toBe(false)
  })

  it('hold interrupts the in-progress order immediately instead of queueing behind it (§8.8)', () => {
    const s = emptyMatch()
    const f = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: 0 } })
    applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: 2000, z: 0 } })
    stepTo(s, 30)
    expect(f.orderState).toBe('MOVING')
    applyCommand(s, { playerId: 0, kind: 'hold', unitIds: [f.id] })
    expect(f.orderQueue.length, 'the in-progress move is aborted, not pushed back').toBe(1)
    expect(f.orderQueue[0].order.kind).toBe('hold')
    expect(f.orderState, 'interrupt takes effect immediately').toBe('IDLE')
    const start = { ...f.pos }
    stepTo(s, 30)
    expect(distance(f.pos, start), 'unit parks (only settle-stop drift)').toBeLessThan(20)
  })
})
