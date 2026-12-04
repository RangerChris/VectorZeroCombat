// Airframe catalogue: the full 7-kind roster from docs/design/design.md §2.1.
// Contract note (§2.3): the original 4-kind starter's flat `attack`/`defense`
// numbers are retired — attack became the matrix in effectiveness.ts, defense
// is gone entirely (flat HP only, no armor model). The original four kinds keep
// their names; `maxSpeed`/`cost` carry the design doc's Speed/Cost columns.
export type AirframeKind =
  | 'drone'
  | 'fighterJet'
  | 'helicopter'
  | 'stealthBomber'
  | 'interceptor'
  | 'awacs'
  | 'ewJammer'

export interface AirframeStats {
  readonly kind: AirframeKind
  readonly cost: number
  /** seconds on the airfield build queue (§2.1) */
  readonly buildSeconds: number
  /** per drone for squadrons (§4.3) */
  readonly hp: number
  readonly maxSpeed: number
  /** not a §2.1 column; derived as maxSpeed / 2 (≈2 s to reach cruise speed) */
  readonly acceleration: number
  /** degrees per second */
  readonly turnRate: number
  /** cosmetic altitude lane (§7.1); also the over-fly threshold vs terrain */
  readonly cruiseAlt: number
  /** vs the matrix baseline (fighters); 0 = unarmed */
  readonly weaponDps: number
  readonly weaponRange: number
  readonly sight: number
  readonly radar: number
}

export const AIRFRAME_STATS: Record<AirframeKind, AirframeStats> = {
  drone: { kind: 'drone', cost: 140, buildSeconds: 24, hp: 20, maxSpeed: 55, acceleration: 27.5, turnRate: 240, cruiseAlt: 250, weaponDps: 5, weaponRange: 300, sight: 350, radar: 0 },
  fighterJet: { kind: 'fighterJet', cost: 260, buildSeconds: 30, hp: 130, maxSpeed: 110, acceleration: 55, turnRate: 90, cruiseAlt: 450, weaponDps: 30, weaponRange: 450, sight: 600, radar: 900 },
  helicopter: { kind: 'helicopter', cost: 220, buildSeconds: 26, hp: 110, maxSpeed: 45, acceleration: 22.5, turnRate: 120, cruiseAlt: 120, weaponDps: 20, weaponRange: 400, sight: 500, radar: 0 },
  stealthBomber: { kind: 'stealthBomber', cost: 520, buildSeconds: 60, hp: 90, maxSpeed: 80, acceleration: 40, turnRate: 45, cruiseAlt: 500, weaponDps: 6, weaponRange: 250, sight: 600, radar: 0 },
  interceptor: { kind: 'interceptor', cost: 320, buildSeconds: 34, hp: 120, maxSpeed: 115, acceleration: 57.5, turnRate: 90, cruiseAlt: 550, weaponDps: 22, weaponRange: 950, sight: 600, radar: 1000 },
  awacs: { kind: 'awacs', cost: 380, buildSeconds: 48, hp: 160, maxSpeed: 70, acceleration: 35, turnRate: 45, cruiseAlt: 900, weaponDps: 0, weaponRange: 0, sight: 800, radar: 2600 },
  ewJammer: { kind: 'ewJammer', cost: 300, buildSeconds: 32, hp: 60, maxSpeed: 50, acceleration: 25, turnRate: 240, cruiseAlt: 250, weaponDps: 0, weaponRange: 0, sight: 400, radar: 600 },
}

export function getAirframe(kind: AirframeKind): AirframeStats {
  return AIRFRAME_STATS[kind]
}
