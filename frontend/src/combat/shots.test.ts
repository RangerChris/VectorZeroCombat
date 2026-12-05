// Cosmetic weapon-fire fx channel (design.md §4.1: damage stays instant — no
// projectile SIM semantics; shots are render data, excluded from serialization).
// Intel honesty (§9.4 player-side): a shot is visible only to players that see
// the SHOOTER (undetected units must not betray themselves by firing).
import { describe, expect, it } from 'vitest'
import { createMatch, deserializeState, serializeState, spawnEntity, step, isStructure } from './sim'
import { updateDetection } from './detection'

const arena = (): ReturnType<typeof createMatch> => {
  const s = createMatch([13, 37, 19, 7])
  for (const e of [...s.entities.values()]) if (!isStructure(e.kind)) s.entities.delete(e.id)
  return s
}

/** blue jet in range of a red AWACS (unarmed → only blue fires) */
const duel = () => {
  const s = arena()
  const shooter = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 100, z: 350 } })
  const target = spawnEntity(s, { owner: 1, kind: 'awacs', pos: { x: 200, z: 700 } })
  return { s, shooter, target }
}

describe('weapon-fire fx channel', () => {
  it('each fire tick records one shot: from, to, kind, owner', () => {
    const { s, shooter, target } = duel()
    s.tick = 60
    updateDetection(s) // pre-refresh: the auto-engage gate reads detection before firePhase
    step(s, [])
    expect(s.shots.length).toBe(1)
    const shot = s.shots[0]
    expect(shot.attackerKind).toBe('fighterJet')
    expect(shot.owner).toBe(0)
    expect(shot.from).toEqual({ x: shooter.pos.x, z: shooter.pos.z })
    expect(shot.to).toEqual({ x: target.pos.x, z: target.pos.z })
    expect(shot.visibleTo).toEqual([true, true]) // blue sees its own; red's AWACS watches the blue jet in return
  })

  it('no shot when the target is out of range, undetected, or unarmed targets cannot return fire', () => {
    const s = arena()
    const far = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 100, z: 350 } })
    spawnEntity(s, { owner: 1, kind: 'fighterJet', pos: { x: 200, z: 1500 } }) // 1150 away > range 450
    updateDetection(s)
    far.pos = { x: 2000, z: -1500 } // yank the watcher: target undetected now
    updateDetection(s)
    step(s, [])
    expect(s.shots.length).toBe(0)
  })

  it('shots are wiped at the start of every step (no accumulation)', () => {
    const { s } = duel()
    s.tick = 60
    updateDetection(s)
    step(s, [])
    const count = s.shots.length
    expect(count).toBe(1)
    step(s, []) // hysteresis keeps the target detected — the fire continues
    expect(s.shots.length).toBe(1) // new tick's shot, not 2
  })

  it('serialization excludes the fx channel: states differing only in shots hash identical (§11.4)', () => {
    const a = arena()
    const b = arena()
    const live = duel()
    live.s.tick = 60
    updateDetection(live.s)
    step(live.s, [])
    expect(live.s.shots.length).toBe(1)
    // same sim position, one with a populated fx buffer, one empty
    a.tick = 60
    b.tick = 60
    a.shots = live.s.shots
    expect(serializeState(a)).toBe(serializeState(b))
    const restored = deserializeState(serializeState(a))
    expect(restored.shots).toEqual([])
  })

  it('the tail gun answers undetected attackers — and tracers never betray an unseen shooter', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'awacs', pos: { x: 0, z: -1500 } }) // blue radar 2600 covers midfield
    const bomber = spawnEntity(s, { owner: 1, kind: 'stealthBomber', pos: { x: 500, z: -1000 } })
    // a blue helicopter tails the bomber at 250 m — but stealth hides it: 0.3 × sight 500 = 150 < 212
    const chaser = spawnEntity(s, { owner: 0, kind: 'helicopter', pos: { x: 350, z: -1150 } })
    bomber.lastDamagedBy = { id: chaser.id, tick: s.tick - 1 } // the chaser just shot the bomber
    updateDetection(s)
    step(s, [])
    // two tracers: the bomber's tail gun answers first (ascending ids), then the
    // chaser — it "sees" the bomber through the AWACS datalink (§5.7 shared detection)
    expect(s.shots.length).toBe(2)
    const shot = s.shots[0]
    expect(shot.owner).toBe(1)
    expect(shot.attackerKind).toBe('stealthBomber')
    expect(shot.to).toEqual({ x: chaser.pos.x, z: chaser.pos.z })
    expect(s.shots[1]).toMatchObject({ owner: 0, attackerKind: 'helicopter' }) // datalink engagement
    // the AWACS sees the bomber (930 ≥ 707) → both tracers are honest to watch
    expect(shot.visibleTo[0]).toBe(true)

    // blue loses all radar coverage → the same tail-gun fire becomes invisible
    s.entities.delete([...s.entities.values()].find(e => e.owner === 0 && e.kind === 'awacs')!.id)
    bomber.pos = { x: 100, z: -1150 } // still 250 m from the chaser, but past every blue radar now
    // jump past §5.6's 5 s hysteresis (the stale detection otherwise keeps the
    // chaser and the blue AA firing) and re-freshen the tail gun's 3 s window
    s.tick = 60
    bomber.lastDamagedBy = { id: chaser.id, tick: s.tick - 1 }
    updateDetection(s)
    s.shots = []
    step(s, [])
    expect(s.shots.length).toBe(1) // the tail gun keeps answering — it needs no detection
    const shot2 = s.shots[0]
    expect(shot2.owner).toBe(1)
    expect(shot2.visibleTo[0]).toBe(false) // nobody sees the shooter → nobody sees the tracer
    expect(shot2.visibleTo[1]).toBe(true) // red always sees its own fire
  })
})
