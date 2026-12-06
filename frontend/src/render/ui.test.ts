// Token contract tests: side/zone/tracer colors must stay consistent across
// the 3D scene, minimap, alerts and banners — they all read these helpers.
import { describe, expect, it } from 'vitest'
import { COLORS, zoneColor, sideColor, SIDE_HEX, TRACER_HEX } from './ui'

describe('sideColor', () => {
  it('colors player blue and enemy red', () => {
    expect(sideColor(0)).toBe(COLORS.accent) // §8.6: blue = player
    expect(sideColor(1)).toBe(COLORS.danger)
  })

  it('is exhaustive per owner', () => {
    for (const u of [0, 1] as const) expect(sideColor(u)).toMatch(/^#[0-9a-f]{6}$/i)
  })
})

describe('SIDE_HEX', () => {
  it('agrees with sideColor by index', () => {
    SIDE_HEX.forEach((hex, owner) => expect(hex).toBe(sideColor(owner as 0 | 1)))
  })
})

describe('zoneColor', () => {
  it('follows ownership', () => {
    expect(zoneColor({ owner: 0, contested: false })).toBe(COLORS.accent)
    expect(zoneColor({ owner: 1, contested: false })).toBe(COLORS.danger)
    expect(zoneColor({ owner: null, contested: false })).toBe(COLORS.neutral)
  })

  it('flags contested owned zones with warn amber', () => {
    expect(zoneColor({ owner: 0, contested: true })).toBe(COLORS.warn)
    expect(zoneColor({ owner: null, contested: true })).toBe(COLORS.neutral)
  })
})

describe('TRACER_HEX', () => {
  it('has one entry per side', () => {
    expect(TRACER_HEX).toHaveLength(2)
    for (const hex of TRACER_HEX) expect(hex).toMatch(/^#[0-9a-f]{6}$/i)
  })
})
