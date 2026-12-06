import { useEffect, useMemo, useRef, useState, type RefObject } from 'react'
import { Canvas, useFrame, useThree } from '@react-three/fiber'
import { OrbitControls } from '@react-three/drei'
import { getAirframe, createMatch, step, isStructure, visibleStateFor } from './combat'
import type { Shot } from './combat'
import { DT, ZONES } from './combat'
import { alertView, hudView, minimapView } from './combat'
import { MOUSE, Vector3 } from 'three'
import { EffectComposer, Bloom, Vignette } from '@react-three/postprocessing'
import { Lights, UnitBody } from './render/models'
import { World } from './render/World'
import { wasdDisplacement, type KeyState } from './render/navigation'
import { TracersView, type TracerFx } from './render/Tracers'
import { ExplosionsView, LiveRing, type ExplosionFx } from './render/Fx'
import { Alerts, BuildBar, DifficultySelector, Minimap, SelectionPanel, UnitRoster } from './render/Hud'
import type { AirframeKind, Alert, BuildKind } from './combat'
import type { Command, CommandKind, EntityKind, Formation, MatchState, PlayerId, Vec2, WreckView } from './combat'

// R3F layer: consumes simulation state only (§11.5) — every rule lives in
// src/combat. Low-poly solid UnitModel bodies (render/models.tsx), no textures.

const ALT_SCALE = 2 // cruise altitude is cosmetic; exaggerated for readability
const SIDE_COLORS = ['#41c4ff', '#ff4b3e'] // §8.6-ish: blue = player, red = AI
const CLICK_RADIUS = 30 // px

interface UnitView {
  id: number
  owner: PlayerId
  kind: EntityKind
  x: number
  y: number
  z: number
  heading: number
  aliveCount: number
  formation?: Formation
  ghost: boolean // §5.6 GHOST: semi-transparent stale position, no interaction
}

interface BombView {
  x: number
  z: number
}

/** §7.2 zone ownership view (phase 2): ring/disc colored by owner + contested */
interface ZoneView {
  id: string
  x: number
  z: number
  r: number
  owner: PlayerId | null
  contested: boolean
}

interface Rect {
  x0: number
  y0: number
  x1: number
  y1: number
}

function cruiseAlt(kind: EntityKind): number {
  return isStructure(kind) ? 0 : getAirframe(kind as AirframeKind).cruiseAlt * ALT_SCALE
}

function zoneViews(state: MatchState): ZoneView[] {
  return state.zones.map(z => {
    const spec = ZONES.find(s => s.id === z.id)!
    return { id: z.id, x: spec.x, z: spec.z, r: spec.r, owner: z.owner, contested: z.contested }
  })
}



/** Runs the fixed 10 Hz sim step from inside the rAF loop (§11.5) */
function SimLoop({
  state,
  pendingRef,
  onView,
  onZones,
  onWrecks,
  onBombs,
  onShots,
  onAlerts,
}: {
  state: MatchState
  pendingRef: RefObject<Command[]>
  onView: (units: UnitView[]) => void
  onZones: (zones: ZoneView[]) => void
  onWrecks: (wrecks: WreckView[]) => void
  onBombs: (bombs: BombView[]) => void
  onShots: (shots: Shot[]) => void
  onAlerts: (alerts: Alert[]) => void
}) {
  const acc = useRef(0)
  useFrame((_, delta) => {
    if (state.winner === null) {
      // clamp catch-up so a stalled tab doesn't fast-forward the battle.
      // BUGFIX (phase 5): commands must drain on the SAME frame the boundary
      // step consumes them — clearing unconditionally dropped the order on
      // every rAF frame that didn't cross a 100 ms boundary (~9 of 10 at 120 fps).
      acc.current = Math.min(acc.current + delta, 0.5)
      let commands: Command[] | null = null
      while (acc.current >= DT) {
        if (commands === null) {
          commands = pendingRef.current // drain only when a step will consume them
          pendingRef.current = []
        }
        step(state, commands)
        acc.current -= DT
      }
    }
    const view = visibleStateFor(state, 0)
    onView(view.entities.map(v => ({
      id: v.id,
      owner: v.owner,
      kind: v.kind,
      x: v.pos.x,
      y: cruiseAlt(v.kind),
      z: v.pos.z,
      heading: v.heading,
      aliveCount: v.aliveCount ?? 0,
      formation: v.formation,
      ghost: v.visibility === 'GHOST',
    })))
    onWrecks(view.wrecks)
    onBombs(state.bombs.filter(b => b.visibleTo[0]).map(b => ({ x: b.pos.x, z: b.pos.z })))
    onShots(state.shots.filter(sh => sh.visibleTo[0])) // §5.6-honest tracers only
    onZones(zoneViews(state))
    onAlerts(alertView(state)) // this tick's events; App dedupes across frames
  })
  return null
}

/** dedupe & cap the alert queue: rAF frames may replay the same step's events */
function mergeAlerts(prev: Alert[], next: Alert[]): Alert[] {
  const seen = new Set(prev.map(a => `${a.tick}:${a.text}`))
  const add = next.filter(a => !seen.has(`${a.tick}:${a.text}`))
  if (add.length === 0) return prev
  return [...prev, ...add].slice(-5)
}

// --- visuals ---------------------------------------------------------------

const RING_RADIUS: Record<EntityKind, number> = {
  drone: 70, fighterJet: 70, helicopter: 70, stealthBomber: 90,
  interceptor: 70, awacs: 100, ewJammer: 60, airfield: 300, aaBattery: 70,
  radarStation: 70, supplyDepot: 70,
}

/** §7.2/§7.4: ownership-colored rings; a fight over an OWNED zone reads yellow
 * (empty zones keep §7.4's internal contested flag — don't confuse the eye) */
function zoneColor(z: ZoneView): string {
  if (z.contested && z.owner !== null) return '#e8d24b'
  return z.owner === 0 ? '#41c4ff' : z.owner === 1 ? '#ff4b3e' : '#5a6a7a'
}

function ZonesView({ zones }: { zones: ZoneView[] }) {
  return (
    <group>
      {zones.map(z => {
        const color = zoneColor(z)
        return (
          <group key={z.id}>
            <mesh position={[z.x, 18, z.z]} rotation={[-Math.PI / 2, 0, 0]}>
              <ringGeometry args={[z.r - 14, z.r, 40]} />
              <meshBasicMaterial color={color} transparent opacity={0.85} toneMapped={false} depthWrite={false} />
            </mesh>
            {/* contested: the pulse overlay breathes while you fight for it */}
            {z.contested && z.owner !== null && <LiveRing color={color} r={z.r} />}
            <mesh position={[z.x, 12, z.z]} rotation={[-Math.PI / 2, 0, 0]}>
              <circleGeometry args={[z.r, 40]} />
              <meshBasicMaterial color={color} transparent opacity={z.owner === null ? 0.06 : 0.14} depthWrite={false} />
            </mesh>
          </group>
        )
      })}
    </group>
  )
}

function UnitMarker({ unit, selected }: { unit: UnitView; selected: boolean }) {
  return (
    <group>
      <group position={[unit.x, unit.y, unit.z]} rotation={[0, -unit.heading, 0]}>
        <UnitBody kind={unit.kind} color={SIDE_COLORS[unit.owner]} aliveCount={unit.aliveCount} formation={unit.formation} ghost={unit.ghost} />
      </group>
      {selected && (
        <mesh position={[unit.x, 14, unit.z]} rotation={[-Math.PI / 2, 0, 0]}>
          <ringGeometry args={[RING_RADIUS[unit.kind] - 8, RING_RADIUS[unit.kind], 32]} />
          <meshBasicMaterial color="#f4f8ff" transparent opacity={0.9} toneMapped={false} depthWrite={false} />
        </mesh>
      )}
    </group>
  )
}

/** §5.6 wreck markers: dimmed, 60 s then gone (sim prunes by untilTick) */
function WrecksView({ wrecks }: { wrecks: WreckView[] }) {
  return (
    <group>
      {wrecks.map(w => (
        <mesh key={w.id} position={[w.pos.x, 10, w.pos.z]} scale={[1, 0.3, 0.8]}>
          <octahedronGeometry args={[55]} />
          <meshStandardMaterial color="#2c3744" flatShading roughness={1} emissive="#ff5a1e" emissiveIntensity={0.18} toneMapped={false} transparent opacity={0.5} />
        </mesh>
      ))}
    </group>
  )
}

function BombsView({ bombs }: { bombs: BombView[] }) {
  return (
    <group>
      {bombs.map((b, i) => (
        <mesh key={i} position={[b.x, 500, b.z]} rotation={[0, 0, -Math.PI / 2]}>
          <cylinderGeometry args={[5, 5, 22, 8]} />
          <meshStandardMaterial color="#ffd166" flatShading roughness={0.6} emissive="#7a5b10" />
        </mesh>
      ))}
    </group>
  )
}

function Controls() {
  const controls = useThree(s => s.controls) as unknown as
    | { mouseButtons?: { LEFT: MOUSE | null; MIDDLE: MOUSE; RIGHT: MOUSE }; target: Vector3; update: () => void }
    | null
  const camera = useThree(s => s.camera)
  const held = useRef<KeyState>({ forward: false, back: false, left: false, right: false })

  useEffect(() => {
    if (controls) {
      // LEFT = null disables orbit on the button reserved for select/marquee;
      // the controls instance is intentionally mutated (r3f imperative API)
      // oxlint-disable-next-line react/immutability
      controls.mouseButtons = { LEFT: null, MIDDLE: MOUSE.PAN, RIGHT: MOUSE.ROTATE }
    }
  }, [controls])

  // WASD pans the whole rig (camera + orbit target travel together), so zoom
  // and rotation keep working exactly as before while you traverse the map
  useEffect(() => {
    const set = (down: boolean, code: string): boolean => {
      const k = held.current
      const was = { ...k }
      if (code === 'KeyW') k.forward = down
      if (code === 'KeyS') k.back = down
      if (code === 'KeyA') k.left = down
      if (code === 'KeyD') k.right = down
      return was.forward !== k.forward || was.back !== k.back || was.left !== k.left || was.right !== k.right
    }
    const down = (e: KeyboardEvent): void => {
      if (set(true, e.code) && !e.repeat) e.preventDefault()
    }
    const up = (e: KeyboardEvent): void => {
      set(false, e.code)
    }
    const blur = (): void => { held.current = { forward: false, back: false, left: false, right: false } }
    window.addEventListener('keydown', down)
    window.addEventListener('keyup', up)
    window.addEventListener('blur', blur)
    return () => {
      window.removeEventListener('keydown', down)
      window.removeEventListener('keyup', up)
      window.removeEventListener('blur', blur)
    }
  }, [])

  const forward = useRef(new Vector3())
  useFrame((_, dt) => {
    if (!controls) return
    const k = held.current
    if (!k.forward && !k.back && !k.left && !k.right) return
    camera.getWorldDirection(forward.current)
    // speed grows with the orbit distance: zoomed out covers the map fast,
    // zoomed in stays precise
    const dist = camera.position.distanceTo(controls.target)
    const speed = Math.max(dist * 0.6, 800) * dt
    const d = wasdDisplacement(k, { x: forward.current.x, z: forward.current.z }, speed)
    // eslint-style escape: drei's controls object is imperative API by design
    // oxlint-disable-next-line react/immutability
    camera.position.x += d.x
    // oxlint-disable-next-line react/immutability
    camera.position.z += d.z
    // oxlint-disable-next-line react/immutability
    controls.target.x += d.x
    // oxlint-disable-next-line react/immutability
    controls.target.z += d.z
    controls.update()
  })

  return (
    <OrbitControls makeDefault enableDamping dampingFactor={0.2}
      minDistance={600} maxDistance={16000} maxPolarAngle={Math.PI * 0.47} />
  )
}

// --- input ----------------------------------------------------------------

/** Screen-space selection + right-click orders (§8 interaction model, phase 1) */
function Interaction({
  units,
  onSelect,
  onOrder,
  onMarquee,
}: {
  units: UnitView[]
  onSelect: (ids: number[]) => void
  onOrder: (kind: CommandKind, payload: { point?: Vec2; targetId?: number }) => void
  onMarquee: (rect: Rect | null) => void
}) {
  const { camera, gl } = useThree()
  const data = useRef({ units, onSelect, onOrder, onMarquee })
  useEffect(() => {
    data.current = { units, onSelect, onOrder, onMarquee }
  })

  useEffect(() => {
    const el = gl.domElement
    let drag: { x: number; y: number; button: number; moved: boolean } | null = null

    const screenPos = (u: UnitView): [number, number] => {
      const v = new Vector3(u.x, u.y, u.z).project(camera)
      return [((v.x + 1) / 2) * el.clientWidth, ((1 - v.y) / 2) * el.clientHeight]
    }
    const nearestUnit = (px: number, py: number, owner?: PlayerId): number | null => {
      let bestId: number | null = null
      let bestD = CLICK_RADIUS
      for (const u of data.current.units) {
        if (owner !== undefined && u.owner !== owner) continue
        const [sx, sy] = screenPos(u)
        const d = Math.hypot(sx - px, sy - py)
        if (d < bestD) {
          bestId = u.id
          bestD = d
        }
      }
      return bestId
    }
    const groundPoint = (px: number, py: number): Vec2 => {
      const v = new Vector3((px / el.clientWidth) * 2 - 1, -(py / el.clientHeight) * 2 + 1, 0.5).unproject(camera)
      const dir = v.sub(camera.position).normalize()
      const t = -camera.position.y / dir.y
      return { x: camera.position.x + dir.x * t, z: camera.position.z + dir.z * t }
    }

    const down = (e: PointerEvent) => {
      drag = { x: e.offsetX, y: e.offsetY, button: e.button, moved: false }
    }
    const move = (e: PointerEvent) => {
      if (!drag) return
      const dx = e.offsetX - drag.x
      const dy = e.offsetY - drag.y
      if (dx * dx + dy * dy > 36) drag.moved = true
      if (drag.button === 0 && drag.moved) {
        data.current.onMarquee({
          x0: Math.min(drag.x, e.offsetX),
          y0: Math.min(drag.y, e.offsetY),
          x1: Math.max(drag.x, e.offsetX),
          y1: Math.max(drag.y, e.offsetY),
        })
      }
    }
    const up = (e: PointerEvent) => {
      if (!drag) return
      const was = drag
      drag = null
      data.current.onMarquee(null)
      if (was.button === 0) {
        if (was.moved) {
          const x0 = Math.min(was.x, e.offsetX)
          const y0 = Math.min(was.y, e.offsetY)
          const x1 = Math.max(was.x, e.offsetX)
          const y1 = Math.max(was.y, e.offsetY)
          const ids = data.current.units
            .filter(u => {
              const [sx, sy] = screenPos(u)
              return sx >= x0 && sx <= x1 && sy >= y0 && sy <= y1
            })
            .map(u => u.id)
          data.current.onSelect(ids)
        } else {
          const hit = nearestUnit(e.offsetX, e.offsetY)
          data.current.onSelect(hit ? [hit] : [])
        }
      } else if (was.button === 2 && !was.moved) {
        const target = nearestUnit(e.offsetX, e.offsetY, 1)
        if (target !== null) data.current.onOrder('attack', { targetId: target })
        else data.current.onOrder('attackMove', { point: groundPoint(e.offsetX, e.offsetY) })
      }
    }
    const menu = (e: MouseEvent) => e.preventDefault()
    const leave = () => {
      // leaving mid-drag just cancels the gesture; no click/selection
      drag = null
      data.current.onMarquee(null)
    }

    el.addEventListener('pointerdown', down)
    el.addEventListener('pointermove', move)
    el.addEventListener('pointerup', up)
    el.addEventListener('pointerleave', leave)
    el.addEventListener('contextmenu', menu)
    return () => {
      el.removeEventListener('pointerdown', down)
      el.removeEventListener('pointermove', move)
      el.removeEventListener('pointerup', up)
      el.removeEventListener('pointerleave', leave)
      el.removeEventListener('contextmenu', menu)
    }
  }, [camera, gl])
  return null
}

// --- app ------------------------------------------------------------------

export default function App() {
  const [state, setState] = useState<MatchState | null>(null)
  // §10.2: the difficulty picker spawns the match — the seed stays fixed
  if (!state) return <DifficultySelector onStart={difficulty => setState(createMatch([1337, 24, 60, 5], { difficulty }))} />
  return <Battle state={state} />
}

/** A running match: 3D world + §8.6 HUD chrome issuing §8.1 commands */
function Battle({ state }: { state: MatchState }) {
  const pendingRef = useRef<Command[]>([])
  const [units, setUnits] = useState<UnitView[]>([])
  const [wrecks, setWrecks] = useState<WreckView[]>([])
  const [bombs, setBombs] = useState<BombView[]>([])
  const [zones, setZones] = useState<ZoneView[]>([])
  const [selected, setSelected] = useState<number[]>([])
  const [marquee, setMarquee] = useState<Rect | null>(null)
  const [alerts, setAlerts] = useState<Alert[]>([])
  const [tracers, setTracers] = useState<TracerFx[]>([])
  const tracerKey = useRef(0)
  const [explosions, setExplosions] = useState<ExplosionFx[]>([])
  const explosionKey = useRef(0)
  // §5.6: a brand-new wreck = a kill = one explosion flash (render-only diff)
  const seenWrecks = useRef<Set<number>>(new Set())
  const selectedSet = useMemo(() => new Set(selected), [selected])

  const handleOrder = (kind: CommandKind, payload: { point?: Vec2; targetId?: number }) => {
    const own = units.filter(u => selectedSet.has(u.id) && u.owner === 0 && !u.ghost).map(u => u.id)
    if (own.length === 0) return
    pendingRef.current.push({ playerId: 0, kind, unitIds: own, ...payload })
  }

  const handleBuild = (buildKind: BuildKind) => {
    pendingRef.current.push({ playerId: 0, kind: 'build', unitIds: [], buildKind })
  }

  const handleFormation = (formation: Formation) => {
    // one command per squadron: a shape switch is immediate and per-squadron (§8.4)
    for (const squad of selectedSet) {
      const u = state.entities.get(squad)
      if (u && u.owner === 0 && u.kind === 'drone') {
        pendingRef.current.push({ playerId: 0, kind: 'setFormation', unitIds: [squad], formation })
      }
    }
  }

  const winner = state.winner
  const hud = hudView(state, 0, selected)
  const mini = minimapView(state, 0)

  return (
    <div style={{ position: 'relative', width: '100vw', height: '100vh' }}>
      <Canvas camera={{ position: [0, 2600, 3200], fov: 50, near: 1, far: 60000 }} shadows>
        <color attach="background" args={['#0a1420']} />
        <fogExp2 attach="fog" args={['#0d1830', 0.000042]} />
        <Lights />
        <World />
        <SimLoop state={state} pendingRef={pendingRef} onView={setUnits} onZones={setZones}
          onWrecks={ws => {
            setWrecks(ws)
            const fresh = ws.filter(w => !seenWrecks.current.has(w.id))
            if (fresh.length > 0) {
              for (const w of fresh) seenWrecks.current.add(w.id)
              setExplosions(prev => [...prev, ...fresh.map(w => ({
                key: ++explosionKey.current,
                x: w.pos.x,
                z: w.pos.z,
                born: performance.now(),
              }))].slice(-40))
            }
          }}
          onBombs={setBombs}
          onShots={shots => setTracers(prev => {
            if (shots.length === 0) return prev
            const add = shots.map(sh => ({
              key: ++tracerKey.current,
              from: { ...sh.from },
              to: { ...sh.to },
              fromY: cruiseAlt(sh.attackerKind),
              toY: cruiseAlt(sh.targetKind),
              owner: sh.owner,
              born: performance.now(),
            }))
            return [...prev, ...add].slice(-120)
          })}
          onAlerts={next => setAlerts(prev => mergeAlerts(prev, next))} />
        <ZonesView zones={zones} />
        <WrecksView wrecks={wrecks} />
        <BombsView bombs={bombs} />
        <TracersView tracers={tracers} onGc={expired => setTracers(prev => prev.filter(t => !expired.includes(t.key)))} />
        <ExplosionsView explosions={explosions} onGc={expired => setExplosions(prev => prev.filter(e => !expired.includes(e.key)))} />
        {units.map(u => (
          <UnitMarker key={u.id} unit={u} selected={selectedSet.has(u.id)} />
        ))}
        <Interaction units={units.filter(u => !u.ghost)} onSelect={setSelected} onOrder={handleOrder} onMarquee={setMarquee} />
        <Controls />
        {/* twilight look: bright emissives bloom, corners fall off into the dark */}
        <EffectComposer multisampling={4}>
          <Bloom mipmapBlur luminanceThreshold={0.22} luminanceSmoothing={0.15} intensity={0.9} />
          <Vignette offset={0.25} darkness={0.55} />
        </EffectComposer>
      </Canvas>
      {marquee && (
        <div
          style={{
            position: 'fixed',
            left: marquee.x0,
            top: marquee.y0,
            width: marquee.x1 - marquee.x0,
            height: marquee.y1 - marquee.y0,
            border: '1px solid #41c4ff',
            background: 'rgba(65,196,255,0.08)',
            pointerEvents: 'none',
          }}
        />
      )}
      {winner === null && <SelectionPanel hud={hud} onFormation={handleFormation} />}
      {winner === null && <BuildBar hud={hud} onBuild={handleBuild} />}
      {winner === null && (
        <UnitRoster roster={hud.roster} selected={selectedSet} onSelect={id => setSelected([id])} />
      )}
      {winner === null && <Minimap mini={mini} matchTime={state.tick} />}
      <Alerts alerts={alerts} />
      {winner !== null && (
        <div
          style={{
            position: 'fixed',
            top: 20,
            left: '50%',
            transform: 'translateX(-50%)',
            fontFamily: "'Segoe UI', system-ui, sans-serif",
            fontSize: 30,
            letterSpacing: 8,
            color: winner === 1 ? '#ff4b3e' : '#41c4ff',
            textShadow: '0 0 28px rgba(65,196,255,0.35)',
          }}
        >
          {winner === 'draw' ? 'STALEMATE' : winner === 0 ? 'VICTORY' : 'DEFEAT'}
        </div>
      )}
    </div>
  )
}
