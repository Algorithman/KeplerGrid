# KeplerGrid

A high-performance data grid control for [Avalonia](https://avaloniaui.net) — built from scratch, MIT licensed, and behavior-compatible with a mature WPF `DataGridControl` feature set. If you're migrating to Avalonia, this might be the control you were missing.

> Named after Johannes Kepler, whose *Tabulae Rudolphinae* remain some of the most famous data tables ever computed.

## Features

**Layout & display**
- Table view with row recycling and column virtualization for large data sets
- Sticky (frozen) headers, footers and group headers while scrolling
- Fixed columns with a draggable splitter
- Alternating rows, grid lines, row selector pane, custom content templates per column

**Sorting & grouping**
- Multi-column sorting with sort index shown in headers (`MaxSortLevels`)
- Drag column headers into the group-by area; reorder levels by dragging chips
- Hierarchical group-by across master/detail levels
- Expandable groups with customizable group headers/footers and inline stats

**Filtering**
- Filter row with debounced per-column editors and a mini expression syntax (`>`, `<>`, `Contains`, `AND`, `OR`, …)
- Auto-filter dropdown with distinct-values checklist per column
- Advanced AND/OR expression editor

**Editing & validation**
- Configurable edit triggers (F2, click, type-to-edit, per-editor key gestures)
- Default editors by data type (text, numeric, date, checkbox, enum/fk combos) + custom `CellEditor`s
- Cell/row validation with restrictive vs. non-restrictive errors and cascade validation
- Insertion row with rapid continuous-entry mode

**Data**
- Foreign-key lookups (show display values everywhere, edit via combo boxes)
- Master-detail nested grids
- Selection: row or cell unit, ranges, group selection
- Built-in search (Ctrl+F, F3 navigation)
- Stats/aggregates (count, sum, avg, min, max, …) in grid and group footers
- Settings persistence (column widths, sort, group, filter state)
- Clipboard export (CSV/HTML), printing and print preview

## Status

🚧 Early development — the core grid (sorting, grouping, filter row, selection, virtualization) is being built first. See [ROADMAP.md](ROADMAP.md) for the implementation plan.

## Getting started

```bash
dotnet add package KeplerGrid
```

```xml
xmlns:k="clr-namespace:KeplerGrid;assembly=KeplerGrid"

<k:KeplerGrid ItemsSource="{Binding Orders}"
              MaxSortLevels="16"
              SelectionUnit="Row">
    <k:KeplerGrid.FixedHeaders>
        <k:HierarchicalGroupByControl />
        <k:FilterRow />
    </k:KeplerGrid.FixedHeaders>
</k:KeplerGrid>
```

## Why another grid?

Avalonia ships a basic `DataGrid` and an excellent `TreeDataGrid` — but nothing that recreates the mature UX of a mature WPF DataGrid: sticky headers, the filter row, multi-column sort with visible sort indexes, hierarchical group-by, per-column filter expressions. KeplerGrid exists to close that gap, with a from-scratch implementation (no third-party code inherited).

## License

[MIT](LICENSE) — free for any use. KeplerGrid is written from scratch; no proprietary code is included.

## Support

If KeplerGrid saves you time, consider leaving a tip — it directly funds development:

[![Ko-fi](https://img.shields.io/badge/Ko--fi-support%20KeplerGrid-ff5f5f)](https://ko-fi.com/YOUR_KOFI_ID)

*(replace the link with your Ko-fi page, or add a `FUNDING.yml` so GitHub shows a Sponsor button)*
