// WASD camera panning (presentation only, no sim code) — pure displacement math.
import { describe, expect, it } from 'vitest'
import { wasdDisplacement, type KeyState } from './navigation'

const keys = (partial: Partial<KeyState>): KeyState => ({ forward: false, back: false, left: false, right: false, ...partial })

describe('wasdDisplacement', () => {
  it('W moves along the camera ground-forward direction', () => {
    // facing north: ground-forward = (0, -1)
    expect(wasdDisplacement(keys({ forward: true }), { x: 0, z: -1 }, 100)).toEqual({ x: 0, z: -100 })
  })

  it('S moves opposite the ground-forward direction', () => {
    // facing east
    expect(wasdDisplacement(keys({ back: true }), { x: 1, z: 0 }, 100)).toEqual({ x: -100, z: 0 })
  })

  it('D strafes to the camera\'s right, A to the left', () => {
    // facing north: right hand points east
    expect(wasdDisplacement(keys({ right: true }), { x: 0, z: -1 }, 100)).toEqual({ x: 100, z: 0 })
    expect(wasdDisplacement(keys({ left: true }), { x: 0, z: -1 }, 100)).toEqual({ x: -100, z: 0 })
    // facing east: right hand points south
    expect(wasdDisplacement(keys({ right: true }), { x: 1, z: 0 }, 100)).toEqual({ x: 0, z: 100 })
  })

  it('diagonals are normalized: no speed bonus for W+D', () => {
    const d = wasdDisplacement(keys({ forward: true, right: true }), { x: 0, z: -1 }, 100)
    expect(d.x).toBeCloseTo(100 / Math.SQRT2, 9)
    expect(d.z).toBeCloseTo(-100 / Math.SQRT2, 9)
  })

  it('no input, or an unnormalized forward input, still yields sane output', () => {
    expect(wasdDisplacement(keys({}), { x: 0, z: -1 }, 100)).toEqual({ x: 0, z: 0 })
    // the forward is normalized internally: caller sloppiness never changes the speed
    const d = wasdDisplacement(keys({ forward: true }), { x: 0, z: -2 }, 100)
    expect(d.x).toBeCloseTo(0, 9)
    expect(d.z).toBeCloseTo(-100, 9)
  })
})
