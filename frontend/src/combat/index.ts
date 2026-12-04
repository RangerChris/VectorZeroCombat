// Public simulation surface — R3F components import from here (§11.3)
export { createMatch, step, serializeState, deserializeState, isSquadron, isStructure, spawnEntity } from './sim'
export type {
  BuildItem,
  BuildKind,
  Command,
  CommandKind,
  Entity,
  EntityKind,
  Formation,
  MatchState,
  Order,
  OrderClass,
  OrderEntry,
  OrderState,
  PlayerId,
  SimEvent,
  StructureKind,
  Vec2,
  ZoneId,
  ZoneState,
} from './types'
export { AIRFRAME_STATS, getAirframe, type AirframeKind, type AirframeStats } from './airframes'
export { CLOUDS, DT, MAP_BOUNDS, NO_FLY_ZONES, STRUCTURE_SLOTS, STRUCTURE_STATS, TERRAIN, ZONES, distance, type ZoneSpec } from './world'
export { applyCommand } from './commands'
export { enqueueBuild, tickAnnihilation, tickEconomy, tickZones, TRICKLE } from './economy'
export { applyDamage, alive, baseHp, pruneDead, weaponOf } from './units'
export { damage, multiplier, targetClass, type TargetClass } from './effectiveness'
export type { StructureStats } from './world'
