# Changelog

All notable changes to TesserGrid for Windows will be documented in this file.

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
- Initial native Windows 10 & 11 port (C# / .NET 8 WPF + Win32 P/Invoke) at full feature parity with TesserGrid for macOS v0.1.6:
  - Pure `TesserGrid.Core` engine supporting Regular grids, Dynamic Mosaic split trees, divider/corner auto-span, sweep spanning, and linked window resizing.
  - Pixel-accurate Win32 window snapping with `DWMWA_EXTENDED_FRAME_BOUNDS` drop-shadow compensation, `PerMonitorV2` DPI awareness, and automatic restore of maximized windows.
  - Windows Virtual Desktop detection (`IVirtualDesktopManager` COM + Explorer registry) with per-monitor and per-desktop layout overrides and stale override pruning.
  - Full Interactive Grid Editor (`Ctrl+Alt+G`) with 50-step Undo/Redo, drag/slider/rename coalescing, 5% Shift snap ruler guides, `Tab`/Arrow/`Alt`+Arrow/`Delete` keyboard controls, Default → Custom automatic forking, unsaved-changes confirmation guards, Top/Bottom HUD anchor flip, and Reset All Grids.
  - System tray menu (`NotifyIcon`) mirroring the macOS menu bar structure, including Lock Grid Layout, per-preset Window Gap & Screen Margin controls, quick snaps, and update checker.
  - Tabbed Settings window (General, Shortcuts with live Win32 hotkey conflict detection, Grid & Spacing with live canvas preview & macOS/Linux compatible `.json` Import/Export, Excluded Apps, and About).
  - Self-contained single-file `win-x64` and `win-arm64` portable releases via GitHub Actions.
