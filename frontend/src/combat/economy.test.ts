// Phase-2: economy (§6), zone capture (§7.2/§7.4), builds (§2.2/§6.2),
// annihilation fallback (§10.1) and serialization of the new state (§11.4).
import { describe, expect, it } from 'vitest'
import { createMatch, deserializeState, serializeState, step, spawnEntity } from './sim'
import { enqueueBuild, incomeRate, tickAnnihilation, TRICKLE } from './economy'
import { applyCommand } from './commands'
import { applyDamage, isStructure } from './units'
import { AIRFIELD_POS, DT, STRUCTURE_SLOTS } from './world'
import type { AiDifficulty, BuildKind, MatchState, PlayerId } from './types'

type Seed = MatchState['seed']
const SEED: Seed = [5, 17, 3, 29]

/** Starter airframes removed, structures kept — airfield build slots still exist.
 * Economy pins need a silent player 1: pass a difficulty ('off' = test rig). */
function isolated(seed: Seed = SEED, difficulty: AiDifficulty = 'off'): MatchState {
  const s = createMatch(seed, { difficulty })
  for (const e of [...s.entities.values()]) if (!isStructure(e.kind)) s.entities.delete(e.id)
  return s
}

const run = (s: MatchState, ticks: number): void => {
  for (let t = 0; t < ticks; t++) step(s, [])
}

const zoneOf = (s: MatchState, id: 'W' | 'E' | 'N' | 'S' | 'C') => s.zones.find(z => z.id === id)!
const grantZone = (s: MatchState, id: 'W' | 'E' | 'N' | 'S' | 'C', owner: PlayerId): void => {
  const z = zoneOf(s, id)
  z.owner = owner
  z.contested = false
  z.holds = [owner === 0, owner === 1] // grant includes the garrison (test rig shortcut)
}

/** §6.1's always-on trickle is part of the economy from tick 0; §10.1's removed
 * credits condition means no test needs wallet pinning any more — the two
 * conditions are (a) zero alive-or-docked airframes and (b) an empty queue. */

/** Spawn an airframe directly at pos, bypassing the build queue (test rig) */
const spawnAt = (s: MatchState, owner: PlayerId, pos: { x: number; z: number }) =>
  spawnEntity(s, { owner, kind: 'drone', pos })

describe('economy §6.1: income', () => {
  it('starts both players at 400 credits with empty queues (§6.2)', () => {
    const s = isolated()
    expect(s.players[0].credits).toBe(400)
    expect(s.players[1].credits).toBe(400)
    expect(s.players[0].buildQueue).toEqual([])
  })

  it('trickle alone accrues 12 credits/s (§6.1)', () => {
    const s = isolated()
    run(s, 1)
    expect(s.players[0].credits).toBeCloseTo(400 + TRICKLE * DT, 9)
    run(s, 9)
    expect(s.players[0].credits).toBeCloseTo(412, 6)
  })

  it('zone income flows to the uncontested owner only (Center = 10/s)', () => {
    // differenced against an identical AI-less run so only the zone's income shows
    const baseline = isolated()
    run(baseline, 1)
    const s = isolated()
    grantZone(s, 'C', 0)
    run(s, 1)
    expect(s.players[0].credits - baseline.players[0].credits).toBeCloseTo(10 * DT, 9) // the Center pays its owner
    expect(s.players[1].credits - baseline.players[1].credits).toBeCloseTo(0, 9) // non-owner earns nothing
  })

  it('a contested owned zone earns nothing (both-hold suppresses income even for a holder)', () => {
    const s = isolated()
    grantZone(s, 'C', 0)
    zoneOf(s, 'C').contested = true
    run(s, 1)
    expect(s.players[0].credits).toBeCloseTo(400 + TRICKLE * DT, 9)
  })

  it('[§7.4 garrison-to-earn] enemy solo hold denies the owner income', () => {
    const s = isolated()
    grantZone(s, 'C', 0)
    spawnAt(s, 1, { x: 0, z: 0 }) // Red solo-garrisons Blue's Center from tick 0
    run(s, 450) // through the 45 s grace (§10.2)
    run(s, 1) // let tickZones process the real presence (one-tick lag, §4.1)
    const c0 = s.players[0].credits
    const c1 = s.players[1].credits
    run(s, 10) // a full second of Red's solo hold
    expect(zoneOf(s, 'C').owner).toBe(0) // income denied without a capture — exactly the raid shape
    expect(s.players[0].credits - c0).toBeCloseTo(TRICKLE * 1, 6) // trickle only, Red's hold denies
    expect(s.players[1].credits - c1).toBeCloseTo(TRICKLE * 1, 6) // presence ≠ income, and not owner anyway
  })

  it('incomeRate mirrors the accrual: trickle, owned-holds only, contested denied (§8.6 HUD)', () => {
    const s = isolated()
    expect(incomeRate(s, 0)).toBe(TRICKLE)
    expect(incomeRate(s, 1)).toBe(TRICKLE)
    grantZone(s, 'C', 0)
    expect(incomeRate(s, 0)).toBe(TRICKLE + 10) // owner earning (granted hold)
    expect(incomeRate(s, 1)).toBe(TRICKLE) // the other side earns nothing
    zoneOf(s, 'C').contested = true
    expect(incomeRate(s, 0)).toBe(TRICKLE) // both-hold suppresses income
    grantZone(s, 'N', 1)
    expect(incomeRate(s, 1)).toBe(TRICKLE + 8) // red's own zone
  })

  it('a captured ownership change updates the income stream deterministically', () => {
    const scripted = (): MatchState => {
      const s = isolated()
      const sq = spawnAt(s, 0, { x: -1600, z: 0 }) // inside West, alone
      for (let t = 0; t < 560; t++) {
        // holder deleted at 520: West is captured (~tick 499) and pays out 20+ ticks
        if (t === 520) s.entities.delete(sq.id)
        step(s, [])
      }
      return s
    }
    const a = scripted()
    const b = scripted()
    expect(serializeState(a)).toBe(serializeState(b))
    // contested but never recaptured — an empty owned zone keeps its owner (§7.4)
    expect(zoneOf(a, 'W').owner).toBe(0)
    expect(a.players[0].credits).toBeGreaterThan(a.players[1].credits) // West paid out
  })
})

describe('zone capture §7.4', () => {
  const pastGrace = (s: MatchState): void => {
    run(s, 450) // capture activates at tick 450 (§10.2 grace)
  }

  it('exactly 50 contiguous hold-ticks (5 s) capture an uncontested zone', () => {
    const s = isolated()
    pastGrace(s)
    spawnAt(s, 0, { x: -1600, z: 0 })
    run(s, 49)
    expect(zoneOf(s, 'W').owner).toBeNull()
    expect(zoneOf(s, 'W').captureTicks[0]).toBe(49)
    run(s, 1)
    expect(zoneOf(s, 'W').owner).toBe(0)
    expect(zoneOf(s, 'W').captureTicks[0]).toBe(0)
    expect(s.events.some(e => e.type === 'zoneCaptured' && e.zone === 'W' && e.owner === 0)).toBe(true)
  })

  it('a re-affirmed hold emits no second capture event', () => {
    const s = isolated()
    pastGrace(s)
    spawnAt(s, 0, { x: -1600, z: 0 })
    let captures = 0
    for (let t = 0; t < 100; t++) {
      step(s, [])
      captures += s.events.filter(e => e.type === 'zoneCaptured').length
    }
    expect(captures).toBe(1) // captured once, then held
  })

  it('contested state scrubs both players’ per-side timers to zero (§7.4)', () => {
    const s = isolated()
    pastGrace(s)
    const solo = spawnAt(s, 0, { x: -1600, z: 0 })
    run(s, 30) // 3 s of hold progress on A's own timer
    expect(zoneOf(s, 'W').captureTicks[0]).toBe(30)
    spawnAt(s, 1, { x: -1200, z: 0 }) // second holder → contested
    run(s, 1)
    expect(zoneOf(s, 'W').contested).toBe(true)
    expect(zoneOf(s, 'W').captureTicks).toEqual([0, 0])
    s.entities.delete(solo.id)
    run(s, 1)
    expect(zoneOf(s, 'W').contested).toBe(false)
    expect(zoneOf(s, 'W').captureTicks[1]).toBe(1)
  })

  it('a contested zone keeps its owner but earns nothing', () => {
    const s = isolated()
    grantZone(s, 'W', 1)
    spawnAt(s, 1, { x: -1600, z: 0 })
    spawnAt(s, 0, { x: -1200, z: 0 })
    run(s, 450)
    run(s, 60)
    const z = zoneOf(s, 'W')
    expect(z.owner).toBe(1) // still owned
    expect(z.contested).toBe(true)
    expect(z.captureTicks).toEqual([0, 0])
  })

  it('capture is disabled during the 45 s grace period (§10.2)', () => {
    const s = isolated()
    spawnAt(s, 0, { x: -1600, z: 0 })
    run(s, 456) // 6 ticks past the grace window
    const z = zoneOf(s, 'W')
    expect(z.owner).toBeNull()
    expect(z.captureTicks[0]).toBeLessThanOrEqual(6)
    run(s, 44) // 5 s of hold since tick 450 → captured
    expect(z.owner).toBe(0)
  })
})

describe('build queue §6.2', () => {
  it('debits the cost exactly and queues with the §2.1 build time in ticks', () => {
    const s = isolated()
    expect(enqueueBuild(s, 0, 'drone')).toBe(true)
    expect(s.players[0].credits).toBe(400 - 140)
    expect(s.players[0].buildQueue).toEqual([{ kind: 'drone', remainingTicks: 240 }])
  })

  it('rejects at enqueue when credits are short; exactly 140 is affordable', () => {
    const s = isolated()
    s.players[0].credits = 139
    expect(enqueueBuild(s, 0, 'drone')).toBe(false)
    expect(s.players[0].buildQueue.length).toBe(0)
    s.players[0].credits = 140
    expect(enqueueBuild(s, 0, 'drone')).toBe(true)
    expect(s.players[0].credits).toBe(0)
    expect(enqueueBuild(s, 0, 'drone')).toBe(false)
  })

  it('the airfield itself is not buildable (§8.1 build payload)', () => {
    const s = isolated()
    expect(enqueueBuild(s, 0, 'airfield' as unknown as BuildKind)).toBe(false)
    s.players[0].credits = 2000
    expect(applyCommand(s, { playerId: 0, kind: 'build', unitIds: [], buildKind: 'airfield' as unknown as BuildKind })).toBe(false)
  })

  it('extra AA batteries line up in the §7.5 fixed slots east/west of the starter', () => {
    const s = isolated()
    s.players[0].credits = 2000
    enqueueBuild(s, 0, 'aaBattery')
    run(s, 250)
    const extra = [...s.entities.values()].filter(e => e.owner === 0 && e.kind === 'aaBattery')
    expect(extra.length).toBe(2)
    const built = extra.find(e => e.hp === 260 && e.pos.x !== 300) ?? extra[1]
    expect(built.pos).toEqual({ x: 500, z: -1800 })
  })

  it('build command routes through applyCommand (§8.1 base action)', () => {
    const s = isolated()
    expect(applyCommand(s, { playerId: 0, kind: 'build', unitIds: [], buildKind: 'fighterJet' })).toBe(true)
    expect(s.players[0].buildQueue).toEqual([{ kind: 'fighterJet', remainingTicks: 300 }])
    expect(applyCommand(s, { playerId: 0, kind: 'build', unitIds: [], buildKind: undefined })).toBe(false)
  })

  it('drone spawns a full 12-drone squadron at the pad after exactly 240 ticks (§2.1)', () => {
    const s = isolated()
    enqueueBuild(s, 0, 'drone')
    run(s, 239)
    expect([...s.entities.values()].filter(e => e.owner === 0 && !isStructure(e.kind)).length).toBe(0)
    run(s, 1)
    const sq = [...s.entities.values()].find(e => e.owner === 0 && e.kind === 'drone')
    expect(sq?.aliveCount).toBe(12)
    expect(sq?.pos).toEqual({ x: AIRFIELD_POS[0].x, z: AIRFIELD_POS[0].z })
    // spawned on the step whose sim tick was 239 → docked for 3 s (30 ticks, §6.2)
    expect(sq?.dockedUntilTick).toBe(269)
  })

  it('docked for 3 s, then flies out to the rally point 250 m in front (§6.2)', () => {
    const s = isolated()
    enqueueBuild(s, 0, 'drone')
    run(s, 240 + 29) // still docked through tick 268
    const sq = [...s.entities.values()].find(e => e.owner === 0 && e.kind === 'drone')!
    sq.speed = 0
    run(s, 1)
    expect(sq.dockedUntilTick).toBeUndefined()
    expect(sq.orderQueue[0].order).toEqual({ kind: 'move', point: { x: 0, z: -1550 } })
    run(s, 60)
    expect(sq.orderQueue.length).toBe(0)
    expect(sq.orderState).toBe('IDLE')
  })

  it('the queue is unlimited-length FIFO and completes in enqueue order (§6.2)', () => {
    const s = isolated()
    s.players[0].credits = 10_000
    for (let i = 0; i < 6; i++) expect(enqueueBuild(s, 0, 'drone')).toBe(true)
    expect(s.players[0].buildQueue.length).toBe(6)
    run(s, 480) // 2 × 240 ticks
    expect([...s.entities.values()].filter(e => e.owner === 0 && e.kind === 'drone').length).toBe(2)
    expect(s.players[0].buildQueue.length).toBe(4)
  })

  it('a standing supply depot speeds the queue ×1.25 (240 → 192 ticks, §2.2)', () => {
    const s = isolated()
    enqueueBuild(s, 0, 'supplyDepot')
    run(s, 200) // build completes on tick 200; trickle ran 20 s alongside
    expect([...s.entities.values()].some(e => e.owner === 0 && e.kind === 'supplyDepot')).toBe(true)
    expect(s.players[0].credits).toBeCloseTo(400 - 240 + 240, 6)
    expect(enqueueBuild(s, 0, 'drone')).toBe(true)
    run(s, 191)
    expect([...s.entities.values()].some(e => e.owner === 0 && e.kind === 'drone')).toBe(false)
    run(s, 1)
    expect([...s.entities.values()].some(e => e.owner === 0 && e.kind === 'drone')).toBe(true)
  })

  it('depot destruction mid-build slows only the remainder (§6.2)', () => {
    const s = isolated()
    enqueueBuild(s, 0, 'supplyDepot')
    run(s, 200)
    enqueueBuild(s, 0, 'drone')
    run(s, 96) // 120 of 240 progress done under the depot's ×1.25
    const depot = [...s.entities.values()].find(e => e.kind === 'supplyDepot' && e.owner === 0)!
    applyDamage(s, depot, 999, 1)
    run(s, 119) // depot-only pace would have finished at 192 total
    expect([...s.entities.values()].some(e => e.owner === 0 && e.kind === 'drone')).toBe(false)
    run(s, 1) // remaining 120 progress at plain 1/tick → tick 216
    expect([...s.entities.values()].some(e => e.owner === 0 && e.kind === 'drone')).toBe(true)
  })

  it('structures spawn at their §7.5 fixed slots', () => {
    const s = isolated()
    expect(applyCommand(s, { playerId: 0, kind: 'build', unitIds: [], buildKind: 'radarStation' })).toBe(true)
    run(s, 200)
    const radar = [...s.entities.values()].find(e => e.kind === 'radarStation')
    expect(radar?.pos).toEqual(STRUCTURE_SLOTS.radarStation[0])
    expect(radar?.hp).toBe(150)
  })

  // §2.2 RULING (QA phase 3): the gate is a flat 2-STANDING budget per base,
  // counting the pre-built starter — the starter's slot sits inside the budget.
  it('AA is capped at 2 standing per base counting the starter (§2.2 ruling)', () => {
    const s = isolated()
    s.players[0].credits = 20_000
    const standing = () => [...s.entities.values()].filter(e => e.owner === 0 && e.kind === 'aaBattery' && e.hp > 0)
    // starter alive: only ONE more battery enqueues, the 2nd extra is rejected
    expect(enqueueBuild(s, 0, 'aaBattery')).toBe(true)
    expect(enqueueBuild(s, 0, 'aaBattery'), 'starter + 2 queued would overflow 2 standing').toBe(false)
    expect(s.players[0].credits).toBe(20_000 - 320)
    run(s, 250) // the single queued battery completes → 2 standing
    expect(standing().length, '2 standing total (starter + 1)').toBe(2)
    expect(enqueueBuild(s, 0, 'aaBattery')).toBe(false) // no 3rd standing, ever
    applyDamage(s, standing()[0], 999, 1)
    expect(enqueueBuild(s, 0, 'aaBattery')).toBe(true) // destroying one re-enables
  })

  it('with the starter destroyed, 2 batteries build but 3 standing is impossible (§2.2)', () => {
    const s = isolated()
    s.players[0].credits = 20_000
    applyDamage(s, [...s.entities.values()].find(e => e.kind === 'aaBattery' && e.owner === 0)!, 999, 1)
    run(s, 1) // prune the starter corpse
    expect(enqueueBuild(s, 0, 'aaBattery')).toBe(true)
    expect(enqueueBuild(s, 0, 'aaBattery')).toBe(true)
    expect(enqueueBuild(s, 0, 'aaBattery'), '3rd enqueue rejected while 2 stand queued').toBe(false)
    run(s, 500) // both queued batteries complete
    expect([...s.entities.values()].filter(e => e.owner === 0 && e.kind === 'aaBattery' && e.hp > 0).length).toBe(2)
  })

  it('radar station and supply depot are capped at one, rebuildable after destruction', () => {
    const s = isolated()
    s.players[0].credits = 10_000
    expect(enqueueBuild(s, 0, 'radarStation')).toBe(true)
    s.players[0].buildQueue = []
    spawnEntity(s, { owner: 0, kind: 'radarStation', pos: STRUCTURE_SLOTS.radarStation[0] })
    expect(enqueueBuild(s, 0, 'radarStation')).toBe(false)
    applyDamage(s, [...s.entities.values()].find(e => e.kind === 'radarStation')!, 999, 1)
    expect(enqueueBuild(s, 0, 'radarStation')).toBe(true)
    expect(enqueueBuild(s, 1, 'supplyDepot')).toBe(true)
    s.players[1].buildQueue = []
    spawnEntity(s, { owner: 1, kind: 'supplyDepot', pos: STRUCTURE_SLOTS.supplyDepot[1] })
    expect(enqueueBuild(s, 1, 'supplyDepot')).toBe(false)
  })
})

describe('annihilation fallback §10.1 (two-condition rule, QA phase-2)', () => {
  /** isolated() strips both sides' airframes; keep one side alive so the fallback
   * fires for exactly the side under test and not as a symmetric draw */
  const keepAside = (s: MatchState, owner: PlayerId): void => {
    spawnEntity(s, { owner, kind: 'fighterJet', pos: { x: owner === 0 ? 2000 : -2000, z: 0 } })
  }

  // (formerly: credits < 140 pinned the wallet — that condition is REMOVED §10.1)
  it('30 s of zero airframes and empty queue loses regardless of credits (§10.1)', () => {
    const s = isolated()
    keepAside(s, 1)
    s.players[0].credits = 0 // trickle runs, wallet grows — irrelevant to (a)/(b)
    run(s, 299)
    expect(s.winner).toBeNull()
    expect(s.players[0].annihilationTicks).toBe(299)
    run(s, 1)
    expect(s.winner).toBe(1)
    expect(s.players[0].annihilationTicks).toBe(300)
  })

  it('the counter resets the moment either condition breaks (§10.1)', () => {
    const s = isolated()
    keepAside(s, 1)
    run(s, 299)
    const f = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: 0 } })
    run(s, 50)
    s.entities.delete(f.id)
    run(s, 299) // full window restarts from zero
    run(s, 1)
    expect(s.winner).toBe(1)
  })

  it('a queued build item breaks (b); a spawned docked one breaks (a)', () => {
    const s = isolated()
    keepAside(s, 1)
    s.players[0].credits = 280
    expect(enqueueBuild(s, 0, 'drone')).toBe(true)
    run(s, 239)
    expect(s.players[0].annihilationTicks).toBe(0) // queue non-empty throughout
    run(s, 161) // drone completes (240 ticks), docks: docked counts as alive (§10.1)
    expect(s.winner).toBeNull()
    expect(s.players[0].annihilationTicks).toBe(0)
  })

  it('airfield destruction takes precedence over the same-tick fallback', () => {
    const s = isolated()
    keepAside(s, 1)
    run(s, 299)
    const af0 = [...s.entities.values()].find(e => e.kind === 'airfield' && e.owner === 0)!
    applyDamage(s, af0, 9999, 1)
    run(s, 1)
    expect(s.winner).toBe(1) // player 0 lost by airfield, not player 1 by fallback
  })

  it('the enemy airfield falling the same tick my window completes: I win (primary precedence)', () => {
    const s = isolated()
    keepAside(s, 1)
    run(s, 299)
    const af1 = [...s.entities.values()].find(e => e.kind === 'airfield' && e.owner === 1)!
    applyDamage(s, af1, 9999, 0)
    run(s, 1)
    expect(s.winner).toBe(0) // annihilated on paper, but §10.1 primary decides first
    expect(s.players[0].annihilationTicks).toBe(299) // the fallback never ran on the deciding tick
  })

  it('both sides annihilated on the same tick → draw (§10.1)', () => {
    // phase-4 note: an ACTIVE AI escapes annihilation by rebuilding (the designed
    // escape hatch), so the win-condition draw rule is pinned with the rig 'off'
    const s = isolated(SEED, 'off')
    run(s, 300)
    expect(s.winner).toBe('draw')
  })

  // End-to-end (previously untestable while condition (c) pinned the wallet):
  // real trickle, unpinned wallet — annihilation is only escapable by rebuilding.
  it('end-to-end: rebuild inside the 30 s window resets the counter and saves the player', () => {
    const s = isolated()
    keepAside(s, 1)
    run(s, 299) // one tick from losing; trickle has accrued ~3600 → 4010 credits
    expect(s.winner).toBeNull()
    expect(enqueueBuild(s, 0, 'drone')).toBe(true) // rebuild breaks (b) at the next step
    run(s, 240) // the drone squadron completes and docks
    expect(s.winner).toBeNull()
    expect(s.players[0].annihilationTicks).toBe(0)
    run(s, 400) // and the player is alive well past the original window
    expect(s.winner).toBeNull()
  })
})

describe('annihilation unit edges (§10.1)', () => {
  it('the counter accrues on (a)+(b) and resets on any break, irrespective of credits', () => {
    const s = isolated()
    s.players[0].credits = 500 // wallet is irrelevant under the two-condition rule
    expect(tickAnnihilation(s, 0)).toBe(false)
    expect(s.players[0].annihilationTicks).toBe(1)
    const f = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: 0 } })
    expect(tickAnnihilation(s, 0)).toBe(false)
    expect(s.players[0].annihilationTicks).toBe(0)
    s.entities.delete(f.id)
  })
})

describe('phase-2 serialization & determinism §11.4', () => {
  const scripted = (): MatchState => {
    const s = createMatch(SEED)
    const sq = spawnAt(s, 0, { x: -1600, z: 0 })
    enqueueBuild(s, 1, 'drone')
    for (let t = 0; t < 560; t++) {
      if (t === 300) s.entities.delete(sq.id)
      step(s, [])
    }
    return s
  }

  it('byte-identical double run across capture, queue and credits state', () => {
    expect(serializeState(scripted())).toBe(serializeState(scripted()))
  })

  it('round-trip through serialize/deserialize resumes byte-identically', () => {
    const a = scripted()
    const restored = deserializeState(serializeState(a))
    expect(serializeState(restored)).toBe(serializeState(a))
    run(a, 100)
    run(restored, 100)
    expect(serializeState(restored)).toBe(serializeState(a))
  })

  it('zone state survives the round-trip with owner/timer/contested/holds intact', () => {
    const s = scripted()
    const restored = deserializeState(serializeState(s))
    const before = zoneOf(s, 'W')
    const after = zoneOf(restored, 'W')
    expect(after.owner).toBe(before.owner)
    expect(after.captureTicks).toEqual(before.captureTicks)
    expect(after.contested).toBe(before.contested)
    expect(after.holds).toEqual(before.holds)
  })

  it('the phase-4 AI accrues trickle at cadence and spends it without going negative (§9/§9.2)', () => {
    // (phase-2 placeholder "AI accrues credits without build logic" — superseded
    // by §9.2 builds; the wallet math itself is pinned in ai.test.ts)
    const s = createMatch(SEED)
    run(s, 100)
    expect(s.players[1].buildQueue.length).toBeGreaterThan(0)
    expect(s.players[1].credits).toBeGreaterThanOrEqual(0)
    expect(s.players[0].credits).toBeCloseTo(400 + TRICKLE * 10, 6) // the human wallet is untouched
  })
})
