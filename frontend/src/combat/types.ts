import type { AirframeKind } from './airframes'

export interface Vec2 {
  x: number
  z: number
}

export type StructureKind = 'airfield' | 'aaBattery' | 'radarStation' | 'supplyDepot'
export type EntityKind = AirframeKind | StructureKind
/** §8.1 build payload: everything the airfield can produce except a new airfield */
export type BuildKind = AirframeKind | Exclude<StructureKind, 'airfield'>
export type PlayerId = 0 | 1 // 0 = user (Blue), 1 = AI (Red)
export type Formation = 'wedge' | 'line' | 'echelon' | 'ball'
export type CommandKind = 'move' | 'attackMove' | 'attack' | 'hold' | 'build'

export type Order =
  | { kind: 'move'; point: Vec2 }
  | { kind: 'attackMove'; point: Vec2 }
  | { kind: 'attack'; targetId: number }
  | { kind: 'hold' }

export type OrderState = 'IDLE' | 'MOVING' | 'ENGAGING' | 'DOCKED'

/** §8.8: every order is player-issued (MANUAL) or sim-generated (AUTO) */
export type OrderClass = 'MANUAL' | 'AUTO'

/** §11.2: orderQueue entries carry the order plus its per-entry state (§8.8) */
export interface OrderEntry {
  order: Order
  cls: OrderClass
  /** in-progress orderState captured on a manual front-insert, restored on resume */
  state?: OrderState
  /** the 3 s disengage latch retained across a pause (§8.8 ENGAGING note) */
  lostTargetSinceTick?: number
}

export interface Entity {
  id: number
  owner: PlayerId
  kind: EntityKind
  pos: Vec2
  /** radians; 0 = +X, growing toward +Z (dx = cos, dz = sin) */
  heading: number
  speed: number
  /** per drone for squadrons */
  hp: number
  maxHp: number
  orderQueue: OrderEntry[]
  orderState: OrderState
  // squadron-only (§4.3)
  aliveCount?: number
  carryDamage?: number
  formation?: Formation
  // combat bookkeeping (phase 1; all fields serialized deterministically)
  targetId?: number
  lastDamagedBy?: { id: number; tick: number }
  lostTargetSinceTick?: number
  engageAnchor?: Vec2
  // §6.2: units dock at the airfield pad for 3 s before flying out
  dockedUntilTick?: number
}

/** One airfield queue entry (§6.2); progress kept in integer ticks for exactness */
export interface BuildItem {
  kind: BuildKind
  remainingTicks: number
}

export interface PlayerState {
  credits: number
  buildQueue: BuildItem[]
  /** §10.1 fallback: contiguous ticks with zero alive-or-docked airframes and an empty build queue */
  annihilationTicks: number
}

/** §7.2 capture objectives */
export type ZoneId = 'W' | 'E' | 'N' | 'S' | 'C'

export interface ZoneState {
  id: ZoneId
  /** null = NEUTRAL (§7.4) */
  owner: PlayerId | null
  /** per-side capture timers, index = player (§7.4 QA phase-3 ruling); 50 (5 s) captures */
  captureTicks: [number, number]
  contested: boolean
  /** per-side hold flags (§7.4 garrison-to-earn): income to an owner requires holds[owner] */
  holds: [boolean, boolean]
}

export interface Command {
  playerId: PlayerId
  kind: CommandKind
  unitIds: number[]
  point?: Vec2
  targetId?: number
  /** build-only payload (§8.1: a base action, not an entity order) */
  buildKind?: BuildKind
}

export type SimEvent =
  | { type: 'entityDestroyed'; tick: number; id: number; kind: EntityKind; owner: PlayerId }
  | { type: 'zoneCaptured'; tick: number; zone: ZoneId; owner: PlayerId }

export interface MatchState {
  tick: number
  seed: [number, number, number, number]
  players: [PlayerState, PlayerState]
  entities: Map<number, Entity>
  zones: ZoneState[]
  nextEntityId: number
  /** this tick's events (kill log); cleared at the start of each step */
  events: SimEvent[]
  winner: PlayerId | 'draw' | null
}
