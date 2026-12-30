# TesserGrid for Windows

**Customizable regular & dynamic mosaic window tiling for Windows 10 and Windows 11.**

TesserGrid is a native C# / .NET 8 WPF + Win32 port of [TesserGrid for macOS](https://github.com/TesserGrid/tessergrid-macos) with full feature parity (v0.3.0) and 100% cross-platform layout JSON compatibility with macOS and [Linux](https://github.com/TesserGrid/tessergrid-linux).

---

## Features

- **Regular & Dynamic Mosaic Grids** — Use classic rows × columns or split any individual tile horizontally/vertically into asymmetric layouts (*Focus + Stack*, *Ultrawide Bento*, *Dashboard 1 + 3*, or custom trees).
- **Tile Windows with Dwindle** — From the System Tray or a custom shortcut (unassigned by default), arrange visible resizable windows on the active monitor once without modifying your saved grid layout. The focused window goes first when eligible; each split halves the remaining space alternating from the display's longer axis (left/right then top/bottom on landscape; top/bottom then left/right on portrait), preserving active margins and gaps. Guards against `> 13` windows or tiles smaller than `80 × 80 px`, keeps Undo history, and reports partial placement counts if an app refuses a move.
- **Directional Window Focus** — Use the **Focus Window** System Tray submenu or assign shortcuts in **Settings → Shortcuts** (unassigned by default) to move keyboard focus to an adjacent visible, resizable standard window (`Focus Left`, `Focus Right`, `Focus Up`, `Focus Down`) on the same monitor without rearranging any windows. Serializes rapid focus commands, skips empty gaps and excluded apps, tolerates minor 1–4 px edge overlaps, and keeps front-to-back tie-breaking.
- **Opt-In Automatic Window Tiling** — Enable **Automatically Tile Windows** in **Settings → General** or the System Tray (off by default) to reflow standard windows on each affected monitor into its active Virtual Desktop grid whenever windows open, close, minimize, hide, or return. Preserves your current arrangement on enable, resume, cross-display moves, Grid Editor close, and Virtual Desktop switches until the next window change; defers while dragging or using overlays; skips excluded apps and dialogs/tool windows; reserves tiles covered by per-app rules; and suspends automatically when paused.
- **Drag-to-Snap Overlay, Edge Snapping & Restore on Unsnap** — Hold `Shift` (configurable: `Shift`, `Win`, `Alt`, `Ctrl`, or `None`) while dragging any window to preview grid tiles. Hold the secondary sweep key (`Alt` by default) to sweep across multiple tiles, or hover over a divider/corner to auto-span. Supports optional **Drag-to-Edge Snapping** (top edge = grid, left/right = halves), **Restore Original Size on Unsnap**, configurable **Overlay Opacity** (`40–100%`), and **Activation Delay** (`0–500 ms`). Right-click or `Esc` cancels.
- **Quick Snap Overlay, Halves/Quarters, Swap, Center, Auto-Tile & Pause** — Launch the interactive **Quick Snap Overlay** (`Ctrl+Alt+Space`, keys `1–9`/`0`/`A–Z`, Numpad, Arrows & `Shift` spanning), snap to Halves & Quarters, **Center Window** (`Ctrl+Alt+C`), **Swap Windows** with adjacent grid tiles, **Auto-Tile All Open Windows**, or toggle **Pause / Resume TesserGrid**.
- **Per-App Auto-Snap Rules** — Automatically snap newly opened windows matching an app executable (with optional window title filter, tile, layout, and monitor overrides) via **Settings → App Rules**.
- **Linked Window Resizing & Grid Lock** — Dragging a snapped window's edge dynamically shifts the shared grid divider and resizes adjacent snapped windows in lockstep. Toggle **Lock Grid Layout** (`Ctrl+Alt+L` or system tray) to protect dividers from accidental edits.
- **Full Interactive Grid Editor (`Ctrl+Alt+G`)** — Fullscreen visual editor with:
  - Draggable dividers with live percentage badges and `Shift` 5% snap ruler guides
  - Keyboard editing (`Tab` / `Shift+Tab` focus, Arrow keys 5%, `Alt+Arrow` 1%, `Del` remove divider)
  - 50-step Undo/Redo (`Ctrl+Z` / `Ctrl+Shift+Z` / `Ctrl+Y`) with drag/slider/name coalescing
  - **Default** vs **Custom** preset grouping with automatic non-destructive forking when editing a Default preset
  - Unsaved-changes confirmation guards, Top/Bottom HUD flip, per-preset Window Gap & Screen Margin sliders, and Reset All Grids
- **Hybrid Named Workspaces & Virtual Desktops** — Create named **App Workspaces** (with starter templates like *Work* `Alt+W` and *Comms* `Alt+C`) pairing a grid layout, optional pinned apps, and switch / send-app hotkeys; rename native Windows Virtual Desktops with custom switch & move-window hotkeys (`IVirtualDesktopManager`), configurable follow/re-snap behavior, and an optional multi-monitor System Tray workspace indicator (`Work · Docs`).
- **Multi-Monitor & Virtual Desktop Support** — Per-monitor DPI v2 (`PerMonitorV2`) precision, DWM invisible border compensation (snapped windows align flush to the exact pixel), automatic monitor name disambiguation, auto-realign on display changes, and per-Windows Virtual Desktop layout overrides.
- **43 Customizable Global Shortcuts** — Move, Focus Window, Swap, Expand, Shrink, Move to Next/Previous Display or Desktop, Halves & Quarters, Center Window, Quick Snap Overlay, Auto-Tile All Windows, Tile Windows with Dwindle, Snap Full Grid, Undo Last Snap (20-step per-window history), Open Grid Editor, Cycle Next/Previous Layout, Toggle Lock Grid Layout, and Pause/Resume — with live Windows hotkey conflict detection and F1–F20/Numpad/Navigation key support.
- **Portable JSON Layout Import/Export & Localization** — Import `.json` layout bundles exported from TesserGrid on macOS or Linux (with automatic built-in preset deduplication), plus built-in English & Brazilian Portuguese (`pt-BR`) localization.

---

## Default Keyboard Shortcuts

Designed to avoid conflicts with built-in Windows Aero Snap (`Win+Arrows`) and Virtual Desktops (`Win+Ctrl+Arrows`):

| Action | Default Shortcut |
| --- | --- |
| Move Window (Left / Right / Up / Down) | `Ctrl + Alt + ← / → / ↑ / ↓` |
| Move to Next / Previous Display | `Ctrl + Alt + Win + → / ←` |
| Expand Span (Left / Right / Up / Down) | `Ctrl + Alt + Shift + ← / → / ↑ / ↓` |
| Shrink Span (Right / Left / Bottom / Top) | `Ctrl + Shift + Win + ← / → / ↑ / ↓` |
| Quick Snap Overlay | `Ctrl + Alt + Space` |
| Center Window | `Ctrl + Alt + C` |
| Snap to Full Grid | `Ctrl + Alt + Enter` |
| Undo Last Snap | `Ctrl + Alt + Z` |
| Open Interactive Grid Editor | `Ctrl + Alt + G` |
| Cycle Next / Previous Grid Layout | `Ctrl + Alt + ]` / `Ctrl + Alt + [` |
| Toggle Lock Grid Layout | `Ctrl + Alt + L` |

Additional optional actions (Focus Window Left/Right/Up/Down, Tile Windows with Dwindle, Halves & Quarters, Swap Window, Move to Next/Previous Desktop, Tile All Open Windows, Pause / Resume TesserGrid) are available to bind in **Settings → Shortcuts**.

---

## Download & Run

Download the portable release for your architecture from [GitHub Releases](https://github.com/TesserGrid/tessergrid-windows/releases):

- `TesserGrid-vX.Y.Z-win-x64.zip` — Intel / AMD 64-bit Windows 10 & 11
- `TesserGrid-vX.Y.Z-win-arm64.zip` — Snapdragon / ARM64 Windows 11

Extract the archive and run `TesserGrid.exe` (self-contained — no separate .NET runtime installation required). TesserGrid runs quietly in the Windows system tray; double-click the tray icon to open the Interactive Grid Editor, or right-click for the full menu and Settings.

---

## Building from Source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows 10/11:

```powershell
# Restore, build, and run unit tests
dotnet test TesserGrid.sln -c Release

# Run the desktop app
dotnet run --project src/TesserGrid.App/TesserGrid.App.csproj

# Publish self-contained single-file binary (win-x64 or win-arm64)
dotnet publish src/TesserGrid.App/TesserGrid.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

---

## Project Structure

- `src/TesserGrid.Core` — Pure `net8.0` C# library (zero UI/OS dependencies): regular & mosaic grid models, frame/hit-test/linked-resize geometry, atomic JSON persistence (`%APPDATA%\TesserGrid\state.json`), controller, and interactive editor state machine.
- `src/TesserGrid.App` — Native `net8.0-windows` WPF + Win32 P/Invoke tray application (`DwmGetWindowAttribute` frame compensation, `IVirtualDesktopManager`, `RegisterHotKey`, `SetWinEventHook`, per-monitor DPI v2 overlay, editor, and settings).
- `tests/TesserGrid.Core.Tests` — Comprehensive xUnit test suite covering geometry, mosaic operations, linked resizing, macOS/Linux JSON interoperability, controller workflows, and grid editor undo/redo/forking.

---

## License

TesserGrid for Windows is licensed under the [GNU General Public License v3.0](LICENSE).
