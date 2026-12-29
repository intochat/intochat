# ADR-0002: Dockerless Local-First Desktop Boot by Default

- **Status:** Accepted
- **Date:** 2026-12-20
- **Horizon:** v1.0 GoLive

## Context
Requiring Docker Desktop (`Qdrant`, `LiveKit`, `Postgres`, `ArtCraft` containers) at startup blocks non-technical users and adds heavy RAM/startup friction for developers.

## Decision
Desktop IntoChat boots **100% Dockerless** by default using in-process SQLite WAL, embedded `RelateDB`, local vector slab, and native/WASM `ArtCraft` studios. Containers (`hanzhad/devcontainers`, `Qdrant`, `LiveKit`) remain opt-in for autonomous coding slots, servers, and bare-metal `Spark` appliances.

## Rejected Alternatives
- **Unconditional Docker Compose / Aspire container boot on desktop:** Rejected due to installation friction, licensing issues, and slow cold start.

## Consequences & Ratchet
- **Positive:** `< 10s` cold boot on clean Windows/macOS/Linux machines with zero Docker or `.NET SDK` required for end users.
- **Ratchet:** GoLive Gate 1 & `SoftwareTestHarness` in-memory/SQLite test suites.
