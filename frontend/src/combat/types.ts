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
export type CommandKind = 'move' | 'attackMove' | 'attack' | 'hold' | 'build' | 'retreat' | 'strikeRun' | 'setFormation'

export type Order =
  | { kind: 'move'; point: Vec2 }
  | { kind: 'attackMove'; point: Vec2 }
  | { kind: 'attack'; targetId: number }
  | { kind: 'hold' }
  | { kind: 'retreat' }
  | { kind: 'strikeRun'; targetId?: number; point?: Vec2 } // §4.5: structure target or a point

export type OrderState =
  | 'IDLE'
  | 'MOVING'
  | 'ENGAGING'
  | 'STRIKE_INGRESS'
  | 'STRIKE_EGRESS'
  | 'RETREATING'
  | 'DOCKED'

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
  // §8.7: docked indefinitely by a retreat until a new manual order arrives
  retreatDocked?: boolean
  // bomber-only (§4.5)
  /** sim tick of the last bomb release (10 s cooldown floor between releases) */
  lastBombTick?: number
  /** §4.5: firing the bomb exposes the bomber 15 s at 60 % signature */
  exposedUntilTick?: number
  /** resolved impact point of the active strike run (cleared when the run ends) */
  strikeImpact?: Vec2
  // detection-only (§5, per-detecting-player view, §11.2): entries exist only
  // for the *enemy* players that have detected this entity at least once
  detectedBy?: { 0?: DetectedInfo; 1?: DetectedInfo }
}

/** §5.6: snapshot taken at the moment detection lapsed; the ghost stays until
 * the entity is re-detected (refreshes it) or dies — stale intel is kept */
export interface LastSeen {
  pos: Vec2
  heading: number
  aliveCount: number
}

export interface DetectedInfo {
  /** detection stays live through this tick; after it the entity is a ghost */
  untilTick: number
  lastSeen: LastSeen
  /** §11.2 RULING (phase-4 pre-flight): the tick this view was last refreshed
   * (i.e. when the lastSeen snapshot was captured); ghosts age from this stamp */
  lastSeenTick: number
}

/** §4.1 step 7 bomb entity: 60 u/s along the release heading toward the impact */
export interface Bomb {
  owner: PlayerId
  pos: Vec2
  heading: number
  impact: Vec2
  bomberId: number
  /** per-player render/sim visibility, stamped from the bomber's live state */
  visibleTo: [boolean, boolean]
}

/** §5.6: a discovered structure leaves a dimmed wreck marker for 60 s */
export interface Wreck {
  id: number
  owner: PlayerId
  kind: StructureKind
  pos: Vec2
  untilTick: number
  seenBy: [boolean, boolean]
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

/** §9.5: difficulty — cadence is the only global knob (§9.2); no economic cheats.
 * 'off' is a rig/practice mode (createMatch option) where player 1 never decides. */
export type AiDifficulty = 'easy' | 'medium' | 'hard' | 'off'

/** §9.1: the AI's small persistent memory (stateless between ticks otherwise;
 * serialized for replay stability, §11.4) */
export interface AiMemory {
  /** §9.5 hard: intercepted-strike counts per target key, discounting repeat plans */
  strikeFailures: Record<string, number>
  /** the strike currently being judged: issued bombers are watched for ≥ 5 s */
  lastStrike?: { key: string; tick: number; bomberIds: number[] }
}

export interface AiState {
  difficulty: AiDifficulty
  memory: AiMemory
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
  /** setFormation payload (§8.4) */
  formation?: Formation
}

export type SimEvent =
  | { type: 'entityDestroyed'; tick: number; id: number; kind: EntityKind; owner: PlayerId }
  | { type: 'zoneCaptured'; tick: number; zone: ZoneId; owner: PlayerId }

/** Cosmetic weapon-fire fx (§4.1: damage stays instant — a tracer is render data,
 * not a projectile entity). Cleared every step; EXCLUDED from serialization. */
export interface Shot {
  from: Vec2
  to: Vec2
  attackerKind: EntityKind
  targetKind: EntityKind
  owner: PlayerId
  /** per-player visibility: a tracer may only betray a shooter the viewer can see */
  visibleTo: [boolean, boolean]
}

export interface MatchState {
  tick: number
  seed: [number, number, number, number]
  players: [PlayerState, PlayerState]
  entities: Map<number, Entity>
  zones: ZoneState[]
  nextEntityId: number
  /** this tick's events (kill log); cleared at the start of each step */
  events: SimEvent[]
  /** this tick's weapon-fire fx for the renderer (cosmetic only, §4.1);
   * cleared at the start of each step like events */
  shots: Shot[]
  /** §4.1 step 7: in-flight bombs (empty most ticks) */
  bombs: Bomb[]
  /** §5.6 wreck markers from destroyed structures that someone had discovered */
  wrecks: Wreck[]
  /** §9: the player-1 strategic AI (player 0 is the human) */
  ai: AiState
  winner: PlayerId | 'draw' | null
}

/** §11.2 filtered per-player view: rendering and the phase-4 AI read ONLY this
 * for the enemy side. VISIBLE = live data; GHOST = last-seen data; HIDDEN = omitted. */
export interface ViewEntity {
  id: number
  owner: PlayerId
  kind: EntityKind
  pos: Vec2
  heading: number
  /** live only (ghosts carry position/strength, not hp, §5.6) */
  hp?: number
  aliveCount?: number
  /** live only (§8.4, for rendering the squadron's slot geometry) */
  formation?: Formation
  /** §11.2 RULING (phase-4 pre-flight) + §8.6 ghost age: VISIBLE = the view tick
   * (age 0); GHOST = the tick detection last refreshed (age = tick − lastSeenTick) */
  lastSeenTick?: number
  visibility: 'VISIBLE' | 'GHOST'
}

/** A discovered structure wreck in a player's view (§5.6) */
export interface WreckView {
  id: number
  owner: PlayerId
  kind: StructureKind
  pos: Vec2
}
