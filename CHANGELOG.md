# Changelog

All notable changes to **TesserGrid for Windows** will be documented in this file.

## [0.2.0] - 2026-12-28

### Added
- **Hybrid Named Workspaces & Virtual Desktops (macOS v0.2.0 Parity)**: Added a new **Workspaces** tab in Settings combining two complementary workflows:
  - **App Workspaces (`LogicalWorkspace`)**: Create named contexts (with starter templates like *Work* `Alt+W` and *Comms* `Alt+C`) pairing an icon, optional grid layout, optional pinned apps (with optional *Hide other apps on switch* focus mode minimizing non-assigned windows via Win32), and a 1-keystroke global hotkey with zero Virtual Desktop switch delay.
  - **Virtual Desktops (Custom Names & Shortcuts)**: Rename your Windows Virtual Desktops (replacing generic `Desktop 1 / Desktop 2` labels across the System Tray, Drag-to-Snap HUD, Grid Editor, and Settings) and assign optional global Win32 hotkeys to jump straight to them.
- **Multi-Monitor System Tray Workspace Indicator & Switcher**: Added a **Show Active Workspace Name in System Tray Tooltip** option displaying the active App Workspace or every monitor's active Desktop side by side (e.g., `Work · Docs`) in left-to-right display order, plus a **Workspaces** switcher submenu in the System Tray menu.
- **One-Click Install & Relaunch with Progress Popup**: Upgraded the update checker to download the matching `win-x64` / `win-arm64` portable ZIP with a dedicated WPF progress popup (live download loading bar, byte/percentage status, SHA-256 verification, and a **Relaunching TesserGrid…** message) before atomically swapping and relaunching `TesserGrid.exe`.
- **Schema v3 Persistence & Test Coverage**: Persisted custom Virtual Desktop names, Desktop shortcuts, App Workspaces, and indicator preferences with backwards-compatible v1/v2 JSON migration, verbatim macOS/Linux v0.2.0 JSON interop, safe layout deletion, stale desktop pruning, cross-shortcut conflict deduplication & detection, and expanded `TesserGrid.Core.Tests` (`WorkspacesV3Tests`, `UpdateReleaseEvaluatorTests`).

### Improved & Hardened
- **Updater Safety & Architecture Matching**: Enforced strict `win-x64` / `win-arm64` asset selection, added `SHA256SUMS.txt` fallback with fail-closed SHA-256 verification, cached `CanInstallInPlace`, added install re-entrancy protection, per-operation timeouts & a 250 MB cap, cancel support, and UTF-8 BOM + named parameters in the PowerShell relaunch helper.
- **Win32 Responsiveness & Accessibility**: Switched app visibility updates to non-blocking `ShowWindowAsync` / `SetWindowPos(..., SWP_ASYNCWINDOWPOS)`, cached PID lookups via `QueryFullProcessImageNameW`, paced multi-step Virtual Desktop switches after modifier release, properly disposed WinForms tray menu trees, coalesced Settings refreshes to the active tab without breaking focus on text-field blur, added `LiveSetting="Polite"` announcements, WCAG AA contrast, High Contrast support, and `AutomationProperties.Name` across controls.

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
