// §8.6 HUD view models — pure MatchState→view-model functions; rendering and the
// command palette live in src/render. Nothing here renders or mutates.
import { AIRFRAME_STATS, type AirframeKind } from './airframes'
import { incomeRate } from './economy'
import { isAaSuppressed, visibleStateFor } from './detection'
import { alive, isSquadron, isStructure, weaponOf } from './units'
import { AIRFIELD_POS, STRUCTURE_STATS } from './world'
import type { BuildKind, Entity, EntityKind, MatchState, PlayerId, ViewEntity } from './types'

export interface SelectionEntry {
  id: number
  kind: EntityKind
  hpFrac: number
  /** squadrons only (§4.3) */
  aliveCount?: number
  formation?: 'wedge' | 'line' | 'echelon' | 'ball'
  orderLabel: string
  docked: boolean
  /** §5.4: an AA battery inside an enemy jam circle (undefined for other kinds) */
  jammed?: boolean
}

export interface BuildQueueView {
  items: number
  currentKind: BuildKind | null
  /** 0..1 through the head item's build time (depot-boost included, HUD-grade) */
  currentProgress: number
  /** remaining seconds on the head item at the current pace */
  currentSeconds: number
  /** §2.2: a standing supply depot speeds the queue ×1.25 */
  depotBoost: boolean
}

export interface RosterEntry {
  id: number
  kind: EntityKind
  name: string
  hpFrac: number
  /** squadrons only (§4.3): drones alive of 12 */
  aliveCount?: number
  orderLabel: string
  docked: boolean
  /** §5.4 AA suppression */
  jammed?: boolean
  stats: {
    /** base weapon dps vs the matrix baseline (0 = unarmed) */
    dps: number
    range: number
    speed: number
    turnRate: number
    unarmed: boolean
  }
}

export interface HudView {
  credits: number
  income: number
  queue: BuildQueueView
  selection: SelectionEntry[]
  roster: RosterEntry[]
}

export interface MiniUnit {
  id: number
  owner: PlayerId
  kind: EntityKind
  x: number
  z: number
  ghost: boolean
  /** §11.2 ruling: the tick this view was captured — ghosts show last-seen age */
  lastSeenTick?: number
}

export interface MiniZone {
  id: 'W' | 'E' | 'N' | 'S' | 'C'
  owner: PlayerId | null
  contested: boolean
}

export interface MinimapView {
  units: MiniUnit[]
  zones: MiniZone[]
  /** per-side airfield hp fraction, index = player */
  airfieldHp: { owner: PlayerId; frac: number }[]
}

export interface Alert {
  tick: number
  text: string
}

const KIND_LABEL: Record<EntityKind, string> = {
  drone: 'Drone squadron',
  fighterJet: 'Fighter jet',
  helicopter: 'Helicopter',
  stealthBomber: 'Stealth bomber',
  interceptor: 'Interceptor',
  awacs: 'AWACS',
  ewJammer: 'EW jammer',
  airfield: 'Airfield',
  aaBattery: 'AA battery',
  radarStation: 'Radar station',
  supplyDepot: 'Supply depot',
}

export function kindLabel(kind: EntityKind): string {
  return KIND_LABEL[kind]
}

function buildSecondsOf(kind: BuildKind): number {
  return isStructure(kind) ? STRUCTURE_STATS[kind].buildSeconds : AIRFRAME_STATS[kind].buildSeconds
}

function buildTicksOf(kind: BuildKind): number {
  return buildSecondsOf(kind) * 10
}

/** §8.6: the in-progress order of a unit, human-readable */
function orderLabel(state: MatchState, e: Entity): string {
  if (e.retreatDocked) return 'retreat'
  const docking = e.dockedUntilTick !== undefined && e.dockedUntilTick > state.tick
  const head = e.orderQueue[0]?.order
  if (!head) return docking ? 'docked' : e.orderState === 'IDLE' ? 'idle' : e.orderState.toLowerCase()
  if (head.kind === 'move' || head.kind === 'attackMove') {
    return `${head.kind} → ${Math.round(head.point.x)},${Math.round(head.point.z)}`
  }
  if (head.kind === 'attack') return `attack #${head.targetId}`
  if (head.kind === 'strikeRun') return 'strike run'
  return head.kind
}

/** §8.6 selection panel + build bar data (own side: full truth is legitimate) */
export function hudView(state: MatchState, player: PlayerId, selectedIds: readonly number[]): HudView {
  const selection: SelectionEntry[] = []
  for (const id of new Set(selectedIds)) {
    const e = state.entities.get(id)
    if (!e || e.owner !== player || !alive(e)) continue
    // structures are selectable too (§8.6: the panel reads whatever is selected)
    selection.push({
      id,
      kind: e.kind,
      hpFrac: Math.max(0, e.hp / e.maxHp),
      aliveCount: isSquadron(e) ? e.aliveCount : undefined,
      formation: e.formation,
      orderLabel: orderLabel(state, e),
      docked: e.retreatDocked === true || (e.dockedUntilTick !== undefined && e.dockedUntilTick > state.tick),
      jammed: e.kind === 'aaBattery' ? isAaSuppressed(state, e) : undefined,
    })
  }
  const queue = state.players[player].buildQueue
  const head = queue[0]
  const boost = state.players[player].buildQueue.length > 0 &&
    [...state.entities.values()].some(d => d.owner === player && d.kind === 'supplyDepot' && alive(d))
  return {
    credits: state.players[player].credits,
    income: incomeRate(state, player),
    queue: {
      items: queue.length,
      currentKind: head?.kind ?? null,
      currentProgress: head ? 1 - head.remainingTicks / buildTicksOf(head.kind) : 0,
      currentSeconds: head ? Math.max(0, head.remainingTicks / (boost ? 1.25 : 1) / 10) : 0,
      depotBoost: boost,
    },
    selection,
    roster: rosterEntries(state, player),
  }
}

/** §8.6-style player unit strip: one card per own living unit (structures too —
 * they can be jammed or struck; their pad state matters to the commander) */
function rosterEntries(state: MatchState, player: PlayerId): RosterEntry[] {
  const out: RosterEntry[] = []
  for (const e of [...state.entities.values()].sort((a, b) => a.id - b.id)) {
    if (e.owner !== player || !alive(e)) continue
    const weapon = isStructure(e.kind) ? (STRUCTURE_STATS[e.kind].weaponDps > 0 ? { dps: STRUCTURE_STATS[e.kind].weaponDps, range: STRUCTURE_STATS[e.kind].weaponRange } : null) : weaponOf(e)
    const speed = isStructure(e.kind) ? 0 : AIRFRAME_STATS[e.kind as AirframeKind].maxSpeed
    const turnRate = isStructure(e.kind) ? 0 : AIRFRAME_STATS[e.kind as AirframeKind].turnRate
    out.push({
      id: e.id,
      kind: e.kind,
      name: kindLabel(e.kind),
      hpFrac: Math.max(0, e.hp / e.maxHp),
      aliveCount: isSquadron(e) ? e.aliveCount : undefined,
      orderLabel: orderLabel(state, e),
      docked: e.dockedUntilTick !== undefined && e.dockedUntilTick > state.tick,
      jammed: e.kind === 'aaBattery' ? isAaSuppressed(state, e) : undefined,
      stats: {
        dps: weapon?.dps ?? 0,
        range: weapon?.range ?? 0,
        speed,
        turnRate,
        unarmed: weapon === null,
      },
    })
  }
  return out
}

/** §8.6 minimap: own force always, enemies only through the §11.2 view, zones, bases */
export function minimapView(state: MatchState, player: PlayerId): MinimapView {
  const view = visibleStateFor(state, player)
  const units: MiniUnit[] = view.entities.map((e: ViewEntity) => ({
    id: e.id,
    owner: e.owner,
    kind: e.kind,
    x: e.pos.x,
    z: e.pos.z,
    ghost: e.visibility === 'GHOST',
    lastSeenTick: e.lastSeenTick,
  }))
  const zones: MiniZone[] = state.zones.map(z => ({ id: z.id, owner: z.owner, contested: z.contested }))
  const airfieldHp = ([0, 1] as const).map(owner => {
    const airfield = [...state.entities.values()].find(e => e.kind === 'airfield' && e.owner === owner)
    return { owner, frac: airfield ? Math.max(0, airfield.hp / airfield.maxHp) : 0 }
  })
  return { units, zones, airfieldHp }
}

/** §8.6 alerts, formatted from this tick's §11.2 events (the consumer accumulates) */
export function alertView(state: MatchState): Alert[] {
  return state.events.map(e => {
    if (e.type === 'entityDestroyed') {
      return { tick: e.tick, text: `${KIND_LABEL[e.kind]} down` }
    }
    return { tick: e.tick, text: `Zone ${e.zone} captured` }
  })
}

/** §8.6 minimap helper: own airfield pad anchor */
export function homePad(player: PlayerId): { x: number; z: number } {
  return AIRFIELD_POS[player]
}
