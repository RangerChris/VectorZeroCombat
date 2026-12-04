import type { EntityKind } from './types'

/**
 * Damage matrix (§3). One table drives all damage: dps × mult (× dt at apply
 * time). The stealth bomber's row is its tail gun — the bombing run is a
 * later-phase discrete weapon (§4.5). AA's STRUCT cell is "—" in the doc and
 * is 0 here (AA never shoots structures). AWACS / EW jammer have no row at all.
 */
export type TargetClass = 'LIGHT' | 'FIGHTER' | 'HELI' | 'STEALTH' | 'ITC' | 'SUPPORT' | 'STRUCT'

export type WeaponRow = keyof typeof BASE_DPS

export const BASE_DPS = {
  fighterJet: 30,
  drone: 5,
  helicopter: 20,
  interceptor: 22,
  stealthBomber: 6,
  aaBattery: 34,
} as const

/** WeaponRow rows declared up front so Record<TargetClass, number> is exhaustively checked */
export const WEAPON_ROWS = Object.keys(BASE_DPS) as WeaponRow[]

const MULTS: Record<WeaponRow, Record<TargetClass, number>> = {
  fighterJet: { LIGHT: 1.6, FIGHTER: 1.0, HELI: 1.5, STEALTH: 0.8, ITC: 1.1, SUPPORT: 1.6, STRUCT: 0.6 },
  drone: { LIGHT: 0.8, FIGHTER: 0.55, HELI: 1.2, STEALTH: 1.1, ITC: 0.5, SUPPORT: 0.9, STRUCT: 1.4 },
  helicopter: { LIGHT: 1.3, FIGHTER: 0.55, HELI: 1.0, STEALTH: 0.9, ITC: 0.8, SUPPORT: 1.0, STRUCT: 1.5 },
  interceptor: { LIGHT: 1.4, FIGHTER: 0.5, HELI: 2.2, STEALTH: 2.0, ITC: 0.9, SUPPORT: 2.4, STRUCT: 0.35 },
  stealthBomber: { LIGHT: 1.0, FIGHTER: 0.4, HELI: 0.5, STEALTH: 0.4, ITC: 0.4, SUPPORT: 0.4, STRUCT: 0.2 },
  aaBattery: { LIGHT: 1.9, FIGHTER: 1.0, HELI: 1.9, STEALTH: 1.3, ITC: 1.0, SUPPORT: 1.6, STRUCT: 0 },
}

const CLASS_BY_KIND: Record<EntityKind, TargetClass> = {
  drone: 'LIGHT',
  ewJammer: 'LIGHT',
  fighterJet: 'FIGHTER',
  helicopter: 'HELI',
  stealthBomber: 'STEALTH',
  interceptor: 'ITC',
  awacs: 'SUPPORT',
  airfield: 'STRUCT',
  aaBattery: 'STRUCT',
  radarStation: 'STRUCT',
  supplyDepot: 'STRUCT',
}

export function targetClass(kind: EntityKind): TargetClass {
  return CLASS_BY_KIND[kind]
}

export function multiplier(attacker: EntityKind, target: TargetClass): number {
  return attacker in MULTS ? MULTS[attacker as WeaponRow][target] : 0
}

export function damage(attacker: EntityKind, target: TargetClass): number {
  const mult = multiplier(attacker, target)
  return attacker in BASE_DPS ? BASE_DPS[attacker as WeaponRow] * mult : 0
}

/** §3 stealthBomber bomb row (base 380/pass; one bomb per run, §4.5). The
 * STEALTH cell is "n/a" — a blast never reaches its own launcher (release at
 * 300 m vs 160 m blast), modeled as no effect. */
export const BOMB_DAMAGE = 380

const BOMB_MULTS: Record<TargetClass, number> = {
  LIGHT: 1.2,
  FIGHTER: 0.7,
  HELI: 0.9,
  STEALTH: 0,
  ITC: 0.8,
  SUPPORT: 1.6,
  STRUCT: 2.0,
}

export function bombDamage(target: TargetClass): number {
  return BOMB_DAMAGE * BOMB_MULTS[target]
}
