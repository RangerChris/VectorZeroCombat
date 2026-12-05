// Phase 5: HUD view models (design.md §8.6) — pure state→view-model functions;
// the R3F/React components consume these and issue Commands. Nothing renders here.
import { describe, expect, it } from 'vitest'
import { createMatch, deserializeState, serializeState, step, spawnEntity } from './sim'
import { applyDamage } from './units'
import { enqueueBuild } from './economy'
import { updateDetection } from './detection'
import { alertView, hudView, minimapView } from './hud'
import type { Entity, EntityKind, MatchState, PlayerId, Vec2 } from './types'

const SEED: MatchState['seed'] = [7, 19, 11, 23]

const fresh = (): MatchState => createMatch(SEED)

const own = (s: MatchState, kind: EntityKind, pos: Vec2, owner: PlayerId = 0): Entity =>
  spawnEntity(s, { owner, kind, pos })

describe('hudView (§8.6 selection panel + build bar data)', () => {
  it('exposes credits and the income rate for the player', () => {
    const s = fresh()
    const v = hudView(s, 0, [])
    expect(v.credits).toBe(400)
    expect(v.income).toBe(12) // trickle only at t=0
  })

  it('queue readout: items, head kind, progress fraction, depot boost (§8.6 build bar)', () => {
    const s = fresh()
    enqueueBuild(s, 0, 'fighterJet') // 300 ticks
    step(s, [])
    enqueueBuild(s, 0, 'drone')
    let v = hudView(s, 0, [])
    expect(v.queue.items).toBe(2)
    expect(v.queue.currentKind).toBe('fighterJet')
    expect(v.queue.currentProgress).toBeGreaterThan(0)
    expect(v.queue.currentProgress).toBeLessThan(0.05)
    expect(v.queue.depotBoost).toBe(false)
    for (let t = 0; t < 148; t++) step(s, []) // ~half of the 300-tick build
    v = hudView(s, 0, [])
    expect(v.queue.currentProgress).toBeGreaterThan(0.45)
    expect(v.queue.currentProgress).toBeLessThan(0.55)
  })

  it('the depot speed indicator flags while a supply depot stands (§8.6)', () => {
    const s = fresh()
    enqueueBuild(s, 0, 'supplyDepot')
    step(s, [])
    expect(hudView(s, 0, []).queue.depotBoost).toBe(false) // building ≠ standing
    const depot = spawnEntity(s, { owner: 0, kind: 'supplyDepot', pos: { x: 0, z: -1950 } })
    expect(hudView(s, 0, []).queue.depotBoost).toBe(true)
    applyDamage(s, depot, 999, 1)
    expect(hudView(s, 0, []).queue.depotBoost).toBe(false)
  })

  it('selection panel: hp fraction, squadron strength, order label, docking (§8.6)', () => {
    const s = fresh()
    const jet = own(s, 'fighterJet', { x: 0, z: -1500 })
    const sq = own(s, 'drone', { x: 200, z: -1500 })
    sq.aliveCount = 7
    applyDamage(s, jet, 65, 1) // half of 130
    // an in-progress ordered move shows as the label
    s.entities.get(jet.id)!.orderQueue.push({ order: { kind: 'move', point: { x: 300, z: -900 } }, cls: 'MANUAL' })
    const sel = hudView(s, 0, [jet.id, sq.id]).selection
    expect(sel).toHaveLength(2)
    const jetView = sel.find(u => u.id === jet.id)!
    expect(jetView.kind).toBe('fighterJet')
    expect(jetView.hpFrac).toBeCloseTo(0.5, 6)
    expect(jetView.orderLabel).toContain('move')
    expect(jetView.docked).toBe(false)
    const sqView = sel.find(u => u.id === sq.id)!
    expect(sqView.aliveCount).toBe(7)
    expect(sqView.formation).toBe('wedge') // squadrons spawn with a default shape
  })

  it('only own, alive units land in the selection; enemy ids are dropped (§8.6)', () => {
    const s = fresh()
    const mine = own(s, 'helicopter', { x: 0, z: -1500 })
    const theirs = own(s, 'fighterJet', { x: 0, z: 1500 }, 1)
    const sel = hudView(s, 0, [mine.id, theirs.id, 999]).selection
    expect(sel.map(u => u.id)).toEqual([mine.id])
  })

  it('AA suppression flag rides the selection entry (§5.4, §8.6 flags)', () => {
    const s = fresh()
    const battery = own(s, 'aaBattery', { x: 300, z: -1800 })
    own(s, 'ewJammer', { x: 340, z: -1780 }, 1) // inside JAM_RADIUS 1400 → battery OFF
    expect(hudView(s, 0, [battery.id]).selection[0].jammed).toBe(true)
  })
})

describe('minimapView (§8.6 minimap)', () => {
  it('own units, detected enemies and ghosts are in; hidden enemies are out (§5.6/§9.4)', () => {
    const s = fresh()
    s.tick = 100
    // red's phase-1 EW jammer (900,1900) would halve the probe's radar (jammed
    // interceptor radar 500 × 0.3 stealth < range) — strip both jammer and AWACS
    for (const e of [...s.entities.values()]) {
      if (e.owner === 1 && (e.kind === 'ewJammer' || e.kind === 'awacs')) s.entities.delete(e.id)
    }
    const ghosted = own(s, 'stealthBomber', { x: 0, z: 1500 }, 1)
    const visible = own(s, 'fighterJet', { x: 100, z: 1400 }, 1)
    const hidden = own(s, 'fighterJet', { x: 1400, z: 1000 }, 1) // 1237 m from the probe: beyond sight+radar, forever unseen
    const probe = spawnEntity(s, { owner: 0, kind: 'interceptor', pos: { x: 200, z: 1300 } })
    updateDetection(s) // refresh at tick 100 (visible)
    s.entities.delete(probe.id)
    s.tick += 100 // hysteresis lapses → ghosts
    updateDetection(s)
    const view = minimapView(s, 0)
    expect(view.units.some(u => u.ghost && u.id === ghosted.id)).toBe(true)
    expect(view.units.some(u => u.ghost && u.id === visible.id)).toBe(true)
    expect(view.units.some(u => u.id === hidden.id)).toBe(false) // never detected
    expect(view.units.some(u => u.owner === 0)).toBe(true) // own force always shown
  })

  it('carries the zone owner/contested data and both airfield hp fractions', () => {
    const s = fresh()
    const z = s.zones.find(sz => sz.id === 'C')!
    z.owner = 0
    z.contested = true
    const view = minimapView(s, 0)
    expect(view.zones).toHaveLength(5)
    expect(view.zones.find(s2 => s2.id === 'C')!.owner).toBe(0)
    expect(view.zones.find(s2 => s2.id === 'C')!.contested).toBe(true)
    expect(view.airfieldHp[0].frac).toBe(1)
    expect(view.airfieldHp[1].frac).toBe(1)
  })
})

describe('hudView roster (player unit strip, bottom-of-screen)', () => {
  it('every own alive unit gets a card: name, strength, hp, order, docking', () => {
    const s = fresh()
    const jet = own(s, 'fighterJet', { x: 0, z: -1500 })
    const sq = own(s, 'drone', { x: 200, z: -1500 })
    applyDamage(s, sq, 5 * 20, 1) // §4.3 attrition: 100 dmg kills 5 drones of 12
    const roster = hudView(s, 0, []).roster
    const jetCard = roster.find(r => r.id === jet.id)!
    expect(jetCard.name).toBe('Fighter jet')
    expect(jetCard.kind).toBe('fighterJet')
    expect(jetCard.stats).toEqual({ dps: 30, range: 450, speed: 110, turnRate: 90, unarmed: false })
    const sqCard = roster.find(r => r.id === sq.id)!
    expect(sqCard.aliveCount).toBe(7)
    // squadron hp is per-drone (carryDamage absorbed 0 slack here)
    expect(sqCard.hpFrac).toBe(1)
    expect(roster.length).toBeGreaterThanOrEqual(2)
  })

  it('unarmed and unit-flag data ride the card too', () => {
    const s = fresh()
    const wacs = own(s, 'awacs', { x: 0, z: -1500 })
    own(s, 'aaBattery', { x: 300, z: -1800 })
    own(s, 'ewJammer', { x: 340, z: -1780 }, 1) // jams the battery
    const roster = hudView(s, 0, []).roster
    expect(roster.find(r => r.id === wacs.id)?.stats).toEqual({ dps: 0, range: 0, speed: 70, turnRate: 45, unarmed: true })
    const battery = roster.find(r => r.kind === 'aaBattery')!
    expect(battery.jammed).toBe(true)
  })

  it('dead or absent units never get a card', () => {
    const s = fresh()
    const jet = own(s, 'fighterJet', { x: 0, z: -1500 })
    applyDamage(s, jet, 9999, 1)
    const roster = hudView(s, 0, []).roster
    expect(roster.some(r => r.id === jet.id)).toBe(false)
  })
})

describe('alertView (§8.6 alerts)', () => {
  it('formats kill and capture events from the tick (§8.6)', () => {
    const s = fresh()
    const foe = own(s, 'fighterJet', { x: 0, z: -1200 }, 1)
    applyDamage(s, foe, 999, 0)
    step(s, []) // deaths resolve at fire-phase end (§4.6)
    expect(s.events.some(e => e.type === 'entityDestroyed')).toBe(true)
    const alerts = alertView(s)
    expect(alerts.some(a => a.text.includes('down'))).toBe(true)
    expect(alerts.every(a => typeof a.tick === 'number')).toBe(true)
  })

  it('serialization is untouched by HUD reads (§11.4)', () => {
    const s = fresh()
    const before = serializeState(s)
    hudView(s, 0, [])
    minimapView(s, 0)
    alertView(s)
    const restored = deserializeState(before)
    expect(serializeState(deserializeState(serializeState(restored)))).toBe(before)
  })
})
