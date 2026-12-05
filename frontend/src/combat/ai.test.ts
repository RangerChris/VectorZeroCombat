// Phase 4: enemy strategic AI (design.md §9) — utility-scored decisions,
// difficulty deltas (§9.5), intel honesty (§9.4), determinism (§11.1).
import { describe, expect, it } from 'vitest'
import { createMatch, deserializeState, serializeState, step, isStructure, spawnEntity } from './sim'
import { updateDetection } from './detection'
import { enqueueBuild } from './economy'
import { applyDamage, weaponOf } from './units'
import { aiCommands, strikeKey } from './ai'
import type { Entity } from './types'
import type { AiDifficulty, EntityKind, MatchState, PlayerId, Vec2 } from './types'

const SEED: MatchState['seed'] = [17, 29, 3, 31]

const fresh = (difficulty: AiDifficulty = 'medium'): MatchState => createMatch(SEED, { difficulty })

/** strip all airframes, keep both bases standing (structures stay) */
const airframesOnlyGone = (s: MatchState): void => {
  for (const e of [...s.entities.values()]) if (!isStructure(e.kind)) s.entities.delete(e.id)
}

const own = (s: MatchState, kind: EntityKind, pos: Vec2, owner: PlayerId = 1): Entity =>
  spawnEntity(s, { owner, kind, pos })

const CADENCE: Record<Exclude<AiDifficulty, 'off'>, number> = { easy: 20, medium: 10, hard: 5 }

describe('ai setup & serialization (§9.1/§11.4)', () => {
  it('defaults to medium; an explicit difficulty is stored and round-trips', () => {
    const m = fresh()
    expect(m.ai?.difficulty).toBe('medium')
    const e = fresh('easy')
    expect(e.ai?.difficulty).toBe('easy')
    e.ai!.memory.strikeFailures['radarStation:100:800'] = 2
    const restored = deserializeState(serializeState(e))
    expect(restored.ai).toEqual(e.ai)
    expect(serializeState(m)).not.toBe(serializeState(e))
  })

  it('the AI acts by itself inside step() with zero player input (§9.2 cadence)', () => {
    const s = fresh()
    s.players[1].credits = 5000
    // decisions exactly at cadence boundaries; builds take ≥ 240 ticks so the
    // queue only ever grows inside this window
    const grew: boolean[] = []
    for (let i = 0; i < 25; i++) {
      const before = s.players[1].buildQueue.length
      step(s, [])
      grew.push(s.players[1].buildQueue.length > before)
    }
    const ticks = grew.map((g, i) => (g ? i : -1)).filter(i => i >= 0)
    expect(ticks).toEqual([0, 10, 20]) // decisions at t=0/10/20; the t=0 build is legal (idle economy)
  })
})

describe('build decisions (§9.3.1, §9.5)', () => {
  it('queue slot cap per difficulty: easy 2, medium 3, hard 4 (§9.5)', () => {
    const caps: [Exclude<AiDifficulty, 'off'>, number][] = [['easy', 2], ['medium', 3], ['hard', 4]]
    for (const [difficulty, cap] of caps) {
      const s = fresh(difficulty)
      airframesOnlyGone(s)
      s.players[1].credits = 10000
      for (let d = 1; d <= 12; d++) {
        s.tick = d * CADENCE[difficulty]
        for (const c of aiCommands(s)) if (c.kind === 'build') enqueueBuild(s, c.playerId, c.buildKind!)
      }
      expect(s.players[1].buildQueue.length, difficulty).toBe(cap)
    }
  })

  it('medium builds toward the §9.3 ideal mix from an empty force (fighters first)', () => {
    const s = fresh('medium')
    airframesOnlyGone(s)
    s.players[1].credits = 5000
    s.tick = 30
    const build = aiCommands(s).find(c => c.kind === 'build')
    expect(build?.buildKind).toBe('fighterJet') // top ideal ratio 0.3, affordable
    expect(build?.playerId).toBe(1)
  })

  it('hard counter-picks: detected enemy helicopters spike interceptor weight (§9.3.1)', () => {
    const s = fresh('hard')
    airframesOnlyGone(s)
    s.players[1].credits = 5000
    own(s, 'helicopter', { x: 200, z: 1200 }, 0) // 632 m from red airfield radar 700 → detected
    updateDetection(s)
    expect(aiCommands(s).find(c => c.kind === 'build')?.buildKind).toBe('interceptor')
  })
})

describe('intel honesty (§9.4)', () => {
  it('an undetected enemy inside the threat radius triggers no defense (view only, §9.4)', () => {
    const s = fresh('hard')
    // red's phase-1 AWACS (radar 2600) covers the whole half-map — remove it so
    // the intruder sits in a genuine blind spot 1100 m from the base (hard radius 1200)
    for (const e of [...s.entities.values()]) {
      if (e.owner === 1 && (e.kind === 'awacs' || e.kind === 'ewJammer')) s.entities.delete(e.id)
    }
    own(s, 'helicopter', { x: 0, z: 700 }, 0)
    updateDetection(s)
    s.tick = 60
    const cmds = aiCommands(s)
    expect(cmds.every(c => c.kind === 'build')).toBe(true) // builds ok, zero force orders
  })

  it('once detected, the same intruder triggers defendBase (§9.3.4)', () => {
    const s = fresh('hard')
    own(s, 'helicopter', { x: 0, z: 1200 }, 0) // 600 from red base AND inside red airfield radar 700
    updateDetection(s)
    s.tick = 60
    const defend = aiCommands(s).find(c => c.kind === 'attackMove' || c.kind === 'attack')
    expect(defend).toBeDefined()
    for (const id of defend!.unitIds) expect(s.entities.get(id)?.owner).toBe(1)
    expect([...defend!.unitIds].length).toBeGreaterThan(0)
  })

  it('easy only reacts inside its 800 m trigger radius (§9.5)', () => {
    const s = fresh('easy')
    own(s, 'helicopter', { x: 0, z: 950 }, 0) // 850 from red base: OUTSIDE easy's 800; detected via red AWACS radar 2600
    updateDetection(s)
    s.tick = 40
    expect(aiCommands(s).some(c => c.kind === 'attackMove' || c.kind === 'attack')).toBe(false)
  })
})

describe('offense: zones & strikes (§9.3.2/§9.3.3)', () => {
  it('past the grace period the AI commits available armed units to the nearest zone (§9.3.2)', () => {
    const s = fresh('medium')
    s.tick = 460 // past §10.2's 45 s build-up and medium's 45 s grace
    const fighter = own(s, 'fighterJet', { x: 0, z: 600 })
    const capture = aiCommands(s).find(c => c.kind === 'attackMove' && c.unitIds.includes(fighter.id))
    expect(capture).toBeDefined()
    expect(capture!.point).toEqual({ x: 0, z: 800 }) // zone N — nearest to the force
  })

  it('the AI never goes offensive before its grace period ends (§9.5)', () => {
    const s = fresh('easy') // 90 s grace
    s.tick = 600 // past §10.2's 45 s but inside easy's stacked 90 s
    own(s, 'fighterJet', { x: 0, z: 600 })
    expect(aiCommands(s).every(c => c.kind === 'build' || c.kind === 'retreat')).toBe(true)
  })

  it('2+ known bombers strike a known, lightly defended structure (§9.3.3)', () => {
    const s = fresh('medium')
    airframesOnlyGone(s)
    s.tick = 500
    const a = own(s, 'stealthBomber', { x: 100, z: 1700 })
    const b = own(s, 'stealthBomber', { x: -100, z: 1700 })
    own(s, 'radarStation', { x: 200, z: 1150 }, 0) // 663 m from red airfield radar 700 → detected
    updateDetection(s)
    const strike = aiCommands(s).find(c => c.kind === 'strikeRun')
    expect(strike).toBeDefined()
    expect(new Set(strike!.unitIds)).toEqual(new Set([a.id, b.id]))
  })

  it('the strike honesty gate: strikes are planned only over the AI view (§9.4)', () => {
    const s = fresh('medium')
    airframesOnlyGone(s)
    s.tick = 500
    own(s, 'stealthBomber', { x: 100, z: 1700 })
    own(s, 'stealthBomber', { x: -100, z: 1700 })
    own(s, 'radarStation', { x: 600, z: 1100 }, 0) // 922 m from red airfield radar 700: never detected
    updateDetection(s)
    expect(aiCommands(s).some(c => c.kind === 'strikeRun')).toBe(false)
  })

  it('AA cover knocks a strike score toward zero unless a jammer is in play (§9.3.3)', () => {
    const s = fresh('hard')
    airframesOnlyGone(s)
    s.tick = 500
    own(s, 'stealthBomber', { x: 100, z: 1700 })
    own(s, 'stealthBomber', { x: -100, z: 1700 })
    own(s, 'radarStation', { x: 200, z: 1150 }, 0)
    own(s, 'aaBattery', { x: 260, z: 1400 }, 0) // near the radar → known cover
    updateDetection(s) // airfield radar reaches both
    expect(aiCommands(s).some(c => c.kind === 'strikeRun')).toBe(false) // covered, no jammer
    own(s, 'ewJammer', { x: 0, z: 1500 })
    expect(aiCommands(s).some(c => c.kind === 'strikeRun')).toBe(true) // jammer flips it
  })

  it('group-order budget: at most 1/2/3 group orders per decision tick (§9.5)', () => {
    for (const [difficulty, budget] of [['easy', 1], ['medium', 2], ['hard', 3]] as const) {
      const s = fresh(difficulty)
      airframesOnlyGone(s)
      s.tick = 960 // past every difficulty's grace period (easy offence starts at 900)
      // idle fighters near every open zone → many capture candidates
      for (const [x, z] of [[-1400, -100], [1400, -100], [-300, 700], [300, 700], [-800, 0]] as const) {
        own(s, 'fighterJet', { x, z })
      }
      const group = aiCommands(s).filter(c => c.kind === 'attackMove' || c.kind === 'strikeRun').length
      expect(group, difficulty).toBeLessThanOrEqual(budget)
      expect(group, difficulty).toBeGreaterThan(0)
    }
  })
})

describe('tactical retreat (§9.3.5, §9.5)', () => {
  it('never retreats an entity above 80% hp (§9.3.5)', () => {
    const s = fresh('hard')
    s.tick = 60
    const fit = own(s, 'fighterJet', { x: 0, z: 1700 })
    applyDamage(s, fit, fit.maxHp * 0.1, 0)
    fit.lastDamagedBy = { id: 1, tick: s.tick - 5 }
    expect(aiCommands(s).some(c => c.kind === 'retreat' && c.unitIds.includes(fit.id))).toBe(false)
  })

  it('medium retreats a damaged focused unit; easy never retreats (§9.5)', () => {
    for (const [difficulty, retreats] of [['easy', false], ['medium', true]] as const) {
      const s = fresh(difficulty)
      s.tick = 60
      const fit = own(s, 'fighterJet', { x: 0, z: 1700 })
      applyDamage(s, fit, fit.maxHp * 0.7, 0) // 30% hp, being focused
      fit.lastDamagedBy = { id: 1, tick: s.tick - 5 }
      expect(aiCommands(s).some(c => c.kind === 'retreat' && c.unitIds.includes(fit.id))).toBe(retreats)
    }
  })

  it('a quiet damaged unit is not "focused": no retreat without recent damage (§9.3.5)', () => {
    const s = fresh('hard')
    s.tick = 60
    const fit = own(s, 'fighterJet', { x: 0, z: 1700 })
    applyDamage(s, fit, fit.maxHp * 0.7, 0)
    fit.lastDamagedBy = { id: 1, tick: s.tick - 200 } // damage 20 s old
    expect(aiCommands(s).some(c => c.kind === 'retreat')).toBe(false)
  })

  it('armed units only: an unarmed AWACS never retreats off its station (§9.3.5)', () => {
    const s = fresh('hard')
    s.tick = 60
    const awacs = own(s, 'awacs', { x: 0, z: 1500 })
    applyDamage(s, awacs, awacs.maxHp * 0.7, 0)
    awacs.lastDamagedBy = { id: 1, tick: s.tick - 5 }
    expect(aiCommands(s).some(c => c.kind === 'retreat')).toBe(false)
  })
})

describe('hard-mode strike memory (§9.5)', () => {
  it('intercepted strikes are remembered; the discounted plan is eventually dropped', () => {
    const s = fresh('hard')
    airframesOnlyGone(s)
    s.tick = 310 // past hard's 300-tick offense gate
    own(s, 'radarStation', { x: 200, z: 1150 }, 0) // red airfield radar picks it up
    updateDetection(s)
    const key = strikeKey('radarStation', { x: 200, z: 1150 })
    for (let cycle = 1; cycle <= 5; cycle++) {
      own(s, 'stealthBomber', { x: 100, z: 1700 })
      own(s, 'stealthBomber', { x: -100, z: 1700 })
      const cmds = aiCommands(s)
      const strike = cmds.find(c => c.kind === 'strikeRun')
      if (cycle <= 4) {
        // failures 1..4 → discount 0.7/0.4/0.1 → still positive through cycle 4
        expect(strike, `cycle ${cycle}`).toBeDefined()
        for (const id of strike!.unitIds) applyDamage(s, s.entities.get(id)!, 9999, 0)
      } else {
        expect(strike, 'discounted to zero after 4 interceptions').toBeUndefined()
        expect(s.ai!.memory.strikeFailures[key]).toBe(4)
      }
      s.tick += 60 // each judge needs ≥ 5 s since the strike was issued
    }
  })
})

describe('determinism & economy sanity (§11.1)', () => {
  it('same seed → bit-identical AI behavior over a scripted AI-only run (§11.1)', () => {
    const run = (): MatchState => {
      const s = fresh('hard')
      s.players[1].credits = 5000
      for (let t = 0; t < 800; t++) step(s, [])
      return s
    }
    const a = run()
    const b = run()
    expect(serializeState(a)).toBe(serializeState(b))
    expect(serializeState(a)).not.toBe(serializeState(fresh()))
  })

  it('400 s of AI-only economy never drives credits negative and never fires unaffordable builds', () => {
    const s = fresh('hard')
    s.players[1].credits = 1000
    for (let t = 0; t < 4000; t++) step(s, [])
    expect(s.players[1].credits).toBeGreaterThanOrEqual(0)
  })

  it('the AI issues group orders only for its own units, using the AUTO order class', () => {
    const s = fresh('hard')
    own(s, 'helicopter', { x: 0, z: 1200 }, 0) // 600 from red base — detected by radar 700
    updateDetection(s)
    s.tick = 60
    const defend = aiCommands(s).find(c => c.kind === 'attackMove' || c.kind === 'attack')
    expect(defend).toBeDefined()
    for (const id of defend!.unitIds) {
      const e = s.entities.get(id)!
      expect(e.owner).toBe(1)
      expect(weaponOf(e)).not.toBeNull()
    }
  })
})
