// Public simulation surface — R3F components import from here (§11.3)
export { createMatch, step, serializeState, deserializeState, isSquadron, isStructure, spawnEntity } from './sim'
export { visibleStateFor, visibilityOf, isDetected, isAaSuppressed } from './detection'
export type { Visibility } from './detection'
export type {
  Bomb,
  BuildItem,
  BuildKind,
  Command,
  CommandKind,
  DetectedInfo,
  Entity,
  EntityKind,
  Formation,
  LastSeen,
  MatchState,
  Order,
  OrderClass,
  OrderEntry,
  OrderState,
  PlayerId,
  Shot,
  SimEvent,
  StructureKind,
  Vec2,
  ViewEntity,
  Wreck,
  WreckView,
  ZoneId,
  ZoneState,
  AiDifficulty,
  AiMemory,
  AiState,
} from './types'
export { AIRFRAME_STATS, getAirframe, type AirframeKind, type AirframeStats } from './airframes'
export { CLOUDS, DT, MAP_BOUNDS, NO_FLY_ZONES, STRUCTURE_SLOTS, STRUCTURE_STATS, TERRAIN, ZONES, distance, type ZoneSpec } from './world'
export { applyCommand } from './commands'
export { enqueueBuild, tickAnnihilation, tickEconomy, tickZones, TRICKLE } from './economy'
export { applyDamage, alive, baseHp, isDocked, pruneDead, weaponOf, altitudeOf } from './units'
export { BOMB_DAMAGE, damage, multiplier, targetClass, type TargetClass } from './effectiveness'
export { BOMB_BLAST_RADIUS, BOMB_SPEED, EGRESS_DIST, RELEASE_DIST, BOMB_COOLDOWN_TICKS, strikeRunStep, tickBombs } from './bombing'
export { alertView, hudView, kindLabel, minimapView } from './hud'
export type {
  Alert,
  BuildQueueView,
  HudView,
  MiniUnit,
  MiniZone,
  MinimapView,
  RosterEntry,
  SelectionEntry,
} from './hud'
export type { StructureStats } from './world'
