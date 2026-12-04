// Airframe catalogue starter — expected to be reshaped by the game-design
// work. Kept as pure data so rules/AI can be tested without a renderer.
export type AirframeKind = 'drone' | 'fighterJet' | 'helicopter' | 'stealthBomber'

export interface AirframeStats {
  readonly kind: AirframeKind
  readonly maxSpeed: number
  readonly acceleration: number
  readonly attack: number
  readonly defense: number
  readonly cost: number
}

export const AIRFRAME_STATS: Record<AirframeKind, AirframeStats> = {
  drone: { kind: 'drone', maxSpeed: 4, acceleration: 3, attack: 1, defense: 1, cost: 2 },
  fighterJet: { kind: 'fighterJet', maxSpeed: 8, acceleration: 2, attack: 4, defense: 3, cost: 6 },
  helicopter: { kind: 'helicopter', maxSpeed: 3, acceleration: 2, attack: 2, defense: 2, cost: 4 },
  stealthBomber: { kind: 'stealthBomber', maxSpeed: 5, acceleration: 1, attack: 8, defense: 1, cost: 10 },
}

export function getAirframe(kind: AirframeKind): AirframeStats {
  return AIRFRAME_STATS[kind]
}
