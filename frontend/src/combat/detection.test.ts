// Phase 3: detection & fog-of-war (design.md §5) — range/signature boundaries,
// cloud mods, jamming, AWACS aura + LOS wiring, ghost hysteresis, per-player view.
import { describe, expect, it } from 'vitest'
import { createMatch, deserializeState, serializeState, step, spawnEntity, isStructure, isSquadron } from './sim'
import { applyDamage, alive } from './units'
import { DETECTION_HYST_TICKS, detectRange, isDetected, signatureMod, updateDetection, visibilityOf, visibleStateFor } from './detection'
import type { Entity, MatchState, PlayerId, Vec2 } from './types'

/** structures + airframes wiped, id counter kept — a minimal detection scene */
const arena = (): MatchState => {
  const s = createMatch([3, 1, 4, 1])
  s.entities.clear()
  return s
}

const run = (s: MatchState, ticks: number): void => {
  for (let t = 0; t < ticks; t++) step(s, [])
}

const jet = (s: MatchState, owner: PlayerId, pos: Vec2): Entity => spawnEntity(s, { owner, kind: 'fighterJet', pos })

/** fog boundary probe: direct detection calls at one tick keep the previous
 * 5 s hysteresis alive, so re-checks run at a lapsed tick */
const visible = (s: MatchState, player: PlayerId, e: Entity): boolean => visibilityOf(e, player, s.tick) === 'VISIBLE'

describe('detection range & signature (§5.1/§5.2)', () => {
  it('a radar emitter spots past its sight: boundary at exactly the radar range', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'interceptor', pos: { x: 0, z: -350 } }) // radar 1000, sight 600
    const target = jet(s, 1, { x: 1000, z: -350 })
    updateDetection(s)
    expect(visible(s, 0, target)).toBe(true)
    target.pos = { x: 1000.5, z: -350 } // 0.5 past the gate
    s.tick += 100 // lapse the earlier refresh
    updateDetection(s)
    expect(visible(s, 0, target)).toBe(false)
  })

  it('stealth bomber baseline signature 0.3 (§5.2): gate at 0.3 × radar', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'interceptor', pos: { x: 0, z: -350 } }) // 1000 × 0.3 = 300
    const bomber = spawnEntity(s, { owner: 1, kind: 'stealthBomber', pos: { x: 300, z: -350 } })
    updateDetection(s)
    expect(visible(s, 0, bomber)).toBe(true)
    bomber.pos = { x: 300.5, z: -350 }
    s.tick += 100
    updateDetection(s)
    expect(visible(s, 0, bomber)).toBe(false)
  })

  it('stealth 0.6 while within 15 s of firing (§5.2 exposure row)', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'interceptor', pos: { x: 0, z: -350 } }) // 1000 × 0.6 = 600
    const bomber = spawnEntity(s, { owner: 1, kind: 'stealthBomber', pos: { x: 600, z: -350 } })
    updateDetection(s)
    expect(visible(s, 0, bomber)).toBe(false) // baseline 0.3 hides it at 600
    s.tick += 100
    bomber.exposedUntilTick = s.tick + 10 // "within 15 s of firing", relative to the lapsed tick
    updateDetection(s)
    expect(visible(s, 0, bomber)).toBe(true)
    bomber.pos = { x: 600.5, z: -350 }
    s.tick += 100
    updateDetection(s)
    expect(visible(s, 0, bomber)).toBe(false)
  })

  it('clouds: target inside × 0.5 alone (boundary 450 of a 900 fighter radar)', () => {
    const s = arena()
    // detector at (-1750, -350) is 650 from cloud C1 — outside; target rides at 450
    spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: -1750, z: -350 } })
    const target = jet(s, 1, { x: -1300, z: -350 }) // exactly inside C1 and exactly 450 away
    updateDetection(s)
    expect(visible(s, 0, target)).toBe(true)
    target.pos = { x: -1299.5, z: -350 }
    s.tick += 100
    updateDetection(s)
    expect(visible(s, 0, target)).toBe(false)
  })

  it('clouds: detector inside × 0.75 alone (boundary 675)', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: -1100, z: -350 } }) // C1 center
    const target = jet(s, 1, { x: -425, z: -350 }) // 675 away, outside every cloud
    updateDetection(s)
    expect(visible(s, 0, target)).toBe(true)
    target.pos = { x: -424.5, z: -350 }
    s.tick += 100
    updateDetection(s)
    expect(visible(s, 0, target)).toBe(false)
  })

  it('clouds stack to × 0.375 when both ends sit in clouds (§5.5)', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'radarStation', pos: { x: -1100, z: -350 } }) // C1
    const target = jet(s, 1, { x: 0, z: 0 }) // C3 center: d ≈ 1154.3
    updateDetection(s)
    expect(visible(s, 0, target)).toBe(false) // 2400 × 0.75 × 0.5 = 900 < 1154.3
    target.pos = { x: 0, z: -280.5 } // outside C3 (280.5 > 280); d ≈ 1102
    s.tick += 100
    updateDetection(s)
    expect(visible(s, 0, target)).toBe(true) // 2400 × 0.75 = 1800
    // target-only reading: station parked outside every cloud, target in C3
    const s2 = arena()
    spawnEntity(s2, { owner: 0, kind: 'radarStation', pos: { x: -1100, z: -700 } }) // 350 from C1: outside
    const far = jet(s2, 1, { x: 0, z: 0 }) // d ≈ 1303.8
    updateDetection(s2)
    expect(visible(s2, 0, far)).toBe(false) // 2400 × 0.5 = 1200 < 1303.8
  })

  it('squadron signature scales with aliveCount (§5.3): 3/12 → 0.5 + 0.125', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'radarStation', pos: { x: 0, z: -350 } }) // radar 2400
    const sq = spawnEntity(s, { owner: 1, kind: 'drone', pos: { x: 1500, z: -350 } })
    sq.aliveCount = 3 // 2400 × 0.625 = 1500
    updateDetection(s)
    expect(visible(s, 0, sq)).toBe(true)
    sq.pos = { x: 1500.5, z: -350 }
    s.tick += 100
    updateDetection(s)
    expect(visible(s, 0, sq)).toBe(false)
    sq.pos = { x: 1500, z: -350 }
    sq.aliveCount = 12 // fresh squadron: sig 1.0
    s.tick += 100
    updateDetection(s)
    expect(visible(s, 0, sq)).toBe(true)
  })
})

describe('jamming (§5.4)', () => {
  it('a jammer turns an AA battery OFF inside 1400; just outside it fires again', () => {
    const s = arena()
    spawnEntity(s, { owner: 1, kind: 'aaBattery', pos: { x: 0, z: -350 } })
    const bomber = spawnEntity(s, { owner: 0, kind: 'stealthBomber', pos: { x: 200, z: -350 } })
    const jam = spawnEntity(s, { owner: 0, kind: 'ewJammer', pos: { x: 1399.9, z: -350 } })
    run(s, 30)
    expect(bomber.hp).toBe(90)
    jam.pos = { x: 1400.1, z: -350 }
    run(s, 30)
    expect(bomber.hp).toBeLessThan(90)
  })

  it('a jammer halves an enemy radar emitter: the radar station only sees 1200', () => {
    const s = arena()
    spawnEntity(s, { owner: 1, kind: 'radarStation', pos: { x: 0, z: -350 } })
    const jam = spawnEntity(s, { owner: 0, kind: 'ewJammer', pos: { x: 700, z: -350 } })
    const target = jet(s, 0, { x: 1250, z: -350 })
    updateDetection(s)
    expect(visible(s, 1, target)).toBe(false) // 2400 × 0.5 = 1200 < 1250
    s.entities.delete(jam.id)
    s.tick += 100
    updateDetection(s)
    expect(visible(s, 1, target)).toBe(true) // full 2400 back
  })

  it('the AWACS radar is jam-hardened: 2600 holds inside a jam circle (§5.4)', () => {
    const s = arena()
    spawnEntity(s, { owner: 1, kind: 'awacs', pos: { x: 0, z: -350 } })
    spawnEntity(s, { owner: 0, kind: 'ewJammer', pos: { x: 1300, z: -350 } }) // inside 1400
    const target = jet(s, 0, { x: 2600, z: -350 }) // exactly the hardened range
    updateDetection(s)
    expect(visible(s, 1, target)).toBe(true)
  })
})

describe('AWACS aura (§5.7)', () => {
  it('grants friendly units radar + 500 within 1500; boundary at exactly 1500 from the AWACS', () => {
    const s = arena()
    const drone = spawnEntity(s, { owner: 0, kind: 'drone', pos: { x: 0, z: -350 } }) // sight 350, radar 0
    const awacs = spawnEntity(s, { owner: 0, kind: 'awacs', pos: { x: 1000, z: -350 } })
    const target = jet(s, 1, { x: 500, z: -350 })
    // the AWACS' own 2600 radar shadows any full-scene assertion, so the aura
    // boundary is pinned at the detector–target gate level (§5.7: radar + 500)
    expect(detectRange(s, drone, target, s.tick)).toBe(500)
    awacs.pos = { x: 1500, z: -350 } // exactly 1500 from the drone: aura still on
    expect(detectRange(s, drone, target, s.tick)).toBe(500)
    awacs.pos = { x: 1500.5, z: -350 } // outside the aura radius
    expect(detectRange(s, drone, target, s.tick)).toBe(350)
  })

  it('auras never stack: two AWACS in radius still grant only + 500', () => {
    const s = arena()
    const drone = spawnEntity(s, { owner: 0, kind: 'drone', pos: { x: 0, z: -350 } })
    spawnEntity(s, { owner: 0, kind: 'awacs', pos: { x: 1000, z: -350 } })
    spawnEntity(s, { owner: 0, kind: 'awacs', pos: { x: 1400, z: -350 } })
    const target = jet(s, 1, { x: 500, z: -350 })
    expect(detectRange(s, drone, target, s.tick)).toBe(500)
  })
})

describe('LOS wiring (§5.2)', () => {
  it('terrain blocks detection of a cruising jet but not between two over-flying AWACS', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'awacs', pos: { x: -900, z: 0 } })
    const jet1 = jet(s, 1, { x: -850, z: 1700 }) // cruise 450: segment crosses T1
    const awacs1 = spawnEntity(s, { owner: 1, kind: 'awacs', pos: { x: -850, z: 1700 } }) // cruise 900: over-flies
    updateDetection(s)
    expect(visible(s, 0, jet1)).toBe(false)
    expect(visible(s, 0, awacs1)).toBe(true)
  })
})

describe('ghost hysteresis (§5.6)', () => {
  it('detection persists exactly 5 s past the last sighting, then becomes a ghost', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'radarStation', pos: { x: 0, z: -350 } }) // 2400
    const target = jet(s, 1, { x: 2400, z: -350 })
    run(s, 1)
    expect(DETECTION_HYST_TICKS).toBe(50)
    expect(visibilityOf(target, 0, s.tick)).toBe('VISIBLE') // sighted at tick 0, live at tick 1
    target.pos = { x: 3000, z: -500 } // out of range forever after
    for (let t = 2; t <= 50; t++) {
      run(s, 1)
      expect(visibilityOf(target, 0, s.tick)).toBe('VISIBLE')
    }
    // exactly 5 s = tick 50; tick 51 is the first ghost tick
    run(s, 1)
    expect(visibilityOf(target, 0, s.tick)).toBe('GHOST')
    expect(visibilityOf(target, 0, 50)).toBe('VISIBLE') // the 5 s boundary itself
  })

  it('a ghost carries last-known position/heading and is excluded from live-state, never from detection', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'radarStation', pos: { x: 0, z: -350 } })
    const target = jet(s, 1, { x: 2400, z: -350 })
    target.heading = 1.25
    updateDetection(s)
    target.pos = { x: 3000, z: 0 } // slip away
    target.heading = 2.5
    s.tick += 100 // lapse the hysteresis
    updateDetection(s) // out of range: nothing refreshes
    expect(isDetected(target, 0, s.tick)).toBe(false)
    expect(visibilityOf(target, 0, s.tick)).toBe('GHOST')
    // the ghost still exists for the view with the last-seen snapshot
    const view = visibleStateFor(s, 0)
    const ghost = view.entities.find(e => e.id === target.id)
    expect(ghost?.visibility).toBe('GHOST')
    expect(ghost?.pos).toEqual({ x: 2400, z: -350 })
    expect(ghost?.heading).toBe(1.25)
  })

  it('ghost round-trips through serialization (§11.4)', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'radarStation', pos: { x: 0, z: -350 } })
    const target = jet(s, 1, { x: 2400, z: -350 })
    updateDetection(s)
    const info = target.detectedBy?.[0]
    s.tick = 60 // detection lapsed
    const restored = deserializeState(serializeState(s))
    expect(restored.entities.get(target.id)?.detectedBy?.[0]).toEqual(info)
    expect(visibilityOf(restored.entities.get(target.id)!, 0, 60)).toBe('GHOST')
  })

  it('a discovered structure leaves a 60 s wreck; an undiscovered one leaves nothing (§5.6)', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'radarStation', pos: { x: 0, z: -350 } })
    const aa = spawnEntity(s, { owner: 1, kind: 'aaBattery', pos: { x: 1000, z: -350 } })
    updateDetection(s)
    applyDamage(s, aa, 999, 1)
    run(s, 1)
    expect(alive(aa)).toBe(false)
    expect(s.wrecks.some(w => w.id === aa.id && w.seenBy[0])).toBe(true)
    expect(visibleStateFor(s, 0).wrecks.some(w => w.id === aa.id)).toBe(true)
    expect(visibleStateFor(s, 1).wrecks.some(w => w.id === aa.id)).toBe(true) // the owner mourns its own
    run(s, 600)
    expect(s.wrecks.length).toBe(0) // 60 s expiry
    expect(visibleStateFor(s, 0).wrecks.length).toBe(0)

    const s2 = arena()
    const quiet = spawnEntity(s2, { owner: 1, kind: 'aaBattery', pos: { x: 5000, z: 0 } }) // never seen by player 0
    applyDamage(s2, quiet, 999, 1)
    run(s2, 1)
    // the record exists for its owner (§5.6: the owner mourns its own loss) but
    // stays invisible in player 0's never-detecting view
    const wreck = s2.wrecks.find(w => w.id === quiet.id)!
    expect(wreck.seenBy).toEqual([false, true])
    expect(visibleStateFor(s2, 0).wrecks.length).toBe(0)
  })
})

describe('visibleStateFor (§11.2 filtered view)', () => {
  it('own units are always visible; undetected enemies are omitted entirely', () => {
    const s = arena()
    const own = spawnEntity(s, { owner: 0, kind: 'fighterJet', pos: { x: 0, z: 0 } })
    spawnEntity(s, { owner: 0, kind: 'radarStation', pos: { x: 0, z: 1000 } })
    const seen = jet(s, 1, { x: 1500, z: 1000 }) // station radar 2400 ≥ 1500
    const unseen = jet(s, 1, { x: 2900, z: 1000 }) // 2900 away: beyond every detector
    updateDetection(s)
    const view = visibleStateFor(s, 0)
    const ownView = view.entities.find(e => e.id === own.id)
    expect(ownView?.visibility).toBe('VISIBLE')
    expect(ownView?.owner).toBe(0)
    const seenView = view.entities.find(e => e.id === seen.id)
    expect(seenView?.visibility).toBe('VISIBLE')
    expect(seenView?.pos).toEqual({ x: 1500, z: 1000 })
    expect(view.entities.some(e => e.id === unseen.id)).toBe(false)
  })
})

describe('lastSeenTick (§11.2 RULING, phase-4 pre-flight: stamp intel staleness)', () => {
  it('VISIBLE view entities carry lastSeenTick = the view tick (age 0)', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'interceptor', pos: { x: 0, z: -500 } })
    const target = jet(s, 1, { x: 300, z: -500 })
    updateDetection(s)
    const view = visibleStateFor(s, 0).entities.find(e => e.id === target.id)!
    expect(view.visibility).toBe('VISIBLE')
    expect(view.lastSeenTick).toBe(s.tick)
  })

  it('GHOST view entities carry the last refresh tick (untilTick − 50): the ghost position is honest to that stamp (§5.6)', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'interceptor', pos: { x: 0, z: -500 } })
    const target = jet(s, 1, { x: 300, z: -500 })
    updateDetection(s) // refresh at tick 0 → untilTick 50
    s.tick += 100 // lapsed hysteresis, ghost
    const info = target.detectedBy![0]!
    const view = visibleStateFor(s, 0).entities.find(e => e.id === target.id)!
    expect(view.visibility).toBe('GHOST')
    expect(view.lastSeenTick).toBe(info.untilTick - DETECTION_HYST_TICKS)
    expect(view.lastSeenTick).toBe(0)
  })

  it('re-detection refreshes the stamp; the field round-trips through serialization (§11.4)', () => {
    const s = arena()
    spawnEntity(s, { owner: 0, kind: 'interceptor', pos: { x: 0, z: -500 } })
    const target = jet(s, 1, { x: 300, z: -500 })
    s.tick = 60
    updateDetection(s) // fresh refresh at tick 60
    expect(visibleStateFor(s, 0).entities.find(e => e.id === target.id)!.lastSeenTick).toBe(60)
    const restored = deserializeState(serializeState(s))
    expect(restored.entities.get(target.id)?.detectedBy?.[0]?.lastSeenTick).toBe(60)
  })
})

describe('detection helpers', () => {
  it('signatureMod: stealth 0.3/0.6, squadron strength scaling, 1.0 elsewhere (§5.2/§5.3)', () => {
    const bomber = spawnEntity(arena(), { owner: 1, kind: 'stealthBomber', pos: { x: 0, z: 0 } })
    expect(signatureMod(bomber, 0)).toBe(0.3)
    bomber.exposedUntilTick = 10
    expect(signatureMod(bomber, 9)).toBe(0.6)
    expect(signatureMod(bomber, 10)).toBe(0.3) // exposure window ends at the tick
    const sq = spawnEntity(arena(), { owner: 1, kind: 'drone', pos: { x: 0, z: 0 } })
    sq.aliveCount = 3
    expect(signatureMod(sq, 0)).toBeCloseTo(0.5 + 0.5 * (3 / 12), 12)
    const f = spawnEntity(arena(), { owner: 1, kind: 'fighterJet', pos: { x: 0, z: 0 } })
    expect(signatureMod(f, 0)).toBe(1)
  })

  it('spawned kinds still sanity-checked in the fog era', () => {
    const s = arena()
    expect(isStructure(spawnEntity(s, { owner: 0, kind: 'radarStation', pos: { x: 0, z: 0 } }).kind)).toBe(true)
    expect(isSquadron(spawnEntity(s, { owner: 0, kind: 'drone', pos: { x: 0, z: 0 } }))).toBe(true)
  })
})
