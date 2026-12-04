// Public simulation surface — R3F components import from here (§11.3)
export { createMatch, step, serializeState, deserializeState, isSquadron, isStructure, spawnEntity } from './sim'
export type {
  Command,
  CommandKind,
  Entity,
  EntityKind,
  Formation,
  MatchState,
  Order,
  OrderState,
  PlayerId,
  SimEvent,
  StructureKind,
  Vec2,
} from './types'
export { AIRFRAME_STATS, getAirframe, type AirframeKind, type AirframeStats } from './airframes'
export { CLOUDS, DT, MAP_BOUNDS, NO_FLY_ZONES, STRUCTURE_STATS, TERRAIN, distance } from './world'
export { applyCommand } from './commands'
export { applyDamage, alive, baseHp, pruneDead, weaponOf } from './units'
export { damage, multiplier, targetClass, type TargetClass } from './effectiveness'
export type { StructureStats } from './world'
