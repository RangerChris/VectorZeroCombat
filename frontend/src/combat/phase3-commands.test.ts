// Phase 3: the §8.1 order additions (retreat §8.7, strikeRun §4.5, setFormation
// §8.4), §5.6 ghost interaction rules, and §11.4 serialization of the new state.
import { describe, expect, it } from 'vitest'
import { createMatch, deserializeState, serializeState, step, spawnEntity } from './sim'
import { applyCommand } from './commands'
import { updateDetection, visibilityOf } from './detection'
import { applyDamage } from './units'
import { AIRFIELD_POS, ZONES, distance } from './world'
import type { Formation, MatchState, PlayerId } from './types'

const arena = (): MatchState => {
  const s = createMatch([9, 2, 7, 5])
  s.entities.clear()
  return s
}

const run = (s: MatchState, ticks: number): void => {
  for (let t = 0; t < ticks; t++) step(s, [])
}

const first = (s: MatchState, owner: PlayerId, kind: Parameters<typeof spawnEntity>[1]['kind']) =>
  [...s.entities.values()].find(e => e.owner === owner && e.kind === kind)!

describe('§8.7 retreat', () => {
  it('flies to the own airfield pad, docks, and stays docked until a new order', () => {
    const s = arena()
    const f = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: 1400 } })
    spawnEntity(s, { owner: 0, kind: 'airfield', pos: { x: 0, z: -1800 } })
    applyCommand(s, { playerId: 0, kind: 'retreat', unitIds: [f.id] })
    run(s, 1) // the state machine flips on the first order tick
    expect(f.orderState).toBe('RETREATING')
    for (let t = 0; t < 700 && !f.retreatDocked; t++) step(s, [])
    expect(f.retreatDocked).toBe(true)
    expect(f.orderState).toBe('DOCKED')
    expect(distance(f.pos, AIRFIELD_POS[0])).toBeLessThanOrEqual(250) // docked inside the pad radius
    // docked units remain entities: they still count for §10.1 (docked counts
    // as an airframe), but hold no zones (§7.4: airborne, non-docked)
    const before = serializeState(s)
    applyCommand(s, { playerId: 0, kind: 'move', unitIds: [f.id], point: { x: 500, z: -350 } })
    expect(f.retreatDocked).toBeUndefined() // a new order ends the §8.7 dock
    expect(serializeState(s)).not.toBe(before)
  })

  it('retreat-docked units are excluded from §7.4 presence (docked = not airborne)', () => {
    const s = arena()
    const sq = spawnEntity(s, { owner: 0, kind: 'drone', pos: { x: -1600, z: 0 } })
    s.tick = 450 // §10.2: capture runs past the grace
    spawnEntity(s, { owner: 0, kind: 'airfield', pos: { x: 0, z: -1800 } })
    sq.retreatDocked = true
    run(s, 2)
    const w = s.zones[ZONES.findIndex(z => z.id === 'W')]
    expect(w.holds[0]).toBe(false)
    sq.retreatDocked = true // keep it parked next tick as well
    const docked = s.tick
    void docked
    sq.retreatDocked = undefined
    run(s, 2)
    expect(s.zones[ZONES.findIndex(z => z.id === 'W')].holds[0]).toBe(true)
  })

  it('the §8.7 arrival rule docks inside the pad radius, and retreat interrupts the current order', () => {
    const s = arena()
    const f = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 2000, z: 0 } })
    const bomber = spawnEntity(s, { owner: 1, kind: 'stealthBomber', pos: { x: 300, z: -350 } })
    bomber.exposedUntilTick = Number.MAX_SAFE_INTEGER // rig: a visible target for the auto-defense
    applyCommand(s, { playerId: 0, kind: 'attackMove', unitIds: [f.id], point: { x: 1000, z: 0 } })
    run(s, 10)
    applyCommand(s, { playerId: 0, kind: 'retreat', unitIds: [f.id] })
    expect(f.orderQueue.length).toBe(1) // §8.8: the interrupting retreat aborted the route outright
    expect(f.orderQueue[0].order.kind).toBe('retreat')
    for (let t = 0; t < 1600 && !f.retreatDocked; t++) step(s, [])
    expect(f.retreatDocked).toBe(true)
  })
})

describe('§8.4 formation control', () => {
  it('setFormation accepts the four keys on a squadron and applies them at once', () => {
    const s = arena()
    const sq = spawnEntity(s, { owner: 0, kind: 'drone', pos: { x: 0, z: -350 } })
    for (const formation of ['wedge', 'line', 'echelon', 'ball'] as const) {
      expect(applyCommand(s, { playerId: 0, kind: 'setFormation', unitIds: [sq.id], formation })).toBe(true)
      expect(sq.formation).toBe(formation)
    }
  })

  it('rejects formations off the §8.4 key list, unknown payloads, and non-squadrons', () => {
    const s = arena()
    const sq = spawnEntity(s, { owner: 0, kind: 'drone', pos: { x: 0, z: -350 } })
    const f = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 100, z: -350 } })
    expect(applyCommand(s, { playerId: 0, kind: 'setFormation', unitIds: [sq.id] })).toBe(false)
    expect(applyCommand(s, { playerId: 0, kind: 'setFormation', unitIds: [sq.id], formation: 'phalanx' as Formation })).toBe(false)
    expect(sq.formation).toBe('wedge') // untouched by the invalid keys
    expect(applyCommand(s, { playerId: 0, kind: 'setFormation', unitIds: [f.id], formation: 'line' })).toBe(false)
    expect(f.formation).toBeUndefined()
  })
})

describe('§8.1 order validation (phase 3 additions)', () => {
  it('strikeRun is stealth-bomber-only and takes an enemy structure or a point', () => {
    const s = arena()
    const bomber = spawnEntity(s, { owner: 0, kind: 'stealthBomber', pos: { x: 0, z: -350 } })
    const f = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 10, z: -350 } })
    const aa = spawnEntity(s, { owner: 1, kind: 'aaBattery', pos: { x: 1400, z: -350 } })
    const foeJet = spawnEntity(s, { owner: 1, kind: 'fighterJet', pos: { x: 800, z: 1200 } })
    expect(applyCommand(s, { playerId: 0, kind: 'strikeRun', unitIds: [f.id], targetId: aa.id })).toBe(false)
    expect(applyCommand(s, { playerId: 0, kind: 'strikeRun', unitIds: [bomber.id], targetId: foeJet.id })).toBe(false) // air target: §4.5 wants structures
    expect(applyCommand(s, { playerId: 0, kind: 'strikeRun', unitIds: [bomber.id], targetId: aa.id })).toBe(true)
    expect(bomber.orderQueue[0].order).toEqual({ kind: 'strikeRun', targetId: aa.id })
    expect(applyCommand(s, { playerId: 0, kind: 'strikeRun', unitIds: [bomber.id], point: { x: 999, z: 123 } })).toBe(true)
    expect(bomber.orderQueue[0].order).toEqual({ kind: 'strikeRun', point: { x: 999, z: 123 } })
    expect(applyCommand(s, { playerId: 0, kind: 'strikeRun', unitIds: [bomber.id], targetId: 12345 })).toBe(false)
    expect(applyCommand(s, { playerId: 0, kind: 'strikeRun', unitIds: [bomber.id], point: { x: 10, z: Number.NaN } })).toBe(false)
    void f
    void foeJet
  })

  it('retreat is a universal controllable order (even for the unarmed, §8.1)', () => {
    const s = arena()
    const awacs = spawnEntity(s, { owner: 0, kind: 'awacs', pos: { x: 0, z: -350 } })
    const sq = spawnEntity(s, { owner: 0, kind: 'drone', pos: { x: 10, z: -350 } })
    const bomber = spawnEntity(s, { owner: 0, kind: 'stealthBomber', pos: { x: 20, z: -350 } })
    expect(applyCommand(s, { playerId: 0, kind: 'retreat', unitIds: [awacs.id, sq.id, bomber.id] })).toBe(true)
    expect(awacs.orderQueue[0].order.kind).toBe('retreat')
    expect(sq.orderQueue[0].order.kind).toBe('retreat')
    expect(bomber.orderQueue[0].order.kind).toBe('retreat')
  })
})

describe('§5.6 ghost interaction', () => {
  it('an attack against a ghost routes to its last-seen position as an attackMove', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'radarStation', pos: { x: 0, z: -350 } })
    const foe = spawnEntity(s, { owner: 1, kind: 'fighterJet', pos: { x: 2400, z: -350 } })
    updateDetection(s)
    foe.pos = { x: 3000, z: 900 } // slips away
    s.tick += 100 // the 5 s hysteresis lapses: ghost
    updateDetection(s)
    expect(visibilityOf(foe, 0, s.tick)).toBe('GHOST')
    const f = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: 0 } })
    expect(applyCommand(s, { playerId: 0, kind: 'attack', unitIds: [f.id], targetId: foe.id })).toBe(true)
    expect(f.orderQueue[0].order, '§5.6: attack on a ghost routes as attackMove to the last-seen point').toEqual({
      kind: 'attackMove',
      point: { x: 2400, z: -350 },
    })
  })

  it('an attack against a never-detected unit is rejected (no interaction with hidden units)', () => {
    const s = arena()
    const foe = spawnEntity(s, { owner: 1, kind: 'fighterJet', pos: { x: 2900, z: 1000 } })
    const f = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: 0 } })
    expect(applyCommand(s, { playerId: 0, kind: 'attack', unitIds: [f.id], targetId: foe.id })).toBe(false)
    expect(f.orderQueue.length).toBe(0)
  })
})

describe('§11.4 serialization of the phase-3 state', () => {
  it('round-trips ghost timers, bombs, wrecks and exposure, then resumes byte-identically', () => {
    const build = (): MatchState => {
      const s = arena()
      // discovered-then-lost enemy → ghost info on the entity
      spawnEntity(s, { owner: 0, kind: 'radarStation', pos: { x: 0, z: -350 } })
      const foe = spawnEntity(s, { owner: 1, kind: 'fighterJet', pos: { x: 2400, z: -350 } })
      updateDetection(s)
      foe.pos = { x: 3000, z: 900 }
      s.tick += 100
      updateDetection(s)
      // discovered structure → then killed → wreck marker
      const aa = spawnEntity(s, { owner: 1, kind: 'aaBattery', pos: { x: 1000, z: -350 } })
      updateDetection(s)
      applyDamage(s, aa, 999, 0)
      run(s, 1)
      // a bomber mid-strike with a bomb in flight and exposure on the clock
      const bomber = spawnEntity(s, { owner: 0, kind: 'stealthBomber', pos: { x: 0, z: -1850 } })
      applyCommand(s, { playerId: 0, kind: 'strikeRun', unitIds: [bomber.id], point: { x: 2500, z: -1850 } })
      for (let t = 0; t < 400 && s.bombs.length === 0; t++) step(s, [])
      return s
    }
    const a = build()
    expect(a.bombs.length).toBe(1) // mid-flight snapshot point
    const snap = serializeState(a)
    const restored = deserializeState(snap)
    expect(serializeState(restored)).toBe(snap)
    const foeA = [...a.entities.values()].find(e => e.kind === 'fighterJet' && e.owner === 1)!
    expect(restored.entities.get(foeA.id)?.detectedBy?.[0]).toBeDefined() // ghost info rides along
    expect(restored.bombs).toEqual(a.bombs)
    expect(restored.wrecks.length).toBe(1)
    const bomberA = [...a.entities.values()].find(e => e.kind === 'stealthBomber')!
    const bomberR = restored.entities.get(bomberA.id)!
    expect(bomberR.exposedUntilTick).toBe(bomberA.exposedUntilTick)
    expect(bomberR.lastBombTick).toBe(bomberA.lastBombTick)
    run(a, 120)
    run(restored, 120)
    expect(serializeState(restored)).toBe(serializeState(a))
  })

  it('a docked-and-retreating state round-trips (§8.7 + §10.1 docked-counts)', () => {
    const build = (): MatchState => {
      const s = arena()
      const f = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: 1400 } })
      applyCommand(s, { playerId: 0, kind: 'retreat', unitIds: [f.id] })
      for (let t = 0; t < 700 && !f.retreatDocked; t++) step(s, [])
      return s
    }
    const a = build()
    const restored = deserializeState(serializeState(a))
    expect(restored.entities.get(first(a, 0, 'fighterJet').id)?.retreatDocked).toBe(true)
    run(a, 100)
    run(restored, 100)
    expect(serializeState(restored)).toBe(serializeState(a))
  })
})
