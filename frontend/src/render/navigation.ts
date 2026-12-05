// WASD camera panning — presentation-only math for the 3D world (no sim use).
// The displacement lives in the ground plane (x/z): an RTS camera never sinks.

/** which movement keys are held right now */
export interface KeyState {
  forward: boolean
  back: boolean
  left: boolean
  right: boolean
}

export interface Vec2 {
  x: number
  z: number
}

/**
 * Ground-plane displacement for one frame.
 * @param keys      currently held WASD state
 * @param forward   the camera's ground-projected heading (normalized internally)
 * @param speed     the displacement magnitude for this frame
 * @returns x/z displacement; diagonals are normalized so W+D is not faster
 */
export function wasdDisplacement(keys: KeyState, forward: Vec2, speed: number): Vec2 {
  const len = Math.hypot(forward.x, forward.z)
  const fx = len === 0 ? 0 : forward.x / len
  const fz = len === 0 ? 0 : forward.z / len
  // screen-right = forward × up (Y-up world)
  const rx = -fz
  const rz = fx
  const move = (keys.forward ? 1 : 0) - (keys.back ? 1 : 0)
  const strafe = (keys.right ? 1 : 0) - (keys.left ? 1 : 0)
  // (move, strafe) clamps diagonal length to 1 before scaling
  const ml = Math.hypot(move, strafe) || 1
  return {
    x: speed * ((move / ml) * fx + (strafe / ml) * rx) + 0, // +0 kills a sign-mangling −0
    z: speed * ((move / ml) * fz + (strafe / ml) * rz) + 0,
  }
}
