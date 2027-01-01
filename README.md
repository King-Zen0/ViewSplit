# ViewSplit

An offline Windows desktop tool for splitting turnaround sheets, sprite sheets, and multi-view grids into separate PNG files.

Works cleanly with classic **1×4 side-by-side** sheets, **multi-row grids** (2×2, 2×3, 3×3, etc.), and **uneven / ragged layouts** where rows have different heights or different numbers of columns.

## Features

- **Smart multi-row detection** — Automatically detects horizontal row breaks first, then finds vertical dividers **independently inside each row**. Handles uneven row heights, shifted columns, and ragged layouts (e.g., 3 views in Row 1, 2 in Row 2, 4 in Row 3).
- **Touching-view seam pathfinding** — When views slightly touch or overlap, a dynamic-programming seam finder routes around them and flags the divider in orange so you can review it before exporting.
- **Classic 1×4 compatibility** — Side-by-side four-view sheets automatically keep `Front`, `Left`, `Back`, `Right` naming with quick click-to-swap menus.
- **Interactive layout controls** —
  - `Smart cuts` to re-run auto-detection
  - `Equal grid` to evenly space current rows and columns
  - `Rows − / +` to add or remove horizontal rows
  - Per-row `R# cols − / +` to customize column counts independently for each row
  - `Grid ▾` presets (`1×2` through `4×4`, plus *Set all rows to N cols*)
- **Enhanced Manual crop mode** —
  - Trim individual views with 8 drag handles or exact `X`, `Y`, `W`, `H` pixel inputs
  - `Free crop` toggle to drag a view box anywhere on the sheet, even past dividers
  - `‹ / ›` view switcher, `Reset view`, and `Reset all`
  - Subtle dashed reference dividers stay visible while cropping
- **Flexible naming & export** — Click any view label to rename it, swap with another view, or apply bulk presets (`R1_C1…`, `View_1…`, or `Front/Left/Back/Right`). Exports each sheet into its own subfolder with atomic safe-move writes.
- **Batch support & offline** — Open or drag-and-drop multiple sheets at once. Zero network access; runs 100% locally.
- **Supported formats** — PNG, JPEG, WebP (with Windows WebP Image Extensions), BMP, TIFF (EXIF orientation aware, up to 50 MP / 32,768 px per side).

## Keyboard Shortcuts

| Context | Shortcut | Action |
|---|---|---|
| Global | `Ctrl+O` | Open image sheets |
| Editor | `Ctrl+S` | Save PNGs / open output folder |
| Editor | `Ctrl+R` | Re-run Smart cuts |
| Editor | `PageUp` / `PageDown` | Previous / next sheet |
| Editor | `Arrow keys` (`Shift` for 10 px) | Nudge selected divider |
| Editor | `Double-click` on a view | Enter Manual crop on that view |
| Manual crop | `Tab` / `Shift+Tab` | Next / previous view |
| Manual crop | `1`–`9` | Select view 1–9 |
| Manual crop | `Arrow keys` (`Shift` for 10 px) | Move or resize active edge/box |
| Manual crop | `Enter` / `Esc` | Finish cropping |

## Download

Grab the latest standalone `ViewSplit.exe` from the [Releases](https://github.com/King-Zen0/ViewSplit/releases) page — no installer required.

## Building from Source

ViewSplit uses only the built-in Windows .NET Framework 4.0 C# compiler (`csc.exe`) and WPF — zero external dependencies or NuGet packages.

```bat
build.bat
```

This compiles `ViewSplit.exe` (x64) right in the project folder.

## License

[MIT](LICENSE)
