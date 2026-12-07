# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

**Vector Zero Combat** — strategic browser-based game set in future aerial combat: drones, drone swarms, fighter jets, helicopters, stealth bombing. Proof of concept for game features, gameplay, and structure. Visuals aim for a photoreal-ish military-sim look (real terrain, ocean, sky, detailed unit models) based on three reference mockups (see `docs/assets.md`); the focus is game rules, game AI, and a dynamic world.

Layout:

- `frontend/` — React + Vite + TypeScript, rendered with three.js via @react-three/fiber. Game simulation and rules live here as pure, render-agnostic TypeScript under `src/combat/`.
- `backend/` — .NET 11 / C# Web API (`VectorZeroCombat.Api`), intended for world persistence / game services.
- `VectorZeroCombat.slnx` — .NET solution (backend projects).

## Commands

Frontend (run from `frontend/`):

- `npm install` — install deps
- `npm run dev` — dev server
- `npm run build` — typecheck + production build
- `npm run lint` — oxlint
- `npm test` — run vitest once
- `npm run test:watch` — vitest in watch mode
- Single test file: `npx vitest run src/combat/airframes.test.ts`

Backend (run from repo root):

- `dotnet build VectorZeroCombat.slnx`
- `dotnet test VectorZeroCombat.slnx`
- `dotnet run --project backend` — API dev server
- `docker compose up` — run/test the full solution locally (docker + docker compose)
- Code coverage must be generatable for both stacks (vitest `--coverage` / xUnit + coverlet + reportgenerator)

## Development rules (binding)

- **Architecture:** backend uses vertical slice architecture. Keep the API simple, fast, and tested; keep cyclomatic complexity low.
- **TDD, always:** all development is TDD — red test first, then implement, then refactor.
- **Tests:** xUnit on the backend, with Testcontainers for anything integration-level (no hand-mocked integration tests). Vitest on the frontend.
- **API framework:** FastEndpoints only — never native (minimal API / controller) classes.
- **API docs:** Scalar, never Swagger/SwaggerUI.
- **Observability:** OpenTelemetry where useful, but keep overhead negligible; don't wrap every hot path.
- **Docker/docker compose:** local solution runs and integration tests use docker compose; .NET tests use Testcontainers.
- **Refactoring:** the user calls refactors; if a refactor is needed, say where and why instead of doing it unprompted.
- **Dependencies:** always strive to keep backend and frontend external packages and tools at the latest versions.

## Conventions

- Frontend: game rules/simulation are pure TypeScript, never mixed with rendering. R3F components consume simulation state only.
- The visual style is a photoreal-ish military-sim look: real ocean, terrain, sky and lighting from imported free/CC0 assets plus procedural environment geometry, with detailed unit meshes tinted by team color (readability still comes from silhouettes + team tinting). Imported assets are allowed; every pack's source and license must be recorded in `docs/assets.md`. The old low-poly flat-shaded rule was superseded 2026-12-07.

## Agents

`.claude/agents/` defines role-specific agents for this project:

- `game-designer` — game rules, balance, world simulation design
- `frontend-developer` — React/R3F rendering, UI, frontend simulation code
- `backend-developer` — .NET/C# services and persistence
- `tester` — test planning and coverage across both stacks
