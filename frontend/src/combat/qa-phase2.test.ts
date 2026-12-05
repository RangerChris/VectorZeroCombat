// Phase-2 QA pass (design.md §6 economy, §7.2/§7.4 zones, §7.5 slots, §10.1 fallback):
// boundaries and races on top of economy.test.ts. Conformance amendments now live
// in the doc (§8.8 order precedence, §10.1 two-condition annihilation, §7.5 ruled
// slots, §7.4 per-side capture timers) and are tested here as spec.
// The red-on-purpose defect proofs for D-P2-1 live in qa-phase2-DEFECTS.test.ts.
import { describe, expect, it } from 'vitest'
import { createMatch, deserializeState, serializeState, step, spawnEntity } from './sim'
import { applyCommand } from './commands'
import { enqueueBuild, TRICKLE } from './economy'
import { applyDamage, isStructure } from './units'
import { AIRFIELD_POS, MAP_BOUNDS, STRUCTURE_SLOTS } from './world'
import type { AiDifficulty, MatchState, PlayerId, ZoneId } from './types'

type Seed = MatchState['seed']
const SEED: Seed = [11, 23, 5, 31]

/** Starter airframes removed, structures kept — mirrors economy.test.ts's rig
 * ('off' silences the phase-4 player-1 AI for credit/queue pins that predate it) */
function isolated(seed: Seed = SEED, difficulty: AiDifficulty = 'off'): MatchState {
  const s = createMatch(seed, { difficulty })
  for (const e of [...s.entities.values()]) if (!isStructure(e.kind)) s.entities.delete(e.id)
  return s
}

const run = (s: MatchState, ticks: number): void => {
  for (let t = 0; t < ticks; t++) step(s, [])
}

/** isolated() strips BOTH sides' airframes; keep the bystander side alive so
 * single-sided annihilation tests don't resolve to a symmetric draw */
const keepAside = (s: MatchState, owner: PlayerId): void => {
  spawnEntity(s, { owner, kind: 'fighterJet', pos: { x: owner === 0 ? 2000 : -2000, z: 0 } })
}

const zoneOf = (s: MatchState, id: ZoneId) => s.zones.find(z => z.id === id)!
const spawnAt = (s: MatchState, owner: PlayerId, pos: { x: number; z: number }) =>
  spawnEntity(s, { owner, kind: 'drone', pos })

describe('zone capture races (§7.4)', () => {
  const pastGrace = (s: MatchState): void => run(s, 450)

  it('an enemy entering on the exact capture tick voids the capture (50th-tick race)', () => {
    const s = isolated()
    pastGrace(s)
    const a = spawnAt(s, 0, { x: -1600, z: 0 })
    run(s, 49) // one tick short
    expect(zoneOf(s, 'W').captureTicks[0]).toBe(49)
    spawnAt(s, 1, { x: -1400, z: 50 }) // inside W on the would-be capture tick
    step(s, [])
    expect(zoneOf(s, 'W').owner).toBeNull()
    expect(zoneOf(s, 'W').captureTicks, 'contested scrubs BOTH side timers (§7.4)').toEqual([0, 0])
    // A's presence resumes; enemy still inside → contested; enemy leaves → fresh 50-tick window
    s.entities.delete(a.id)
    step(s, [])
    expect(zoneOf(s, 'W').contested).toBe(false)
    expect(zoneOf(s, 'W').captureTicks[1]).toBe(1) // B's own window starts here
    run(s, 48)
    expect(zoneOf(s, 'W').owner).toBeNull()
    expect(zoneOf(s, 'W').captureTicks[1]).toBe(49)
    run(s, 1)
    expect(zoneOf(s, 'W').owner).toBe(1) // exactly 50 of B's own ticks later
  })

  // §7.4 ruling (QA phase 3, option (b)): capture timers are PER-SIDE. A holder
  // swap never inherits the previous holder's progress — the characterized
  // exploit (B capturing on its 1st presence tick after A banked 49) is dead.
  it('a sole-holder swap does NOT inherit the previous side’s timer (per-side, §7.4)', () => {
    const s = isolated()
    pastGrace(s)
    const a = spawnAt(s, 0, { x: -1600, z: 0 })
    run(s, 49)
    expect(zoneOf(s, 'W').captureTicks[0]).toBe(49)
    s.entities.delete(a.id)
    spawnAt(s, 1, { x: -1600, z: 0 }) // B inside exactly as A vanishes
    step(s, [])
    expect(zoneOf(s, 'W').owner).toBeNull()
    expect(zoneOf(s, 'W').captureTicks[0], 'A\'s banked timer is frozen, not inherited').toBe(49)
    expect(zoneOf(s, 'W').captureTicks[1], 'B starts from its own 0').toBe(1)
    run(s, 48)
    expect(zoneOf(s, 'W').owner, 'B still needs its own full 50').toBeNull()
    expect(zoneOf(s, 'W').captureTicks[1]).toBe(49)
    run(s, 1)
    expect(zoneOf(s, 'W').owner).toBe(1)
    expect(zoneOf(s, 'W').captureTicks[1]).toBe(0)
  })

  it('an owned zone flips to the enemy through one uncontested 5 s window (no neutral hop)', () => {
    const s = isolated()
    zoneOf(s, 'W').owner = 0
    pastGrace(s)
    step(s, []) // tickZones marks it contested (nobody present) — owner persists
    expect(zoneOf(s, 'W').owner).toBe(0)
    const b = spawnAt(s, 1, { x: -1600, z: 0 })
    void b
    run(s, 50)
    expect(zoneOf(s, 'W').owner).toBe(1) // flipped without passing through neutral
    expect(s.events.some(e => e.type === 'zoneCaptured' && e.zone === 'W' && e.owner === 1)).toBe(true)
    // income flips over one tick later (documented one-tick lag, §4.1 step order)
    const c0 = s.players[1].credits
    step(s, [])
    expect(s.players[1].credits - c0).toBeCloseTo((12 + 6) * 0.1, 9)
  })

  it('structures never satisfy the presence test (§7.4 “airborne non-ghost units”)', () => {
    const s = isolated()
    pastGrace(s)
    spawnEntity(s, { owner: 0, kind: 'aaBattery', pos: { x: -1400, z: 0 } })
    spawnEntity(s, { owner: 1, kind: 'radarStation', pos: { x: -1410, z: 10 } })
    run(s, 60)
    expect(zoneOf(s, 'W').owner).toBeNull()
    expect(zoneOf(s, 'W').contested).toBe(true) // both “hold” nothing
    expect(zoneOf(s, 'W').captureTicks).toEqual([0, 0])
  })

  it('docked airframes do not hold a zone until the 3 s dock expires', () => {
    const s = isolated()
    pastGrace(s)
    const sq = spawnAt(s, 0, { x: -1600, z: 0 })
    sq.dockedUntilTick = s.tick + 5
    run(s, 5)
    expect(zoneOf(s, 'W').contested).toBe(true) // still docked → nobody holds
    expect(zoneOf(s, 'W').captureTicks).toEqual([0, 0])
    step(s, []) // dock expires → it holds
    expect(zoneOf(s, 'W').contested).toBe(false)
    expect(zoneOf(s, 'W').captureTicks[0]).toBe(1)
  })
})

describe('zone income boundaries (§6.1 + §4.1 step order)', () => {
  it('zone values 6/8 accrue per tick; all 5 zones give the doc’s 50/s ceiling', () => {
    const s = isolated(SEED, 'off') // wallet math predates the acting phase-4 AI
    const zE = zoneOf(s, 'E')
    const zN = zoneOf(s, 'N')
    zE.owner = 0
    zE.holds = [true, false] // grant includes the garrison (§7.4 garrison-to-earn)
    zN.owner = 1
    zN.holds = [false, true]
    const c0 = s.players[0].credits
    const c1 = s.players[1].credits
    step(s, [])
    expect(s.players[0].credits - c0).toBeCloseTo((12 + 6) * 0.1, 9)
    expect(s.players[1].credits - c1).toBeCloseTo((12 + 8) * 0.1, 9)
    for (const z of s.zones) {
      z.owner = 0
      z.holds = [true, false]
    }
    s.players.forEach(p => (p.credits = 0))
    step(s, [])
    expect(s.players[0].credits).toBeCloseTo((12 + 6 + 6 + 8 + 8 + 10) * 0.1, 9) // = 5.0
  })

  it('[§7.4 last-ruling pin] banked 49-tick timer survives the owner walking away; only a genuine both-hold tick scrubs', () => {
    // §7.4: CONTESTED = strictly both-hold. An empty/un-held tick may keep its
    // income-gating contested flag but must NOT scrub per-side timers — A's
    // banked capture progress survives A walking away intact.
    const s = isolated()
    run(s, 450) // past the grace period so tickZones actually runs
    const holder = spawnAt(s, 0, { x: -1600, z: 0 })
    run(s, 49) // A banks 49 ticks toward neutral W
    const z = zoneOf(s, 'W')
    expect(z.captureTicks[0]).toBe(49)
    const c0 = s.players[0].credits
    s.entities.delete(holder.id)
    step(s, []) // the walk-away tick: empty, un-held
    expect(z.contested).toBe(true) // empty/un-held flag per §7.4's allowed shape
    expect(z.owner, 'owner unchanged').toBeNull()
    expect(z.captureTicks[0], 'banked timer NOT scrubbed on an empty tick').toBe(49)
    expect(z.captureTicks[1]).toBe(0)
    expect(s.players[0].credits - c0, 'un-held zone earns nothing (holds[0] = false)').toBeCloseTo(TRICKLE * 0.1, 9)
    // B walks in afterwards and captures with its OWN full 50 ticks
    const enemy = spawnAt(s, 1, { x: -1600, z: 0 })
    step(s, [])
    expect(z.captureTicks[0], 'A’s bank persists while B holds (frozen, not inherited)').toBe(49)
    expect(z.captureTicks[1], 'B starts from its own 0').toBe(1)
    run(s, 48)
    expect(z.owner, 'B still needs its own full 50').toBeNull()
    expect(z.captureTicks[0]).toBe(49)
    run(s, 1)
    expect(z.owner).toBe(1)
    expect(z.captureTicks[1]).toBe(0) // B's window consumed
    void enemy
  })
})

describe('build queue edge cases (§6.2)', () => {
  it('exactly-enough credits fund the first build only; income never re-queues for it', () => {
    const s = isolated()
    s.players[0].credits = 260
    expect(enqueueBuild(s, 0, 'fighterJet')).toBe(true)
    expect(enqueueBuild(s, 0, 'drone')).toBe(false)
    run(s, 300) // fighter completes at 300 ticks; 30 s of trickle ran alongside
    expect(s.players[0].buildQueue.length).toBe(0)
    // 260 spent, 360 earned — later rich enough for the drone, but it was
    // rejected at enqueue time and is never lazily re-queued (§6.2 pay-up-front)
    expect(s.players[0].credits).toBeCloseTo(360, 6)
    expect(s.players[0].buildQueue.length).toBe(0)
  })

  it('purchasing during the grace period works; builds ignore the capture gate', () => {
    const s = isolated()
    expect(enqueueBuild(s, 0, 'helicopter')).toBe(true) // tick 0, well inside the 45 s grace
    run(s, 260)
    expect([...s.entities.values()].some(e => e.owner === 0 && e.kind === 'helicopter')).toBe(true)
    for (const z of s.zones) expect(z.owner).toBeNull() // and nothing captured mid-grace
  })

  it('player 1’s depot does not speed player 0’s queue (per-owner multiplier)', () => {
    const s = isolated()
    s.players[1].credits = 10_000
    enqueueBuild(s, 1, 'supplyDepot')
    run(s, 200)
    expect([...s.entities.values()].some(e => e.kind === 'supplyDepot' && e.owner === 1)).toBe(true)
    enqueueBuild(s, 0, 'drone')
    run(s, 239)
    expect([...s.entities.values()].some(e => e.owner === 0 && e.kind === 'drone')).toBe(false)
    step(s, [])
    expect([...s.entities.values()].some(e => e.owner === 0 && e.kind === 'drone')).toBe(true)
  })

  it('a rebuilt starter battery respawns on the starter’s slot (index of alive count 0)', () => {
    const s = isolated()
    s.players[0].credits = 2000
    applyDamage(s, [...s.entities.values()].find(e => e.kind === 'aaBattery' && e.owner === 0)!, 999, 1)
    run(s, 1)
    enqueueBuild(s, 0, 'aaBattery')
    run(s, 250)
    const rebuilt = [...s.entities.values()].filter(e => e.kind === 'aaBattery' && e.owner === 0)
    expect(rebuilt.length).toBe(1)
    expect(rebuilt[0].pos).toEqual({ x: 300, z: -1800 })
  })

  // §7.5 ruled slot coordinates (QA phase 2): the naive "300 m behind" landed
  // off-map; the ruled Blue depot slot is 150 m inside the −2000 border,
  // directly behind the airfield — and red is its exact point mirror.
  it('depot slots sit at the ruled §7.5 coordinates: (0, ∓1950), inside the map', () => {
    const s = isolated()
    s.players[0].credits = 10_000
    enqueueBuild(s, 0, 'supplyDepot')
    run(s, 200)
    const depot = [...s.entities.values()].find(e => e.kind === 'supplyDepot' && e.owner === 0)!
    expect(depot.pos).toEqual({ x: 0, z: -1950 })
    expect(depot.pos).toEqual(STRUCTURE_SLOTS.supplyDepot[0])
    expect(depot.pos.z, 'on the map rectangle (§7.1)').toBeGreaterThan(MAP_BOUNDS.minZ)
    expect(depot.owner).toBe(0)
    // red is the exact point-mirror of blue
    expect(STRUCTURE_SLOTS.supplyDepot[1]).toEqual({ x: 0, z: 1950 })
  })

  it('a player-issued order front-inserts past the pending rally fly-out (§8.8)', () => {
    // §6.2 "the player's later orders supersede" + §8.8 manual priority entry:
    // the manual move becomes the in-progress order at once; the AUTO rally
    // entry is pushed back to position 1 and resumes after the player's order
    // completes.
    const s = isolated()
    enqueueBuild(s, 0, 'drone')
    run(s, 246) // mid-dock (spawned at tick 239, dock ends at 269)
    const sq = [...s.entities.values()].find(e => e.owner === 0 && e.kind === 'drone')!
    applyCommand(s, { playerId: 0, kind: 'move', unitIds: [sq.id], point: { x: 2000, z: 1000 } })
    expect(sq.orderQueue[0].order).toEqual({ kind: 'move', point: { x: 2000, z: 1000 } })
    expect(sq.orderQueue[1].order, 'the rally fly-out is retained behind it').toEqual({ kind: 'move', point: { x: 0, z: AIRFIELD_POS[0].z + 250 } })
    expect(sq.orderQueue[1].cls).toBe('AUTO')
  })
})

describe('annihilation fallback edge cases (§10.1, two-condition rule)', () => {
  // The removed (c) credits < 140 pins are gone (see economy.test.ts). These
  // test the window mechanics that survive the amendment.
  it('a mid-progress build item satisfies (b): counter frozen until the queue drains', () => {
    const s = isolated()
    keepAside(s, 1)
    s.players[0].buildQueue.push({ kind: 'supplyDepot', remainingTicks: 400 })
    run(s, 300)
    expect(s.players[0].annihilationTicks).toBe(0)
    s.players[0].buildQueue = []
    run(s, 3)
    expect(s.players[0].annihilationTicks).toBe(3) // window starts on the first drained tick
  })

  it('airfield loss on the same tick the window would complete: primary wins, counter frozen', () => {
    const s = isolated()
    keepAside(s, 1)
    run(s, 299)
    const af0 = [...s.entities.values()].find(e => e.kind === 'airfield' && e.owner === 0)!
    applyDamage(s, af0, 9999, 1)
    run(s, 1)
    expect(s.winner).toBe(1)
    expect(s.players[0].annihilationTicks).toBe(299) // fallback never got its 300th tick
  })

  it('the enemy airfield falling the same tick my window completes: I win (primary precedence)', () => {
    const s = isolated()
    keepAside(s, 1)
    run(s, 299)
    const af1 = [...s.entities.values()].find(e => e.kind === 'airfield' && e.owner === 1)!
    applyDamage(s, af1, 9999, 0)
    run(s, 1)
    expect(s.winner).toBe(0) // annihilated on paper, but §10.1 primary decides first
    expect(s.players[0].annihilationTicks).toBe(299)
  })
})

describe('phase-2 serialization details (§11.4)', () => {
  it('dockedUntilTick, fractional credits and build queue round-trip and resume identically', () => {
    const build = (): MatchState => {
      const s = isolated()
      enqueueBuild(s, 0, 'drone')
      run(s, 245) // mid-dock: spawned at 239, dockedUntilTick 269
      return s
    }
    const a = build()
    const snap = serializeState(a)
    const restored = deserializeState(snap)
    expect(serializeState(restored)).toBe(snap)
    run(a, 120)
    run(restored, 120)
    expect(serializeState(restored)).toBe(serializeState(a))
  })

  it('zone capture mid-window round-trips the timer exactly', () => {
    const s = isolated()
    run(s, 450)
    spawnAt(s, 0, { x: -1600, z: 0 })
    run(s, 37) // W: A's per-side timer = 37
    const restored = deserializeState(serializeState(s))
    expect(zoneOf(restored, 'W').captureTicks[0]).toBe(37)
    expect(zoneOf(restored, 'W').captureTicks[1]).toBe(0)
    expect(zoneOf(restored, 'W').owner).toBeNull()
    run(s, 13)
    run(restored, 13)
    expect(zoneOf(restored, 'W').owner).toBe(0)
    expect(serializeState(restored)).toBe(serializeState(s))
  })
})
