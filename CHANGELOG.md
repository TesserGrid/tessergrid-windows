# Changelog

All notable changes to **TesserGrid for Windows** will be documented in this file.

## [0.1.1] - 2026-12-26

### Fixed
- **Ultrawide Bento Linked Resize**: Fixed `LinkedResizeCalculator.ApplyMosaicResize` matching splits by coordinate alone across sibling subtrees; candidate splits are now scoped to those owning the resized tile's leaves.
- **Non-Finite Value Hardening**: Added `NaN`/`±Infinity` guards across `GridLayout`, `SplitNode`, `FrameCalculator`, `GridEditorSession`, and `TesserGridController`.
- **Corrupt JSON Validation**: Rejected non-object `mosaicRoot` payloads with `PresetStoreErrorCode.InvalidFormat` and hardened `schemaVersion` and `dividerSpanThreshold` parsing in `PresetStore`.

### Improved
- **Expanded xUnit Test Suite**: Grew `TesserGrid.Core.Tests` from 35 to **84 test methods (160 executed xUnit test cases)** across 9 files, including seeded randomized geometric & linked-resize invariant tests and cross-platform macOS/Linux JSON interop.
- **CI & Release Tooling**: Upgraded GitHub Actions workflows to Node 24-compatible versions (`actions/checkout@v7`, `actions/setup-dotnet@v6`).

## [0.1.0] - 2026-12-25

### Added
- **Shared `TesserGrid.Core` Engine (`net8.0`)**: Zero-dependency C# core supporting Regular `Row × Column` and Dynamic Mosaic (split-tree / bento) grids, divider/corner auto-span, sweep spanning, live linked window resizing, 20-step per-window undo history, `WorkspaceState` v2 atomic persistence, and `LayoutsExportBundle` v1 JSON import/export 100% compatible with macOS and Linux.
- **Pixel-Accurate Win32 & DWM Snapping**: Native Windows 10 & 11 (`PerMonitorV2`) window management compensating for invisible drop-shadow borders via `DWMWA_EXTENDED_FRAME_BOUNDS` and automatically restoring maximized windows before snapping.
- **Windows Virtual Desktop Support**: Integrated `IVirtualDesktopManager` COM and Explorer desktop discovery for per-monitor and per-Virtual-Desktop layout overrides, plus stale override cleanup.
- **Fullscreen Interactive Grid Editor (`Ctrl+Alt+G`)**: Visual divider editor with 50-step Undo/Redo, drag/slider/rename coalescing, `Shift` 5% snap ruler guides, `Tab`/Arrow/`Alt+Arrow`/`Delete` keyboard editing, Default & Custom preset grouping with automatic Default → Custom forking, Top/Bottom HUD flip, unsaved-edit confirmation guards, and **Reset All Grids**.
- **System Tray Menu & Tabbed Settings**: Native WPF + Win32 tray app mirroring the macOS menu bar (quick snaps, Window Gap & Screen Margin controls, Lock Grid Layout `Ctrl+Alt+L`, on-demand GitHub Releases update checker) and tabbed Settings (General, Shortcuts with live Win32 hotkey conflict detection, Grid & Spacing with live canvas preview & JSON Import/Export, Excluded Apps, and About).
- **Portable Self-Contained Releases**: Automated GitHub Actions workflow building self-contained single-file `win-x64` and `win-arm64` portable `.zip` archives with `SHA256SUMS.txt`.
