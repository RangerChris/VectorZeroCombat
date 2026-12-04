// DEFECT PROOFS for D-P2-1 (fixed): structure caps (§2.2) are enforced at
// enqueue against standing + queued items of a kind, never standing alone.
// Kept as regression guards. The AA proof was re-pinned to the §2.2 RULING
// (QA phase 3): max 2 STANDING per base counting the starter, so with the
// starter alive only ONE extra battery ever enqueues.
import { describe, expect, it } from 'vitest'
import { createMatch, step } from './sim'
import { enqueueBuild } from './economy'
import { isStructure } from './units'
import type { MatchState } from './types'

type Seed = MatchState['seed']
const SEED: Seed = [11, 23, 5, 31]

function isolated(seed: Seed = SEED): MatchState {
  const s = createMatch(seed)
  for (const e of [...s.entities.values()]) if (!isStructure(e.kind)) s.entities.delete(e.id)
  return s
}

const run = (s: MatchState, ticks: number): void => {
  for (let t = 0; t < ticks; t++) step(s, [])
}

describe('DEFECT D-P2-1: structure caps bypassed via the build queue (§2.2)', () => {
  it('[RED until D-P2-1 fixed] queueing two radar stations builds two — max is 1', () => {
    const s = isolated()
    s.players[0].credits = 10_000
    expect(enqueueBuild(s, 0, 'radarStation')).toBe(true)
    expect(enqueueBuild(s, 0, 'radarStation'), 'second radar must be rejected while the first is queued').toBe(false)
    run(s, 400)
    const standing = [...s.entities.values()].filter(e => e.owner === 0 && e.kind === 'radarStation' && e.hp > 0)
    expect(standing.length, 'max 1 radar standing (§2.2)').toBe(1)
  })

  // §2.2 RULING (QA phase 3): the AA gate is `standing + queued >= 2` with the
  // starter's slot inside that budget.
  it('an AA standing budget of 2 (starter included) cannot be overflowed via the queue', () => {
    const s = isolated()
    s.players[0].credits = 20_000
    expect(enqueueBuild(s, 0, 'aaBattery'), 'only ONE extra enqueues while the starter stands').toBe(true)
    expect(enqueueBuild(s, 0, 'aaBattery'), '2nd extra must be rejected at enqueue (D-P2-1 model)').toBe(false)
    run(s, 400) // the single queued battery completes
    const total = [...s.entities.values()].filter(e => e.owner === 0 && e.kind === 'aaBattery' && e.hp > 0)
    expect(total.length, 'max 2 standing incl. starter (§2.2)').toBeLessThanOrEqual(2)
  })
})
