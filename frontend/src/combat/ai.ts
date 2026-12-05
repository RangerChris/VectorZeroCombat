// §9 enemy strategic AI: utility-scored decisions on a fixed cadence that is the
// only global knob (§9.2). Intel honesty (§9.4): the enemy side is read ONLY
// through visibleStateFor(…, 1) + wrecks; zone owner is PUBLIC knowledge (phase-4
// pre-flight ruling) while holds/captureTicks stay unread. The AI never sees
// player commands. No RNG anywhere — ties resolve to the lower enum index (§11.1).
// AI-issued unit orders enqueue as AUTO class (§8.8).
import { AIRFRAME_STATS, type AirframeKind } from './airframes'
import { JAM_RADIUS, visibleStateFor } from './detection'
import { alive, isStructure, weaponOf } from './units'
import { AIRFIELD_POS, ZONES, clampToMap, distance } from './world'
import type {
  AiDifficulty,
  AiMemory,
  Command,
  Entity,
  MatchState,
  StructureKind,
  Vec2,
  ViewEntity,
} from './types'

/** the three §9.5 levels; 'off' short-circuits before any of these are read */
type Active = Exclude<AiDifficulty, 'off'>

/** §9.5 exact deltas (only cadence is global, §9.2) */
export const AI_CADENCE: Record<Active, number> = { easy: 20, medium: 10, hard: 5 }
export const AI_BUILD_CAP: Record<Active, number> = { easy: 2, medium: 3, hard: 4 }
export const AI_GROUP_BUDGET: Record<Active, number> = { easy: 1, medium: 2, hard: 3 }
/** §9.5 grace before the FIRST aggressive action; §10.2's global 45 s build-up
 * (cap off, AI passive) applies to everyone — easy stacks on top (§10.2 note) */
export const AI_OFFENSE_START: Record<Active, number> = { easy: 900, medium: 450, hard: 300 }
const BASE_THREAT_RANGE: Record<Active, number> = { easy: 800, medium: 1200, hard: 1200 }
const RETREAT_HP: Record<Active, number> = { easy: 0, medium: 0.35, hard: 0.45 }

const FOCUS_TICKS = 50 // §9.3.5: damage taken within the last 5 s = "being focused"
const RETREAT_HP_CEILING = 0.8 // §9.3.5: never retreat an entity above 80% hp
const IDEAL_MIX: Record<AirframeKind, number> = {
  fighterJet: 0.3, drone: 0.25, interceptor: 0.2, helicopter: 0.1, stealthBomber: 0.1, awacs: 0.03, ewJammer: 0.02,
}
/** §9.3.1 hard counter-picking: detected threat kind ⇒ build weight spikes for the answer */
const ANSWER: Partial<Record<AirframeKind, AirframeKind>> = {
  drone: 'fighterJet', fighterJet: 'fighterJet', interceptor: 'fighterJet',
  helicopter: 'interceptor', stealthBomber: 'interceptor', awacs: 'fighterJet', ewJammer: 'fighterJet',
}
const THREAT_SPIKE = 0.8
/** §9.3.3 strike targets: structure value × (1 − aaCover) × jammer factor */
const STRUCTURE_VALUE: Record<StructureKind, number> = { airfield: 100, radarStation: 70, aaBattery: 55, supplyDepot: 40 }
const AA_DANGER_RADIUS = 1500
const ZONE_UNITS = 4 // per capture group
const STRIKE_JUDGE_TICKS = 50 // watch an issued strike ≥ 5 s before calling it failed
const STRIKE_DISCOUNT = 0.3 // §9.5 hard: score × max(0, 1 − 0.3 × failures)

/** candidate enum order for the §11.1 tie rule: §9.3 lists capture(1) before
 * strike(2) before defend(3); retreat is a per-unit sub-decision, exempt */
const ENUM = { zone: 0, strike: 1, defend: 2 } as const

export function strikeKey(kind: StructureKind, pos: Vec2): string {
  return `${kind}:${Math.round(pos.x)}:${Math.round(pos.z)}`
}

// --- available-force helpers (own side = full truth; enemy side = view only) --

/** §9.4: own units are never fogged, so internal state (docking, queue head)
 * is legitimate to read; everything enemy comes from the view */
function ownUnits(state: MatchState): Entity[] {
  return [...state.entities.values()].filter(e => e.owner === 1 && !isStructure(e.kind) && alive(e))
}

/** orderable = not docked, not already retreating mid-flight, not mid strike-run */
function orderable(state: MatchState, e: Entity): boolean {
  if (e.retreatDocked) return false
  if (e.dockedUntilTick !== undefined && e.dockedUntilTick > state.tick) return false
  const head = e.orderQueue[0]
  return (!head || (head.order.kind !== 'retreat' && head.order.kind !== 'strikeRun'))
}

const armed = (e: Entity): boolean => weaponOf(e) !== null
const bomber = (e: Entity): boolean => e.kind === 'stealthBomber'

/** §9.3.2 force centroid over orderable armed units (empty ⇒ own base) */
function centroidOf(units: Entity[]): Vec2 {
  if (units.length === 0) return AIRFIELD_POS[1]
  const sum = units.reduce((acc, e) => ({ x: acc.x + e.pos.x, z: acc.z + e.pos.z }), { x: 0, z: 0 })
  return { x: sum.x / units.length, z: sum.z / units.length }
}

function nearestUnits(units: Entity[], take: number, at: Vec2, exclude?: Set<number>): Entity[] {
  const pool = units.filter(e => !exclude?.has(e.id))
  return pool
    .map(e => ({ e, d: distance(e.pos, at) }))
    .sort((a, b) => a.d - b.d || a.e.id - b.e.id)
    .slice(0, take)
    .map(({ e }) => e)
}

interface GroupCandidate {
  enum: number
  score: number
  cmd: Command
  /** §9.5 hard: strike candidates carry their key so an executed strike is remembered */
  key?: string
}

// --- decisions ---------------------------------------------------------------

/** §9.2/§9.3: the AI's decision tick output — at most 1 build + budget group
 * orders, plus per-unit retreats (exempt from the budget, §9.3.5) */
export function aiCommands(state: MatchState): Command[] {
  const ai = state.ai
  if (state.winner !== null || !ai || ai.difficulty === 'off') return []
  const d = ai.difficulty // narrowed to the three §9.5 levels
  if (state.tick % AI_CADENCE[d] !== 0) return []

  const view = visibleStateFor(state, 1)
  const own = ownUnits(state)
  const enemyView: ViewEntity[] = view.entities.filter(e => e.owner === 0)

  noteStrikeOutcome(state, ai.memory)

  const cmds: Command[] = []

  // §9.3.5 retreat: per-unit sub-decision each tick — outside the group budget
  const retreating = retreatCandidates(state, d, own)
  if (retreating.length > 0) cmds.push({ playerId: 1, kind: 'retreat', unitIds: retreating })

  // §9.3.4 defendBase: a detected enemy (airframe) near the base spikes hard and
  // consumes the tick's forces — offense waits
  const threatPos = baseThreatPos(d, enemyView)
  if (threatPos) {
    const defenders = own.filter(e => armed(e) && orderable(state, e)).map(e => e.id)
    if (defenders.length > 0) {
      cmds.push({ playerId: 1, kind: 'attackMove', unitIds: defenders, point: clampToMap(threatPos) })
    }
  } else if (state.tick >= AI_OFFENSE_START[d]) {
    const groups = offenseCandidates(state, ai.memory, own, enemyView)
    groups.sort((a, b) => b.score - a.score || a.enum - b.enum)
    const assigned = new Set<number>()
    for (const g of groups.slice(0, AI_GROUP_BUDGET[d])) {
      if (g.cmd.unitIds.every(id => assigned.has(id))) continue
      for (const id of g.cmd.unitIds) assigned.add(id)
      cmds.push(g.cmd)
      if (g.cmd.kind === 'strikeRun' && g.key) rememberStrike(ai.memory, d, g.key, g.cmd.unitIds, state.tick)
    }
  }

  // §9.3.1 build: at most 1 per decision tick
  const build = buildCommand(state, d, enemyView)
  if (build) cmds.push(build)

  return cmds
}

// --- retreat (§9.3.5) ---------------------------------------------------------

function retreatCandidates(state: MatchState, difficulty: Active, own: Entity[]): number[] {
  if (difficulty === 'easy') return [] // §9.5: off
  const ids: number[] = []
  for (const e of own) {
    if (!armed(e) || !orderable(state, e)) continue
    const frac = e.hp / e.maxHp
    if (frac > RETREAT_HP_CEILING) continue // §9.3.5: never retreat above 80%
    if (frac > RETREAT_HP[difficulty]) continue
    const focused = e.lastDamagedBy !== undefined && state.tick - e.lastDamagedBy.tick <= FOCUS_TICKS
    if (focused) ids.push(e.id)
  }
  return ids
}

// --- defense (§9.3.4) ---------------------------------------------------------

/** the centroid of detected (VISIBLE or GHOST) enemy airframes inside the trigger
 * radius; structures never count as moving threats, null = no spike */
function baseThreatPos(difficulty: Active, enemyView: ViewEntity[]): Vec2 | null {
  const pad = AIRFIELD_POS[1]
  const near = enemyView.filter(e => !isStructure(e.kind) && distance(e.pos, pad) <= BASE_THREAT_RANGE[difficulty])
  if (near.length === 0) return null
  const sum = near.reduce((acc, e) => ({ x: acc.x + e.pos.x, z: acc.z + e.pos.z }), { x: 0, z: 0 })
  return { x: sum.x / near.length, z: sum.z / near.length }
}

// --- offense (§9.3.2/§9.3.3) --------------------------------------------------

function offenseCandidates(state: MatchState, memory: AiMemory, own: Entity[], enemyView: ViewEntity[]): GroupCandidate[] {
  const candidates: GroupCandidate[] = []
  const capturable = own.filter(e => armed(e) && !bomber(e) && orderable(state, e)) // bombers strike, don't garrison
  const centroid = centroidOf(capturable)
  const knownAA = enemyView.filter(e => e.kind === 'aaBattery')
  const jammers = own.filter(e => e.kind === 'ewJammer')

  // §9.3.2 captureZone: income × proximity − danger, zones the AI doesn't own
  for (const z of ZONES) {
    if (state.zones.find(sz => sz.id === z.id)!.owner === 1) continue // public knowledge (ruling)
    const proximity = Math.max(0, 1 - distance(centroid, z) / 3000)
    const at = { x: z.x, z: z.z }
    const covered = knownAA.some(aa => distance(aa.pos, at) <= AA_DANGER_RADIUS)
    const jammed = jammers.some(j => distance(j.pos, at) <= JAM_RADIUS)
    if (covered && !jammed) continue // AA-covered without an answer scores ~0
    const danger = covered ? 0.1 : 0
    const units = nearestUnits(capturable, ZONE_UNITS, at)
    if (units.length === 0) continue
    candidates.push({
      enum: ENUM.zone,
      score: z.income * proximity - danger,
      cmd: { playerId: 1, kind: 'attackMove', unitIds: units.map(e => e.id), point: at },
    })
  }

  // §9.3.3 strikeTarget: bombers (2+) hit known lightly defended structures
  const strikeUnits = own.filter(e => bomber(e) && orderable(state, e))
  if (strikeUnits.length >= 2) {
    for (const t of enemyView.filter(e => isStructure(e.kind))) {
      const at = t.pos
      const covered = knownAA.some(aa => distance(aa.pos, at) <= AA_DANGER_RADIUS)
      const jammed = jammers.some(j => distance(j.pos, at) <= JAM_RADIUS)
      const fails = memory.strikeFailures[strikeKey(t.kind as StructureKind, at)] ?? 0
      // §9.3.3: covered ⇒ (1 − aaCover) = 0 unless a jammer is in the plan
      let score = STRUCTURE_VALUE[t.kind as StructureKind] * (covered ? (jammed ? 0.3 : 0) : 1) * (jammed ? 1.2 : 0.4)
      score *= Math.max(0, 1 - STRIKE_DISCOUNT * fails) // §9.5 hard: discounts repeat failures
      if (score <= 0) continue
      candidates.push({
        enum: ENUM.strike,
        score,
        key: strikeKey(t.kind as StructureKind, at),
        cmd: { playerId: 1, kind: 'strikeRun', unitIds: strikeUnits.map(e => e.id), targetId: t.id },
      })
    }
  }

  return candidates
}

// --- build (§9.3.1) ------------------------------------------------------------

function buildCommand(state: MatchState, difficulty: Active, enemyView: ViewEntity[]): Command | undefined {
  const player = state.players[1]
  if (player.buildQueue.length >= AI_BUILD_CAP[difficulty]) return undefined

  // current force composition ratios (squadrons count once each, §9.3.1)
  const counts = new Map<AirframeKind, number>()
  let total = 0
  for (const e of ownUnits(state)) {
    counts.set(e.kind as AirframeKind, (counts.get(e.kind as AirframeKind) ?? 0) + 1)
    total++
  }

  // hard counter-picking spikes on the detected threat kinds (§9.3.1/§9.5)
  const spikes = new Map<AirframeKind, number>()
  if (difficulty === 'hard') {
    for (const e of enemyView) {
      if (isStructure(e.kind)) continue
      const answer = ANSWER[e.kind as AirframeKind]
      if (answer) spikes.set(answer, (spikes.get(answer) ?? 0) + THREAT_SPIKE)
    }
  }

  let best: AirframeKind | undefined
  let bestScore = 0 // all-negative deficits → idle economy rather than waste, §9.3.1
  for (const kind of Object.keys(AIRFRAME_STATS) as AirframeKind[]) {
    const cost = AIRFRAME_STATS[kind].cost
    if (cost > player.credits) continue
    let score: number
    if (difficulty === 'easy') {
      score = 1 - cost / 1000 // flat: fills the cheapest useful unit (§9.5)
    } else {
      const ideal = IDEAL_MIX[kind]
      const ratio = total === 0 ? 0 : (counts.get(kind) ?? 0) / total
      score = ideal * (ideal - ratio) + (spikes.get(kind) ?? 0)
    }
    if (score > bestScore) {
      best = kind // strict > keeps the lower enum index on ties (§11.1)
      bestScore = score
    }
  }
  return best ? { playerId: 1, kind: 'build', unitIds: [], buildKind: best } : undefined
}

// --- hard-mode strike memory (§9.5) --------------------------------------------

/** judge the pending strike once ≥ 5 s have passed: every tasked bomber dead
 * while the key structure stands ⇒ the plan failed once (discount escalates) */
function noteStrikeOutcome(state: MatchState, memory: AiMemory): void {
  const pending = memory.lastStrike
  if (!pending || state.tick - pending.tick < STRIKE_JUDGE_TICKS) return
  memory.lastStrike = undefined
  const allDead = pending.bomberIds.every(id => {
    const e = state.entities.get(id)
    return !e || !alive(e)
  })
  if (allDead) {
    memory.strikeFailures[pending.key] = (memory.strikeFailures[pending.key] ?? 0) + 1
  }
}

/** record a strike the AI just committed (hard memory only) */
function rememberStrike(memory: AiMemory, difficulty: Active, key: string, bomberIds: number[], tick: number): void {
  if (difficulty !== 'hard') return
  memory.lastStrike = { key, tick, bomberIds }
}
