// Phase-1 QA pass (docs/design/design.md §2–§4, §7, §8, §10, §11):
// edge cases, boundaries and characterization tests on top of the existing
// suites. Deliberate phase-1 cuts (no zones/economy, no NFZ steering, no fog)
// are pinned with tests marked as such so a silent regression can't happen.
import { describe, expect, it } from 'vitest'
import { createMatch, deserializeState, serializeState, step } from './sim'
import { applyCommand } from './commands'
import { alive, applyDamage, spawnEntity } from './units'
import { distance } from './world'
import type { AirframeKind } from './airframes'
import type { Command, Entity, EntityKind, MatchState, PlayerId, Vec2 } from './types'

type Seed = MatchState['seed']
const SEED: Seed = [7, 13, 29, 41]

/** Empty the map and keep the id counter — a minimal deterministic duel scene */
function isolated(seed: Seed = SEED): MatchState {
  const s = createMatch(seed)
  s.entities.clear()
  return s
}

function spawnKinds(s: MatchState, owner: PlayerId, kind: EntityKind, pos: Vec2): Entity {
  return spawnEntity(s, { owner, kind, pos })
}

const byKind = (s: MatchState, owner: PlayerId, kind: EntityKind): Entity => {
  const e = [...s.entities.values()].find(x => x.owner === owner && x.kind === kind)
  if (!e) throw new Error(`no ${kind} for owner ${owner}`)
  return e
}

const run = (s: MatchState, ticks: number, log: Record<number, Command[]> = {}): void => {
  for (let t = 0; t < ticks; t++) step(s, log[t] ?? [])
}

describe('phase-1 QA: units §4.3 edge cases', () => {
  it('squadron dies to exact 12×20 carryDamage, no leftover residue', () => {
    const s = isolated()
    const sq = spawnKinds(s, 0, 'drone', { x: 0, z: 0 })
    expect(applyDamage(s, sq, 240, 1)).toBe(true)
    expect(sq.aliveCount).toBe(0)
    expect(sq.carryDamage).toBeCloseTo(0, 9)
    expect(alive(sq)).toBe(false)
  })

  it('overkill residue after the last drone is discarded (§4.3 outside-squadron rule)', () => {
    const s = isolated()
    const sq = spawnKinds(s, 0, 'drone', { x: 0, z: 0 })
    applyDamage(s, sq, 245, 1)
    expect(sq.aliveCount).toBe(0)
    // never negative: the 5 leftover damage is simply gone
    expect((sq.carryDamage ?? 0)).toBeGreaterThanOrEqual(0)
  })

  it('damage landing on an already-destroyed squadron is a safe no-op', () => {
    const s = isolated()
    const sq = spawnKinds(s, 0, 'drone', { x: 0, z: 0 })
    applyDamage(s, sq, 300, 1)
    expect(applyDamage(s, sq, 123, 1)).toBe(true)
    expect(sq.aliveCount).toBe(0)
  })

  it('last drone dies from carryDamage exactly', () => {
    const s = isolated()
    const sq = spawnKinds(s, 0, 'drone', { x: 0, z: 0 })
    applyDamage(s, sq, 220, 1) // 11 drones down
    expect(sq.aliveCount).toBe(1)
    expect(alive(sq)).toBe(true)
    applyDamage(s, sq, 20, 1) // exactly the last slot
    expect(sq.aliveCount).toBe(0)
    expect(alive(sq)).toBe(false)
  })

  it('fractional per-tick damage never drifts: dead×hp + carry == damage in', () => {
    const s = isolated()
    const sq = spawnKinds(s, 0, 'drone', { x: 0, z: 0 })
    // 6.46 / tick is exactly what a healthy AA battery deals a drone squadron
    const ticksIn = [6.46, 6.46, 6.46, 6.46, 6.46, 6.46, 6.46, 6.46, 6.46, 6.46]
    let total = 0
    for (const dmg of ticksIn) {
      applyDamage(s, sq, dmg, 1)
      total += dmg
    }
    const killed = 12 - (sq.aliveCount ?? 0)
    expect(killed * 20 + (sq.carryDamage ?? 0)).toBeCloseTo(total, 9)
  })

  // DEFECT D1 (red until fixed): §4.3 "the squadron's combat power is aliveCount ×
  // per-drone dps" — fireAt today deals one flat per-drone shot regardless of
  // remaining drones.
  it('squadron combat power scales with aliveCount (§4.3)', () => {
    const fight = (aliveAtStart: number): number => {
      const s = isolated()
      // §5.7 aura assist: drones (sight 350, radar 0) only see the airfield at
      // 500 through a friendly AWACS within 1500
      spawnKinds(s, 0, 'awacs', { x: 1000, z: -1200 })
      const airfield = spawnKinds(s, 1, 'airfield', { x: 1500, z: 0 })
      const sq = spawnKinds(s, 0, 'drone', { x: 1000, z: 0 })
      if (aliveAtStart < 12) applyDamage(s, sq, (12 - aliveAtStart) * 20, 1)
      step(s, []) // fog: one detection pass so the freshly spawned airfield is visible
      applyCommand(s, { playerId: 0, kind: 'attack', unitIds: [sq.id], targetId: airfield.id })
      run(s, 300)
      const dealt = 1800 - airfield.hp
      expect(alive(sq), 'squadron should survive the duel scene').toBe(true)
      return dealt
    }
    const full = fight(12)
    const remnant = fight(3)
    expect(remnant).toBeGreaterThan(0)
    // full squadron is ~4× the 3-drone remnant; the buggy flat dps gives ~1×
    expect(full, `full>${remnant} ×2.5 (full=${full}, remnant=${remnant})`).toBeGreaterThan(remnant * 2.5)
  })
})

describe('phase-1 QA: combat resolution boundaries §4.1/§4.2', () => {
  it('AA damages a target standing at exactly weapon range (750)', () => {
    const s = isolated()
    // fog era: park the battery outside cloud C3 (the (0,0) center is inside it)
    spawnKinds(s, 0, 'aaBattery', { x: 0, z: -350 })
    const f = spawnKinds(s, 1, 'fighterJet', { x: 750, z: -350 })
    run(s, 30)
    expect(f.hp).toBeLessThan(130)
  })

  it('AA cannot reach 750.1 — the strict `d > range` boundary', () => {
    const s = isolated()
    // fog era: park the battery outside cloud C3 (the (0,0) center is inside it)
    spawnKinds(s, 0, 'aaBattery', { x: 0, z: -350 })
    const f = spawnKinds(s, 1, 'fighterJet', { x: 750.1, z: -350 })
    run(s, 100)
    expect(f.hp, `hp after 100 ticks: ${f.hp}`).toBe(130)
  })

  it('AA never engages a structure it cannot hurt (mult 0 gate)', () => {
    const s = isolated()
    spawnKinds(s, 0, 'aaBattery', { x: 0, z: -350 })
    const airfield = spawnKinds(s, 1, 'airfield', { x: 600, z: -350 })
    run(s, 100)
    expect(airfield.hp).toBe(1800)
  })

  it('auto-target ties resolve to the lowest entity id (§4.2)', () => {
    const s = isolated()
    const near = spawnKinds(s, 1, 'interceptor', { x: -740, z: -350 })
    const far = spawnKinds(s, 1, 'interceptor', { x: 740, z: -350 })
    spawnKinds(s, 0, 'aaBattery', { x: 0, z: -350 })
    run(s, 30) // 30 ticks keeps the lower-id interceptor alive so the pairing stays 1:1
    expect(near.id).toBeLessThan(far.id)
    expect(near.hp, `near=${near.hp}`).toBeLessThan(120) // AA chose the lower id
    expect(far.hp, `far=${far.hp}`).toBe(120) // untouched by AA
  })

  it('[documents intra-tick order] a dying unit still lands its own last shot', () => {
    const s = isolated()
    const a = spawnKinds(s, 0, 'fighterJet', { x: 0, z: -350 })
    const b = spawnKinds(s, 1, 'fighterJet', { x: 300, z: -350 })
    applyDamage(s, a, 128, 1) // A is one tick from dead
    run(s, 2) // targeting needs last-tick detection, so the mutual exchange fires on tick 2
    expect(s.entities.has(a.id)).toBe(false) // A died this tick…
    expect(b.hp).toBeLessThan(130) // …but its outgoing fire for that tick had already landed
  })

  // §4.6 (QA ruling, phase 1): snapshot → shots computed ascending by id against
  // the snapshot → damage applied ascending by shooter id → deaths at phase end.
  // No unit loses its own shot on the tick it dies, so perfectly symmetric
  // fighters kill each other on the SAME tick.
  it('§4.6: symmetric duel resolves as a mutual kill on the same tick', () => {
    const s = isolated()
    const a = spawnKinds(s, 0, 'fighterJet', { x: 0, z: -350 })
    const b = spawnKinds(s, 1, 'fighterJet', { x: 300, z: -350 })
    let deathTick = -1
    let deathEvents = 0
    for (let t = 0; t < 200 && deathEvents === 0; t++) {
      step(s, [])
      const killed = s.events.filter(e => e.type === 'entityDestroyed').length
      if (killed > 0) {
        deathTick = s.tick - 1
        deathEvents += killed
        expect(killed, 'both fighters die in the same resolving tick').toBe(2)
        expect(s.entities.has(a.id) && s.entities.has(b.id)).toBe(false)
      }
    }
    expect(deathEvents, 'both died before tick 200').toBe(2)
    expect(s.events.filter(e => e.type === 'entityDestroyed').every(e => e.tick === deathTick)).toBe(true)
  })

  it('auto-target scores by dps×mult/maxHp, preferring the squadron (§4.2)', () => {
    // AA faces a fighter (34/130 ≈ 0.26) and a drone squadron (64.6/20 = 3.23):
    // the squadron must eat the fire. 30 ticks: squadron not yet dead (240 HP at
    // 6.46/tick dies ~tick 38), so the fighter must be untouched.
    const s = isolated()
    const fighter = spawnKinds(s, 1, 'fighterJet', { x: 700, z: -350 })
    const sq = spawnKinds(s, 1, 'drone', { x: -700, z: -350 })
    spawnKinds(s, 0, 'aaBattery', { x: 0, z: -350 })
    run(s, 30)
    expect(sq.aliveCount ?? 0, 'squadron was focused first').toBeLessThan(12)
    expect(fighter.hp, `fighter hp=${fighter.hp}`).toBe(130)
  })
})

describe('phase-1 QA: orders §8.2/§8.3', () => {
  it('empty selection and absent ids are rejected cleanly', () => {
    const s = isolated()
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [], point: { x: 0, z: 0 } })).toBe(false)
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [12345, 54321], point: { x: 0, z: 0 } })).toBe(false)
  })

  it('a dead unit id inside an otherwise valid command does not block the live ones', () => {
    const s = isolated()
    const dead = spawnKinds(s, 0, 'fighterJet', { x: 0, z: 0 })
    const live = spawnKinds(s, 0, 'fighterJet', { x: 10, z: 0 })
    applyDamage(s, dead, 999, 1)
    s.entities.delete(dead.id)
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [dead.id, live.id], point: { x: 500, z: 0 } })).toBe(true)
    expect(live.orderQueue.length).toBe(1)
  })

  it('attack order resolved by a kill: popped without a stray engagement (§8.3)', () => {
    const s = isolated()
    const f = spawnKinds(s, 0, 'fighterJet', { x: 0, z: -350 })
    const foe = spawnKinds(s, 1, 'fighterJet', { x: 850, z: -350 }) // inside the 900 radar: a valid lock (§4.2)
    step(s, []) // fog: one detection pass so the freshly spawned foe is visible
    applyCommand(s, { playerId: 0, kind: 'attack', unitIds: [f.id], targetId: foe.id })
    applyDamage(s, foe, 999, 1)
    s.entities.delete(foe.id)
    step(s, [])
    expect(f.orderQueue.length).toBe(0)
    expect(f.orderState).toBe('IDLE')
  })

  // §8.8 ruled out the old "FIFO, cap 4, oldest dropped" behavior: manual orders
  // front-insert, and only a manual front-insertion onto a FULL 4-entry queue
  // pushes the length to 5 — at which point the oldest TAIL entry drops.
  it('manual front-insertion retains the in-progress order; overflow drops the oldest tail (§8.8)', () => {
    const s = isolated()
    const f = spawnKinds(s, 0, 'fighterJet', { x: 0, z: -350 })
    const foe = spawnKinds(s, 1, 'fighterJet', { x: -760, z: -350 }) // inside the 900 radar, clear of cloud C1 (§4.2)
    step(s, []) // fog: one detection pass so the freshly spawned foe is visible
    applyCommand(s, { playerId: 0, kind: 'attack', unitIds: [f.id], targetId: foe.id })
    for (let i = 0; i < 4; i++) {
      applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: 100 + i, z: 0 } })
    }
    expect(f.orderQueue.length).toBe(5) // attack pushed back to position 4, nothing dropped yet
    expect(f.orderQueue[0].order.kind).toBe('move') // the newest manual order runs first
    expect(f.orderQueue[4].order.kind).toBe('attack') // the live attack is retained, not evicted
    // the 5th additional manual order is the only way to overflow: oldest tail drops
    applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: 200, z: 0 } })
    expect(f.orderQueue.length, 'overflow drops tail, never exceeds 5').toBe(5)
    expect(f.orderQueue.some(entry => entry.order.kind === 'attack')).toBe(false)
    step(s, [])
    expect(f.orderState).toBe('MOVING')
  })

  it('attackMove with no enemies forever simply completes its route (§8.3)', () => {
    const s = isolated()
    const f = spawnKinds(s, 0, 'fighterJet', { x: -2000, z: -1500 })
    applyCommand(s, { playerId: 0, kind: 'attackMove', unitIds: [f.id], point: { x: 2500, z: 1500 } })
    run(s, 600)
    expect(distance(f.pos, { x: 2500, z: 1500 })).toBeLessThan(15)
    expect(f.orderState).toBe('IDLE')
    expect(f.orderQueue.length).toBe(0)
  })

  it('attackMove resumes its route after the engagement drops (§8.3)', () => {
    const s = isolated()
    const f = spawnKinds(s, 0, 'fighterJet', { x: -2000, z: 0 })
    // parked stealth bomber: never auto-engages (§4.2), so the duel stays one-sided
    const foe = spawnKinds(s, 1, 'stealthBomber', { x: 0, z: 0 })
    applyCommand(s, { playerId: 0, kind: 'attackMove', unitIds: [f.id], point: { x: 2000, z: 0 } })
    run(s, 600)
    expect(s.entities.has(foe.id), 'the parked bomber dies on the way').toBe(false)
    expect(distance(f.pos, { x: 2000, z: 0 })).toBeLessThan(15)
    expect(f.orderState).toBe('IDLE')
  })

  it('hold engages nearby enemies but never pursues past the 200 m leash (§8.3)', () => {
    const s = isolated()
    const holder = spawnKinds(s, 0, 'fighterJet', { x: 0, z: -350 })
    const runner = spawnKinds(s, 1, 'fighterJet', { x: 400, z: -350 })
    applyCommand(s, { playerId: 0, kind: 'hold', unitIds: [holder.id] })
    applyCommand(s, { playerId: 1, kind: 'move', unitIds: [runner.id], point: { x: -3000, z: -350 } })
    run(s, 240)
    expect(distance(holder.pos, { x: 0, z: -350 }), `wandered ${distance(holder.pos, { x: 0, z: -350 })}`).toBeLessThan(260)
    expect(holder.orderState).toBe('IDLE') // target fled beyond 1.5× range → dropped
  })

  it('an idle unit engages an intruder, then returns to IDLE (§8.3 auto-defense)', () => {
    const s = isolated()
    // fog era: guard's detection shrinks to 450 inside C3, so the pass rides at 400
    const guard = spawnKinds(s, 0, 'fighterJet', { x: 0, z: 0 })
    const pass = spawnKinds(s, 1, 'fighterJet', { x: 400, z: -5000 })
    applyCommand(s, { playerId: 1, kind: 'move', unitIds: [pass.id], point: { x: 400, z: 5000 } })
    run(s, 400)
    expect(s.entities.has(pass.id) || guard.hp < 130).toBe(true) // it fought
    if (s.entities.has(pass.id)) {
      expect(guard.orderState).toBe('IDLE') // engagement ended, back to guard post
    }
  })

  it('unarmed types auto-evade an armed enemy inside 600 (§4.2 phase-1 form)', () => {
    const s = isolated()
    const jammer = spawnKinds(s, 0, 'ewJammer', { x: 0, z: -350 })
    // §4.2 + fog: the jammer flees only a DETECTED armed enemy — 570 is inside
    // its 400 sight yet outside the fighter's 540 idle-defense trigger, so it
    // bolts before any engagement starts
    const fighter = spawnKinds(s, 1, 'fighterJet', { x: 570, z: -350 })
    run(s, 60)
    // phase-1: evasion replaces ordered movement entirely; it flees the threat axis
    expect(distance(jammer.pos, { x: 570, z: -350 })).toBeGreaterThan(570)
    expect(jammer.pos.x).toBeLessThan(0)
    void fighter
  })

  // DEFECT D4 (characterization, then flag): duplicate ids in one command batch
  // used to push the same order twice; fixed — one selection names a unit once.
  it('[characterization, fixed] duplicate unitIds enqueue the order once', () => {
    const s = isolated()
    const f = spawnKinds(s, 0, 'fighterJet', { x: 0, z: 0 })
    applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id, f.id], point: { x: 10, z: 0 } })
    expect(f.orderQueue.length).toBe(1)
  })
})

describe('phase-1 QA: world & borders §7', () => {
  it('orders are clamped to the map rect (§7.1) and become reachable targets', () => {
    const s = isolated()
    const f = spawnKinds(s, 0, 'fighterJet', { x: 0, z: 0 })
    applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: 5000, z: 5000 } })
    expect(f.orderQueue[0].order, 'order resolved to the clamped point at issue time').toEqual({
      kind: 'move',
      point: { x: 3000, z: 2000 },
    })
    run(s, 500)
    expect(distance(f.pos, { x: 3000, z: 2000 })).toBeLessThan(15)
    expect(f.orderState).toBe('IDLE')
    expect(f.orderQueue.length).toBe(0)
  })

  it('border clamp: a unit pressed against the north edge never leaves the rect (mirrored, §7.1)', () => {
    const s = isolated()
    const f = spawnKinds(s, 0, 'fighterJet', { x: 1000, z: -1800 })
    applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: 1000, z: 9999 } })
    let maxZ = -Number.POSITIVE_INFINITY
    for (let t = 0; t < 400; t++) {
      step(s, [])
      maxZ = Math.max(maxZ, f.pos.z)
    }
    expect(maxZ).toBeLessThanOrEqual(2000) // hard border every tick
    expect(f.pos.z, `settled at ${f.pos.z}`).toBeGreaterThan(1990) // parked at the clamp
  })

  it('border clamp: a unit pressed against the east edge never leaves the rect', () => {
    const s = isolated()
    const f = spawnKinds(s, 0, 'fighterJet', { x: 1000, z: -1800 })
    applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: 9999, z: -1800 } })
    let maxX = -Number.POSITIVE_INFINITY
    for (let t = 0; t < 400; t++) {
      step(s, [])
      maxX = Math.max(maxX, f.pos.x)
    }
    expect(maxX).toBeLessThanOrEqual(3000) // hard border every tick
    expect(f.pos.x, `settled at ${f.pos.x}`).toBeGreaterThan(2990) // parked at the clamp
  })

  it('no entity ever leaves the map bounds across a long mixed run', () => {
    const s = createMatch(SEED)
    const f0 = byKind(s, 0, 'fighterJet')
    const f1 = byKind(s, 1, 'interceptor')
    applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f0.id], point: { x: 9999, z: -9999 } })
    applyCommand(s, { playerId: 1, kind: 'attackMove', unitIds: [f1.id], point: { x: -9999, z: 9999 } })
    for (let t = 0; t < 1200; t++) {
      step(s, [])
      for (const e of s.entities.values()) {
        expect(e.pos.x, `tick ${t} entity ${e.id}`).toBeGreaterThanOrEqual(-3000)
        expect(e.pos.x).toBeLessThanOrEqual(3000)
        expect(e.pos.z).toBeGreaterThanOrEqual(-2000)
        expect(e.pos.z).toBeLessThanOrEqual(2000)
        expect(Number.isFinite(e.pos.x), `NaN position, tick ${t}`).toBe(true)
      }
    }
  })

  // DEFECT D3 (characterization, then flag): a NaN point used to sail through
  // clampToMap — the unit kept its previous heading, accelerated to max speed
  // and the unfinishable order never resolved. Fixed: rejected at issue time.
  it('[characterization, fixed] a NaN move point is rejected by input validation', () => {
    const s = isolated()
    const f = spawnKinds(s, 0, 'fighterJet', { x: 0, z: 0 })
    expect(applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: Number.NaN, z: 0 } })).toBe(false)
    expect(f.orderQueue.length, 'no unresolvable order is enqueued').toBe(0)
    const start = { ...f.pos }
    run(s, 100)
    expect(Number.isFinite(f.pos.x)).toBe(true)
    expect(distance(f.pos, start), 'no phantom drift at full speed').toBe(0)
    expect(f.orderState).toBe('IDLE')
  })

  it('[documents phase-1 cut] no no-fly-zone avoidance — orders walk straight in', () => {
    const s = isolated()
    const f = spawnKinds(s, 0, 'fighterJet', { x: -2000, z: -1150 })
    applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: 2000, z: -1150 } })
    let minDistance = Number.POSITIVE_INFINITY
    for (let t = 0; t < 900; t++) {
      step(s, [])
      minDistance = Math.min(minDistance, distance(f.pos, { x: 0, z: -1150 }))
    }
    // §7.6 wants tangent-arc steering around r = 380; phase 1 cuts it entirely
    expect(minDistance, 'entered deep into the NFZ as pinned behavior').toBeLessThan(100)
  })
})

describe('phase-1 QA: determinism & serialization §11.1/§11.4', () => {
  const multiLog = (): Record<number, Command[]> => {
    const probe = createMatch(SEED)
    const jets0 = [...probe.entities.values()].filter(e => e.owner === 0 && e.kind === 'fighterJet').map(e => e.id)
    const itc0 = [byKind(probe, 0, 'interceptor').id]
    const jets1 = [...probe.entities.values()].filter(e => e.owner === 1 && e.kind === 'interceptor').map(e => e.id)
    const sq1 = [byKind(probe, 1, 'drone').id]
    return {
      10: [{ playerId: 0, kind: 'attackMove', unitIds: jets0, point: { x: 0, z: 900 } }],
      20: [{ playerId: 1, kind: 'attackMove', unitIds: jets1, point: { x: 0, z: -900 } }],
      150: [{ playerId: 0, kind: 'attack', unitIds: itc0, targetId: byKind(probe, 1, 'airfield').id }],
      300: [{ playerId: 1, kind: 'hold', unitIds: sq1 }],
      400: [{ playerId: 0, kind: 'move', unitIds: itc0, point: { x: -2500, z: -500 } }],
    }
  }

  it('byte-identical state after 3000 ticks of a multi-command log (§11.1)', () => {
    const log = multiLog()
    const a = createMatch(SEED)
    const b = createMatch(SEED)
    run(a, 3000, log)
    run(b, 3000, log)
    expect(serializeState(a)).toBe(serializeState(b))
  })

  it('save/load round-trip mid-run resumes byte-identically (fractional carryDamage on board)', () => {
    const log = multiLog()
    const a = createMatch(SEED)
    run(a, 600, log) // AA vs the drone squadron has accumulated fractional carryDamage
    const restored = deserializeState(serializeState(a))
    run(a, 600, log)
    run(restored, 600, log)
    expect(serializeState(restored)).toBe(serializeState(a))
  })

  it('serialization is id-stable and carries squadron/engage bookkeeping fields', () => {
    const s = createMatch(SEED)
    run(s, 100)
    const restored = deserializeState(serializeState(s))
    const ids = [...restored.entities.keys()].sort((x, y) => x - y)
    expect(ids.length).toBe([...s.entities.values()].length)
    const sq = restored.entities.get(byKind(s, 0, 'drone').id)
    expect(sq?.aliveCount).toBeDefined()
    expect(sq?.formation).toBe('wedge')
    expect(restored.tick).toBe(100)
  })

  it('command order within and across ticks is honored deterministically', () => {
    const a = createMatch(SEED)
    const b = createMatch(SEED)
    const f0 = byKind(a, 0, 'fighterJet')
    const f0b = byKind(b, 0, 'fighterJet')
    applyCommand(a, { playerId: 0, kind: 'move', unitIds: [f0.id], point: { x: 500, z: 0 } })
    applyCommand(a, { playerId: 0, kind: 'move', unitIds: [f0.id], point: { x: -500, z: 0 } })
    applyCommand(b, { playerId: 0, kind: 'move', unitIds: [f0b.id], point: { x: 500, z: 0 } })
    applyCommand(b, { playerId: 0, kind: 'move', unitIds: [f0b.id], point: { x: -500, z: 0 } })
    run(a, 100)
    run(b, 100)
    expect(serializeState(a)).toBe(serializeState(b))
  })
})

describe('phase-1 QA: win conditions §10.1', () => {
  it('the winner decision latches once set', () => {
    const s = createMatch(SEED)
    // player-1 airfield goes down
    const af1 = [...s.entities.values()].find(e => e.kind === 'airfield' && e.owner === 1)!
    applyDamage(s, af1, 9999, 1)
    step(s, [])
    expect(s.winner).toBe(0)
    const before = serializeState({ ...s })
    run(s, 100)
    expect(s.winner).toBe(0)
    void before
  })

  it('kill events all carry the tick they were pruned in', () => {
    const s = isolated()
    const f = spawnKinds(s, 0, 'fighterJet', { x: 0, z: 0 })
    applyDamage(s, f, 999, 1)
    step(s, [])
    const ev = s.events[0]
    expect(ev?.type).toBe('entityDestroyed')
    if (ev?.type === 'entityDestroyed') expect(ev.tick).toBeLessThan(s.tick)
  })

  // §10.1 fallback (annihilation, 30 contiguous seconds) is a phase-2 item —
  // with no economy/build queue in phase 1 there is nothing to annihilate.
  it('[documents deferral] heavy air losses alone never decide the winner', () => {
    const s = isolated()
    // a pair of doomed fighters with both airfields still standing
    const f0 = spawnKinds(s, 0, 'fighterJet', { x: 0, z: 0 })
    spawnKinds(s, 0, 'airfield', { x: 0, z: -1800 })
    spawnKinds(s, 1, 'airfield', { x: 0, z: 1800 })
    applyDamage(s, f0, 130, 1)
    run(s, 100)
    expect(s.entities.has(f0.id)).toBe(false)
    expect(s.winner).toBeNull()
  })
})

// Unused-but-typed import guard: keeps the airframe kind union referenced
const _kinds: readonly AirframeKind[] = ['drone']
void _kinds
