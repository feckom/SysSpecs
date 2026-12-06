# Session Memory — SysSpecs

## Project Overview
- **Workspace**: `c:\Projects\SysSpecs`
- **Project**: `SysSpecs.csproj` (.NET / Windows desktop app)
- **Build & Run**:
  - `build.bat` — builds Release single-file `publish\SysSpecs.exe`
  - `run.bat` — runs `publish\SysSpecs.exe` (builds first if missing)

## Workflow Rules
- Local `.git` repository initialized (`user.name = Operator`, `user.email = operator@localhost`).
- Auto-commit changes after completing milestones or logical units of work.
- Work autonomously until a critical decision or critical error occurs.
- Keep `SESSION_MEMORY.md` updated with key decisions, changes, and current status.

## Session Log
- **2026-12-03**:
  - Initialized local `.git` repository.
  - Verified existing `build.bat` and `run.bat`.
  - Created `SESSION_MEMORY.md` for persistent session memory.
- **2026-12-06**:
  - Fixed WMI handle leaks (`ManagementObject` / `ManagementObjectCollection` disposal), `SensorReader` thread-safety on close, Intel Arc GPU temperature support, empty/zero WMI fields, `FitToSummary` overriding saved/maximized window bounds, concurrent refresh guard, `SaveSnapshot` filter index clamping, and wide-line clipping in `SnapshotExport` and `InfoView`.
  - Improved UI responsiveness and clarity while preserving compactness: horizontal+vertical scrolling, dark-themed menu & context menu, double-buffered status bar with border, hover highlights & accent bar in `NavPanel` and `InfoView`, clickable section headers in Summary, temperature color-coding (`<65°C` green, `65-79°C` amber, `>=80°C` red), bold section titles with subtle dividers, dimmed sub-items, and keyboard shortcuts (`F5`, `Ctrl+C`, `Ctrl+Shift+C`, `Ctrl+S`, `Ctrl+Shift+S`, `Ctrl+0`).
  - Built and verified `publish\SysSpecs.exe` (`--report` and `--snapshot`).
