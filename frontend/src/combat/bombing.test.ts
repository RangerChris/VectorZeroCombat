// Phase 3: bombing strike-run (design.md §4.5/§8.5) — release geometry, bomb
// flight, blast, cooldown, exposure window, egress, and the §8.8 rule that a
// released bomb's egress cannot be aborted.
import { describe, expect, it } from 'vitest'
import { createMatch, step, spawnEntity } from './sim'
import { applyCommand } from './commands'
import { BOMB_BLAST_RADIUS, BOMB_EXPOSE_TICKS, BOMB_SPEED, STRIKE_DIVE_DIST, tickBombs } from './bombing'
import { BOMB_DAMAGE, bombDamage } from './effectiveness'
import { visibilityOf } from './detection'
import { distance } from './world'
import type { MatchState, PlayerId, Vec2 } from './types'

const arena = (): MatchState => {
  const s = createMatch([3, 1, 4, 1])
  s.entities.clear()
  return s
}

const run = (s: MatchState, ticks: number): void => {
  for (let t = 0; t < ticks; t++) step(s, [])
}

const strike = (s: MatchState, playerId: PlayerId, bomberId: number, target: { point?: Vec2; targetId?: number }): void => {
  applyCommand(s, { playerId, kind: 'strikeRun', unitIds: [bomberId], ...target })
}

describe('bomb damage numbers (§3 bomb row)', () => {
  it('380 base with the matrix multipliers; the STEALTH cell is n/a (never self-hitting)', () => {
    expect(BOMB_DAMAGE).toBe(380)
    expect(BOMB_BLAST_RADIUS).toBe(160)
    expect(bombDamage('STRUCT')).toBe(760) // one-pass kill on every purchasable structure
    expect(bombDamage('LIGHT')).toBe(456)
    expect(bombDamage('FIGHTER')).toBeCloseTo(266, 9)
    expect(bombDamage('HELI')).toBe(342)
    expect(bombDamage('ITC')).toBe(304)
    expect(bombDamage('SUPPORT')).toBe(608)
    expect(bombDamage('STEALTH')).toBe(0)
  })
})

describe('strike-run mechanics (§4.5)', () => {
  it('releases one bomb at ~300 m from the target, aimed along the run heading', () => {
    const s = arena()
    const bomber = spawnEntity(s, { owner: 0, kind: 'stealthBomber', pos: { x: 0, z: -350 } })
    const impact: Vec2 = { x: 1400, z: -350 }
    strike(s, 0, bomber.id, { point: impact })
    let releaseTick = -1
    for (let t = 0; t < 300 && releaseTick < 0; t++) {
      step(s, [])
      if (s.bombs.length === 1) releaseTick = s.tick - 1 // bombs move on their spawn tick (§4.1 step 7)
    }
    expect(releaseTick).toBeGreaterThan(0)
    const bomb = s.bombs[0]
    expect(bomb.impact).toEqual(impact) // projected impact point
    expect(distance(bomber.pos, impact)).toBeLessThanOrEqual(300) // released inside the 300 m window
    expect(distance(bomber.pos, impact)).toBeGreaterThan(290) // ...but not on top of it
    expect(distance(bomb.pos, bomber.pos)).toBeCloseTo(BOMB_SPEED * 0.1, 9) // spawned at the bomber, moved its first tick
    const dx = impact.x - bomb.pos.x
    const dz = impact.z - bomb.pos.z
    expect(bomb.heading).toBeCloseTo(Math.atan2(dz, dx), 12) // aimed at the impact
    expect(bomber.exposedUntilTick).toBe(releaseTick + BOMB_EXPOSE_TICKS) // 15 s exposure
    expect(bomber.lastBombTick).toBe(releaseTick)
    expect(bomber.orderState).toBe('STRIKE_EGRESS')
    expect(STRIKE_DIVE_DIST).toBe(1200) // the §4.5 dive marker (cosmetic; release stays the only gate)
  })

  it('the in-flight bomb moves at 60 u/s along its heading (§4.5 velocity)', () => {
    const s = arena()
    const bomber = spawnEntity(s, { owner: 0, kind: 'stealthBomber', pos: { x: 0, z: -350 } })
    strike(s, 0, bomber.id, { point: { x: 1400, z: -350 } })
    for (let t = 0; t < 300 && s.bombs.length === 0; t++) step(s, [])
    const bomb = s.bombs[0]
    const start = { x: bomb.pos.x, z: bomb.pos.z }
    step(s, [])
    expect(distance(bomb.pos, start)).toBeCloseTo(BOMB_SPEED * 0.1, 9) // 6 m per tick
  })

  it('detonates on the impact point: 160 m blast, edge exact, friendly fire applied', () => {
    const s = arena()
    const bomber = spawnEntity(s, { owner: 0, kind: 'stealthBomber', pos: { x: 0, z: -350 } })
    const ownAirfield = spawnEntity(s, { owner: 0, kind: 'airfield', pos: { x: 1250, z: -350 } }) // 150 m: caught in the blast
    const atEdge = spawnEntity(s, { owner: 0, kind: 'aaBattery', pos: { x: 1560, z: -350 } }) // exactly 160
    const justOut = spawnEntity(s, { owner: 0, kind: 'supplyDepot', pos: { x: 1560.5, z: -350 } }) // 160.5: untouched
    strike(s, 0, bomber.id, { point: { x: 1400, z: -350 } })
    run(s, 320) // ingress ~150 ticks + a 50-tick bomb flight, plus egress
    expect(ownAirfield.hp).toBe(1800 - 760) // friendly fire is applied
    expect(atEdge.hp).toBeLessThanOrEqual(0) // 760 kills a 260 HP battery at the blast edge
    expect(justOut.hp).toBe(200) // 0.5 m past the 160 m radius: no damage
  })

  it('min 10 s between releases from the same bomber: the next run holds at the release point', () => {
    const s = arena()
    const bomber = spawnEntity(s, { owner: 0, kind: 'stealthBomber', pos: { x: 0, z: -350 } })
    strike(s, 0, bomber.id, { point: { x: 1400, z: -350 } })
    let first = -1
    for (let t = 0; t < 300 && first < 0; t++) {
      step(s, [])
      if (s.bombs.length === 1) first = s.tick - 1
    }
    expect(first).toBeGreaterThan(0)
    strike(s, 0, bomber.id, { point: { x: 1400, z: -350 } }) // next run ordered at once (§4.5)
    for (let t = 0; t < 300 && bomber.lastBombTick === first; t++) step(s, [])
    expect(bomber.lastBombTick).toBeDefined()
    expect(bomber.lastBombTick! - first).toBe(100) // exactly the 10 s cooldown floor
  })

  it('release exposes the bomber 15 s at the 0.6 signature to a 2400-radar watcher', () => {
    const s = arena()
    const bomber = spawnEntity(s, { owner: 0, kind: 'stealthBomber', pos: { x: 0, z: -350 } })
    spawnEntity(s, { owner: 1, kind: 'radarStation', pos: { x: 1700, z: -1150 } })
    strike(s, 0, bomber.id, { point: { x: 1400, z: -350 } })
    run(s, 1)
    expect(bomber.exposedUntilTick).toBeUndefined() // dark while ingress is far (0.3 × 2400 = 720)
    expect(visibilityOf(bomber, 1, s.tick)).toBe('HIDDEN')
    let release = -1
    for (let t = 0; t < 300 && release < 0; t++) {
      step(s, [])
      if (s.bombs.length === 1) release = s.tick - 1
    }
    expect(release).toBeGreaterThan(0)
    expect(visibilityOf(bomber, 1, s.tick)).toBe('VISIBLE') // 0.6 × 2400 = 1440 ≥ the watcher distance (1000)
    // 15 s of exposure: every in-range tick re-freshens; the run ends at release+149
    run(s, 148)
    expect(visibilityOf(bomber, 1, s.tick)).toBe('VISIBLE')
    // the final refresh set until = release+199: 5 s of hysteresis past the exposure
    run(s, 50)
    expect(visibilityOf(bomber, 1, s.tick)).toBe('VISIBLE')
    run(s, 1)
    expect(visibilityOf(bomber, 1, s.tick)).toBe('GHOST')
  })

  it('a dead target aborts the run to egress without a release (§8.5)', () => {
    const s = arena()
    const bomber = spawnEntity(s, { owner: 0, kind: 'stealthBomber', pos: { x: 0, z: -350 } })
    const target = spawnEntity(s, { owner: 1, kind: 'radarStation', pos: { x: 1400, z: -350 } })
    strike(s, 0, bomber.id, { targetId: target.id })
    run(s, 50) // mid-ingress
    s.entities.delete(target.id)
    step(s, [])
    expect(s.bombs.length).toBe(0)
    expect(bomber.exposedUntilTick).toBeUndefined()
    expect(bomber.orderState).toBe('STRIKE_EGRESS')
    run(s, 400) // egress (1200 from the frozen impact) completes the run
    expect(bomber.orderQueue.length).toBe(0)
    expect(bomber.orderState).toBe('IDLE')
  })

  it('egress continues along the run heading, then reverts to the next order (§4.5)', () => {
    const s = arena()
    const bomber = spawnEntity(s, { owner: 0, kind: 'stealthBomber', pos: { x: 0, z: -350 } })
    applyCommand(s, { playerId: 0, kind: 'move', unitIds: [bomber.id], point: { x: 2500, z: -350 } }) // ordered first: the next order
    strike(s, 0, bomber.id, { point: { x: 1400, z: -350 } }) // queued after it: becomes the head
    expect(bomber.orderQueue[0].order.kind).toBe('strikeRun')
    expect(bomber.orderQueue[1].order.kind).toBe('move')
    for (let t = 0; t < 800 && bomber.orderQueue.length > 1; t++) step(s, [])
    expect(bomber.orderQueue.length).toBe(1) // the run completed and popped, nothing left early
    for (let t = 0; t < 600 && bomber.orderQueue.length > 0; t++) step(s, [])
    expect(distance(bomber.pos, { x: 2500, z: -350 })).toBeLessThan(15)
    expect(bomber.orderState).toBe('IDLE')
  })

  it('a retreat ordered mid-egress waits: released-bomb egress cannot be aborted (§8.8/§8.7)', () => {
    const s = arena()
    const bomber = spawnEntity(s, { owner: 0, kind: 'stealthBomber', pos: { x: 0, z: -350 } })
    strike(s, 0, bomber.id, { point: { x: 1400, z: -350 } })
    let release = -1
    for (let t = 0; t < 300 && release < 0; t++) {
      step(s, [])
      if (s.bombs.length === 1) release = s.tick - 1
    }
    expect(release).toBeGreaterThan(0)
    const egressHeading = bomber.heading
    applyCommand(s, { playerId: 0, kind: 'retreat', unitIds: [bomber.id] })
    expect(bomber.orderQueue[0].order.kind).toBe('strikeRun') // egress keeps the controls
    expect(bomber.orderQueue[1].order.kind).toBe('retreat') // the retreat waits behind it
    expect(bomber.orderState).toBe('STRIKE_EGRESS')
    // egress flies the run heading away from the impact, not toward the pad
    for (let t = 0; t < 300 && bomber.orderQueue.length > 1; t++) {
      step(s, [])
      if (bomber.orderQueue.length > 1) {
        expect(bomber.retreatDocked).toBeUndefined()
        expect(bomber.orderState).toBe('STRIKE_EGRESS')
      }
    }
    expect(bomber.heading).toBeCloseTo(egressHeading, 9) // straight through the egress
    // the waiting retreat now takes over and docks the bomber at its pad
    for (let t = 0; t < 700 && !bomber.retreatDocked; t++) step(s, [])
    expect(bomber.retreatDocked).toBe(true)
    expect(bomber.orderState).toBe('DOCKED')
  })

  it('an enemy-side bomber stamps and re-stamps bomb visibility while it is tracked (§5.6)', () => {
    const s = arena()
    const bomber = spawnEntity(s, { owner: 1, kind: 'stealthBomber', pos: { x: 1400, z: -350 } })
    spawnEntity(s, { owner: 0, kind: 'radarStation', pos: { x: 0, z: -350 } })
    bomber.exposedUntilTick = s.tick + 150 // rig: 0.6 signature inside the station's reach (1440)
    strike(s, 1, bomber.id, { point: { x: 0, z: -350 } })
    let release = -1
    for (let t = 0; t < 300 && release < 0; t++) {
      step(s, [])
      if (s.bombs.length === 1) release = s.tick - 1
    }
    expect(release).toBeGreaterThan(0)
    // the exposure rig was up from tick 0, so the station tracked the bomber on
    // both sides of the release: the bomb is visible to player 0 throughout
    expect(s.bombs[0].visibleTo).toEqual([true, true])
    bomber.pos = { x: 3000, z: 0 } // slip away: the stamp rides the 5 s hysteresis
    step(s, [])
    expect(s.bombs[0].visibleTo).toEqual([true, true])
    for (let t = 0; t < 100; t++) step(s, [])
    expect(s.bombs.length).toBe(0) // the bomb still flew its course to the impact
  })

  it('a bomb keeps flying and detonates even after its bomber is gone', () => {
    const s = arena()
    const bomber = spawnEntity(s, { owner: 0, kind: 'stealthBomber', pos: { x: 0, z: -350 } })
    const target = spawnEntity(s, { owner: 1, kind: 'radarStation', pos: { x: 1400, z: -350 } })
    strike(s, 0, bomber.id, { point: { x: 1400, z: -350 } })
    for (let t = 0; t < 300 && s.bombs.length === 0; t++) step(s, [])
    expect(s.bombs.length).toBe(1)
    s.entities.delete(bomber.id) // the launch platform is shot down mid-flight
    step(s, [])
    expect(s.bombs.length).toBe(1) // the stamp is frozen, the flight is not cancelled
    for (let t = 0; t < 100 && s.bombs.length > 0; t++) step(s, [])
    expect(s.bombs.length).toBe(0) // detonated on schedule
    expect(target.hp).toBe(150 - 760) // ...and the blast landed
  })

  it('dead-in-map units are skipped by the blast sweep (no posthumous damage)', () => {
    const s = arena()
    const sq = spawnEntity(s, { owner: 1, kind: 'drone', pos: { x: 0, z: -350 } })
    sq.aliveCount = 0 // dead but not yet pruned
    s.bombs.push({
      owner: 0,
      pos: { x: 0, z: -350 },
      heading: 0,
      impact: { x: 0, z: -350 },
      bomberId: 999,
      visibleTo: [true, false],
    })
    tickBombs(s)
    expect(sq.carryDamage).toBe(0) // the dead slot never ate blast damage
    expect(s.bombs.length).toBe(0)
  })
})