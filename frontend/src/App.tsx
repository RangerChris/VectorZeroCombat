import { Canvas } from '@react-three/fiber'
import { Grid } from '@react-three/drei'

// Proof-of-concept placeholder: wireframe airframes over a grid. Everything
// visual here is disposable — real units/shapes come from the game design work.
function Drone({ position }: { position: [number, number, number] }) {
  return (
    <mesh position={position}>
      <octahedronGeometry args={[0.6, 0]} />
      <meshBasicMaterial color="#41ff8b" wireframe />
    </mesh>
  )
}

function FighterJet({ position }: { position: [number, number, number] }) {
  return (
    <mesh position={position} rotation={[Math.PI / 2, 0, 0]}>
      <coneGeometry args={[0.4, 1.6, 4]} />
      <meshBasicMaterial color="#41c4ff" wireframe />
    </mesh>
  )
}

export default function App() {
  return (
    <div style={{ width: '100vw', height: '100vh' }}>
      <Canvas camera={{ position: [0, 8, 14], fov: 55 }}>
        <Grid
          infiniteGrid
          cellSize={1}
          sectionSize={5}
          fadeDistance={40}
          cellColor="#1a3550"
          sectionColor="#2a6ba8"
        />
        <Drone position={[0, 1.5, 0]} />
        <Drone position={[2, 1, 2]} />
        <Drone position={[-2, 1, 2]} />
        <Drone position={[2, 1, -2]} />
        <Drone position={[-2, 1, -2]} />
        <FighterJet position={[0, 3, 8]} />
      </Canvas>
    </div>
  )
}
