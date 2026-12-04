import type { AirframeKind } from './airframes'

export interface Vec2 {
  x: number
  z: number
}

export type StructureKind = 'airfield' | 'aaBattery'
export type EntityKind = AirframeKind | StructureKind
export type PlayerId = 0 | 1 // 0 = user (Blue), 1 = AI (Red)
export type Formation = 'wedge' | 'line' | 'echelon' | 'ball'
export type CommandKind = 'move' | 'attackMove' | 'attack' | 'hold'

export type Order =
  | { kind: 'move'; point: Vec2 }
  | { kind: 'attackMove'; point: Vec2 }
  | { kind: 'attack'; targetId: number }
  | { kind: 'hold' }

export type OrderState = 'IDLE' | 'MOVING' | 'ENGAGING'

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
  orderQueue: Order[]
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
}

export interface PlayerState {
  credits: number
  // Phase 1: economy/builds (§6) untouched — the queue stays empty forever
  buildQueue: never[]
}

export interface Command {
  playerId: PlayerId
  kind: CommandKind
  unitIds: number[]
  point?: Vec2
  targetId?: number
}

export type SimEvent =
  | { type: 'entityDestroyed'; tick: number; id: number; kind: EntityKind; owner: PlayerId }

export interface MatchState {
  tick: number
  seed: [number, number, number, number]
  players: [PlayerState, PlayerState]
  entities: Map<number, Entity>
  nextEntityId: number
  /** this tick's events (kill log); cleared at the start of each step */
  events: SimEvent[]
  winner: PlayerId | 'draw' | null
}
