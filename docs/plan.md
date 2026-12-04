# Vector Zero Combat — build plan

The detailed game spec lives in [`docs/design/design.md`](design.md). This file tracks the implementation phases and their status.

| # | Phase | Scope | Status |
|---|-------|-------|--------|
| 1 | Vertical slice | Deterministic sim core (tick, movement, targeting, effectiveness matrix, attrition, destruction), 7-kind roster, serialization, minimal R3F client (select + attack/attack-move) | ✅ Done (pushed, `0d12efd`) |
| 2 | Economy & world | Credits (trickle + zones), build queue, structures, zone capture (5 s, garrison-to-earn), annihilation fallback, zone ownership rendering | ✅ Built — tester verification in flight |
| 2.5 | Rulings conformance | §4.6 fire-phase snapshot semantics (D2), §8.8 order-queue precedence + per-entry `orderState`, two-condition annihilation, garrison-to-earn pins, depot slots, §10.2 start state | 🔜 Next |
| 3 | Detection & stealth | Radar/sight ranges, stealth signature gates (0.3/0.6), clouds, jammer effects, AWACS extension, 5 s ghost hysteresis, fog-of-war rendering; remaining commands (bombing strike-run, retreat, formation) | 🔜 Next |
| 4 | Enemy AI | Lightweight strategic AI (utility-scored build/capture/push-or-defend), 3 difficulty levels | 🔜 Next |
| 5 | HUD | Selection panel, credits + build menu, minimap, fog-of-war 3D rendering, polish | 🔜 Next |
| 6 | Backend | FastEndpoints vertical slices, match persistence (save/load/results), xUnit + Testcontainers, docker compose, OTel, Scalar | 🔜 Next (backend untouched so far) |

Cross-cutting: everything TDD (red → green → refactor), tests + coverage green before landing on `main`, design conflicts routed to the game-designer agent whose rulings amend `design.md`.
