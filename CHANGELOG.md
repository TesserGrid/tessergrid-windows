# Changelog

All notable changes to **TesserGrid for Windows** will be documented in this file.

## [0.3.0] - 2026-12-30

### Added
- **Directional Window Focus (macOS v0.3.0 Parity)**:
  - Focus adjacent visible, resizable standard windows on the current monitor (`Focus Left`, `Focus Right`, `Focus Up`, `Focus Down`) without rearranging any windows via the System Tray **Snap Front Window → Focus Window** submenu or customizable hotkeys in **Settings → Shortcuts** (new **Focus Window** category right below **Move Window**, unassigned by default).
  - Added `FrameCalculator.NeighborIndex` in `TesserGrid.Core` with 4 px edge-overlap tolerance, directional distance scoring, and front-to-back tie-breaking.
  - Implemented serialized async Win32 focus execution (`AllowSetForegroundWindow` + `BringWindowToTop` + `SetForegroundWindow` with `AttachThreadInput` fallback and foreground settle polling), cancelling in-flight and queued focus tasks on Pause, keeping edge no-ops quiet, and surfacing error toasts only on activation failure.
- **Tile Windows with Dwindle**:
  - One-shot **Tile Windows with Dwindle** action in the System Tray menu and **Settings → Shortcuts → Quick Snap** (unassigned by default).
  - Added `GridLayout.Dwindle` in `TesserGrid.Core` building an alternating half-split mosaic starting from the monitor's longer axis (`Column` on landscape, `Row` on portrait), preserving active margins and gaps without modifying the saved grid, guarding `> 13` windows or tiles `< 80 × 80 px`, clearing temporary snapped state while keeping Undo history, and reporting partial placement counts (`Tiled X of Y Windows`).
- **Opt-In Automatic Window Tiling**:
  - Added persisted `AutomaticTiling` (default `false`) in `AppSettings`, exposed as **Automatically Tile Windows** in **Settings → General** and the System Tray menu (disabled when paused).
  - Dynamically hooks Win32 lifecycle events (`EVENT_OBJECT_CREATE/HIDE/SHOW/DESTROY`, `EVENT_SYSTEM_MINIMIZESTART/END`, `EVENT_SYSTEM_FOREGROUND`) only when enabled and unpaused, filtering strictly to top-level standard windows (`GetAutomaticTilingCandidates`), with 300 ms debounced per-monitor/Virtual-Desktop reflow, preserving current arrangements on enable, resume, cross-display move, desktop/display switch, and Grid Editor close; deferring while dragging or using Quick Snap Overlay; skipping excluded apps; and reserving per-app rule tiles with 4 px spillover tolerance.
- **Localization, Exclusions & Tests**: Added complete Brazilian Portuguese (`pt-BR`) translations in `TesserGridStrings`, unified case-insensitive Excluded Apps matching, and added comprehensive xUnit coverage in `V030FeaturesTests`.

## [0.2.2] - 2026-12-29

### Added
- **Move Windows to Specific Workspaces & Virtual Desktops (macOS v0.2.2 Parity)**:
  - Assign per-Virtual-Desktop **Move Window** shortcuts and per-App Workspace **Send Front App** shortcuts in **Settings → Workspaces**, use relative **Move Window to Previous / Next Desktop** shortcuts, or pick any destination from the new **Move to Desktop / Workspace** System Tray submenu.
  - Added `IVirtualDesktopManager.MoveWindowToDesktop` integration with configurable *Follow window to destination Virtual Desktop* and *Re-snap window to target desktop's grid* toggles.
- **Per-App Auto-Snap Rules (`WindowRule`)**: Automatically snap newly opened windows matching an app executable (with optional case-insensitive window title substring, tile index `1–36`, layout override, and monitor override) via the new **App Rules** tab in Settings and `EVENT_OBJECT_SHOW` monitoring—respecting Excluded Apps and Pause mode.
- **Auto-Tile All Open Windows**: Arrange all visible, resizable standard windows on the active monitor into the current regular or dynamic mosaic grid (focused window in Tile 1) via the System Tray menu or customizable global shortcut.
- **Swap Windows**: Swap the focused window's grid position with the adjacent window (`Left`, `Right`, `Up`, `Down`) via shortcuts or the **Swap Window** System Tray submenu with full undo support for both windows.
- **Quick Snap Overlay, Halves/Quarters, Center, Pause & More**:
  - Interactive **Quick Snap Overlay** (`Ctrl+Alt+Space` — press `1`–`9`/`0`/`A`–`Z`, Numpad, Arrows, `Shift+Arrow`/`Shift+Key` to span, `Enter`/`Space` to commit, `Esc` to cancel, or click/`Shift+click` tiles).
  - **Halves & Quarters** quick-snap actions (tray submenu + shortcuts), **Center Window** (`Ctrl+Alt+C`), **Cycle Previous Layout** (`Ctrl+Alt+[`), and **Pause / Resume TesserGrid** master toggle (with paused System Tray indicator).
  - **Drag-to-Edge Snapping** (`EnableEdgeSnapping`), **Restore Original Window Size on Drag (Unsnap)** (`RestoreSizeOnUnsnap`, skipping on `Esc`/right-click cancel), **Overlay Activation Delay** (`0–500 ms` when Activation Key is `None`), **Overlay Opacity** (`40–100%`), **Show Visual Feedback**, **Auto-Realign on Display Changes** (`SystemEvents.DisplaySettingsChanged`), opt-in daily **Automatic Update Checks** (`CheckForUpdatesAutomatically`), and expanded F1–F20/Numpad/Navigation Win32 hotkey support.
- **Built-in Localization (`en` + `pt-BR`)**: Added `TesserGridStrings` (`TesserGrid.Core.Localization`) with Brazilian Portuguese (`pt-BR`) translations honoring `CultureInfo.CurrentUICulture`.
- **Schema v4 Persistence & Test Coverage**: Added `WindowRules`, `SpaceMoveShortcuts`, `LogicalWorkspace.MoveWindowShortcut`, `ClearedShortcutActions`, automatic new-default shortcut seeding on `< v4` migration, built-in preset deduplication in `MergeImportedLayouts`, and `V022FeaturesTests`.

### Improved & Hardened
- **Updater URL Hardening**: Rejected dot-segment (`..` / `.`) path traversal in download and release-page URLs (`IsAllowedDownloadUrl`, `IsAllowedReleasePageUrl`) and avoided suppressing automatic retry after offline startup failures.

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
