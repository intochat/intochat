# ADR-0003: `HostOsShellMode` Native OS Windows on Desktop

- **Status:** Accepted
- **Date:** 2026-12-20
- **Horizon:** v1.0 GoLive & v2.0 Stage A

## Context
Early prototypes rendered a desktop-in-desktop shell (`LiveDesktopShell` with custom window frames and `OsBar`) inside a single host window on Windows and macOS, fighting native `Alt+Tab` / `Cmd+Tab`, OS Snap, and multi-monitor workflows.

## Decision
On Windows, macOS, and Linux desktops, default to **`HostOsShellMode`**: a Chat-first portal with a right split-pane dock and 1-click pop-out into real independent native OS windows (`Settings`, `GridCraft`, `FigCraft`, etc.). Preserve `LiveDesktopShell` strictly for browser tabs and bare-metal `PID 1` `ui/drm` appliances.

## Rejected Alternatives
- **Desktop-in-desktop shell everywhere:** Rejected because power users and everyday users expect native OS window management on host OSes.

## Consequences & Ratchet
- **Positive:** Seamless Stage-A adoption on Windows/macOS/Linux while preserving full `LiveDesktopShell` for Stage-B bare-metal OS.
- **Ratchet:** `docs/specs/product-spec.md` §1 & Flutter shell tests.
