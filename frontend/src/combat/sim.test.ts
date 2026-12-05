import { describe, expect, it } from 'vitest'
import { createMatch, deserializeState, serializeState, step } from './sim'
import { applyCommand } from './commands'
import { alive, applyDamage, spawnEntity } from './units'
import { distance } from './world'
import type { AirframeKind } from './airframes'
import type { Command, MatchState, PlayerId } from './types'

const SEED: MatchState['seed'] = [9, 9, 9, 9]
const freshMatch = (): MatchState => createMatch(SEED)

const kindsOf = (s: MatchState, owner: PlayerId, kind: AirframeKind) =>
  [...s.entities.values()].filter(e => e.owner === owner && e.kind === kind)

function scriptedRun(s: MatchState, log: Record<number, Command[]>, ticks: number): void {
  for (let t = 0; t < ticks; t++) step(s, log[t] ?? [])
}

const clashLog = (): Record<number, Command[]> => {
  const probe = freshMatch()
  return {
    10: [
      {
        playerId: 0,
        kind: 'attackMove',
        unitIds: [...kindsOf(probe, 0, 'fighterJet'), ...kindsOf(probe, 0, 'drone')].map(e => e.id),
        point: { x: 0, z: 900 },
      },
      {
        playerId: 1,
        kind: 'attackMove',
        unitIds: [...kindsOf(probe, 1, 'fighterJet'), ...kindsOf(probe, 1, 'drone')].map(e => e.id),
        point: { x: 0, z: -900 },
      },
    ],
  }
}

describe('sim (design.md §4/§11)', () => {
  it('same seed + same command log → identical serialized state (§11.1 determinism)', () => {
    const a = freshMatch()
    const b = freshMatch()
    const log = clashLog()
    scriptedRun(a, log, 600)
    scriptedRun(b, log, 600)
    expect(serializeState(a)).toBe(serializeState(b))
    // and the script actually left a mark: 60 s of frontal clash cost somebody something
    expect(serializeState(a)).not.toBe(serializeState(freshMatch()))
  })

  it('serialization round-trips and resumes identically', () => {
    const a = freshMatch()
    scriptedRun(a, clashLog(), 300)
    const b = deserializeState(serializeState(a))
    scriptedRun(a, clashLog(), 300)
    scriptedRun(b, clashLog(), 300)
    expect(serializeState(a)).toBe(serializeState(b))
  })

  it('builds the map layout per §7: bases, AA and symmetric starting forces', () => {
    const s = freshMatch()
    const airfield0 = [...s.entities.values()].find(e => e.kind === 'airfield' && e.owner === 0)!
    const airfield1 = [...s.entities.values()].find(e => e.kind === 'airfield' && e.owner === 1)!
    expect(airfield0.pos).toEqual({ x: 0, z: -1800 })
    expect(airfield1.pos).toEqual({ x: 0, z: 1800 })
    expect(airfield0.hp).toBe(1800)
    for (const kind of ['fighterJet', 'interceptor', 'helicopter', 'drone', 'awacs', 'ewJammer', 'stealthBomber'] as const) {
      expect(kindsOf(s, 0, kind).length, `player0 ${kind}`).toBeGreaterThanOrEqual(1)
      expect(kindsOf(s, 1, kind).length, `player1 ${kind}`).toBeGreaterThanOrEqual(1)
    }
  })

  it('moves a unit to its ordered point and idles out (§8.3)', () => {
    const s = freshMatch()
    const itc = [...s.entities.values()].find(e => e.owner === 0 && e.kind === 'interceptor')!
    applyCommand(s, { playerId: 0, kind: 'move', unitIds: [itc.id], point: { x: 1000, z: -800 } })
    for (let i = 0; i < 700; i++) step(s, [])
    expect(distance(itc.pos, { x: 1000, z: -800 })).toBeLessThan(15)
    expect(itc.orderState).toBe('IDLE')
    expect(itc.orderQueue.length).toBe(0)
  })

  it('engages a declared target only inside weapon range (§4.2)', () => {
    // Isolated duel so idle neighbors of the map layout can't join in. Fog era
    // (phase 3): a manual attack requires a detected target, so the foe rides
    // inside the fighter's 900 radar at 800 — still outside the 450 weapon.
    const duel = freshMatch()
    const f = spawnEntity(duel, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: -350 } })
    const foe = spawnEntity(duel, { owner: 1, kind: 'fighterJet', pos: { x: 800, z: -350 } })
    step(duel, []) // fog: one detection pass so the freshly spawned foe is visible
    applyCommand(duel, { playerId: 0, kind: 'attack', unitIds: [f.id], targetId: foe.id })
    for (let i = 0; i < 25; i++) step(duel, []) // ~2.5 s of closing: nothing hits from 800 units away
    expect(foe.hp).toBe(130)
    for (let i = 25; i < 500; i++) step(duel, [])
    // 30 dps × 1.0 kills the 130 HP foe shortly after closure (mutual attrition aside)
    expect(duel.entities.has(foe.id)).toBe(false)
    // the target is resolved: either the order popped, or §4.6's mutual kill
    // took the attacker down on the very same tick
    expect(f.orderQueue.length === 0 || !duel.entities.has(f.id)).toBe(true)
  })

  it('stealth bombers never auto-engage (§4.2)', () => {
    const s = freshMatch()
    const bomber = spawnEntity(s, { owner: 0, kind: 'stealthBomber', pos: { x: 460, z: -350 } })
    const aa = spawnEntity(s, { owner: 1, kind: 'aaBattery', pos: { x: 0, z: -350 } })
    // §5.2 exposure-rig: at the 0.3 baseline the AA only sees a bomber at 240,
    // so park it inside the 0.6 exposure row (480) but outside tail-gun reach
    bomber.exposedUntilTick = s.tick + 150 // "within 15 s of firing"
    for (let i = 0; i < 100; i++) step(s, [])
    expect(bomber.hp).toBeLessThan(90) // AA auto-targeted the exposed bomber
    expect(aa.hp).toBe(260) // ...and the bomber never fired back (no auto-engage, no tail gun at 460)
  })

  it('the tail gun returns fire at recent attackers within 250 m (§4.2)', () => {
    const s = freshMatch()
    const bomber = spawnEntity(s, { owner: 0, kind: 'stealthBomber', pos: { x: 0, z: -350 } })
    const foe = spawnEntity(s, { owner: 1, kind: 'fighterJet', pos: { x: 200, z: -350 } })
    for (let i = 0; i < 50; i++) step(s, [])
    expect(bomber.hp).toBeLessThan(90) // foe engaged it (900 × 0.3 = 270 ≥ 200)
    expect(foe.hp).toBeLessThan(130) // tail gun answered (6 dps × 1.0)
    expect(distance(bomber.pos, foe.pos)).toBeLessThan(300) // nobody left the neighborhood
  })

  it('weapons cannot fire through terrain (§5.2 gate on weapon LOS)', () => {
    const s = freshMatch()
    const shooter = spawnEntity(s, { owner: 0, kind: 'interceptor', pos: { x: 600, z: -300 } })
    const target = spawnEntity(s, { owner: 1, kind: 'fighterJet', pos: { x: 1100, z: -1000 } }) // 860 m: in range, behind ridge T2
    // Detection rig: LOS is blocked both ways on this axis, so the fog can never
    // legitimately see the target — the fire-phase LOS gate is what is under test.
    target.detectedBy = { 0: { untilTick: s.tick + 50, lastSeen: { pos: { x: 1100, z: -1000 }, heading: 0, aliveCount: 1 }, lastSeenTick: s.tick } }
    applyCommand(s, { playerId: 0, kind: 'attack', unitIds: [shooter.id], targetId: target.id })
    for (let i = 0; i < 60; i++) step(s, [])
    expect(target.hp).toBe(130)
    expect(shooter.hp).toBe(120)
    expect(shooter.orderState).toBe('ENGAGING')
  })

  it('idle airframes auto-engage intruders and hold position (§8.3)', () => {
    const s = freshMatch()
    const f0 = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: 0 } })
    const f1 = spawnEntity(s, { owner: 1, kind: 'fighterJet', pos: { x: 520, z: 0 } }) // inside 1.2 × 450 trigger
    const anchor = { ...f1.pos }
    for (let i = 0; i < 100; i++) step(s, [])
    expect(f1.hp).toBeLessThan(130)
    expect(f0.hp).toBeLessThan(130)
    expect(distance(f1.pos, anchor)).toBeLessThan(250) // engages from idle, never strays far (leash)
  })

  it('airfield destruction decides the match (§10.1)', () => {
    const s = freshMatch()
    expect(s.winner).toBeNull()
    const player0Airfield = [...s.entities.values()].find(e => e.kind === 'airfield' && e.owner === 0)!
    applyDamage(s, player0Airfield, 9999, 1)
    step(s, [])
    expect(s.winner).toBe(1)

    // player's own win
    const s2 = freshMatch()
    applyDamage(s2, [...s2.entities.values()].find(e => e.kind === 'airfield' && e.owner === 1)!, 9999, 1)
    step(s2, [])
    expect(s2.winner).toBe(0)

    // both gone on the same tick → draw
    const s3 = freshMatch()
    applyDamage(s3, [...s3.entities.values()].find(e => e.kind === 'airfield' && e.owner === 0)!, 9999, 1)
    applyDamage(s3, [...s3.entities.values()].find(e => e.kind === 'airfield' && e.owner === 1)!, 9999, 1)
    step(s3, [])
    expect(s3.winner).toBe('draw')
  })

  it('entities die and are removed with an event when destroyed in sim', () => {
    const s = freshMatch()
    const sq = [...s.entities.values()].find(e => e.kind === 'drone' && e.owner === 0)!
    applyDamage(s, sq, 240, 1) // wipe the squadron outright
    expect(alive(sq)).toBe(false)
    step(s, [])
    expect(s.entities.has(sq.id)).toBe(false)
    expect(s.events.some(ev => ev.type === 'entityDestroyed' && ev.id === sq.id)).toBe(true)
  })
})
