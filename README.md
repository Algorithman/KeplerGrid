# KeplerGrid

A high-performance data grid control for [Avalonia](https://avaloniaui.net) — built from scratch, MIT licensed, and behavior-compatible with a mature WPF `DataGridControl` feature set. If you're migrating to Avalonia, this might be the control you were missing.

> Named after Johannes Kepler, whose *Tabulae Rudolphinae* remain some of the most famous data tables ever computed.

## Features

**Layout & display**
- Table view with row recycling and column virtualization for large data sets
- Sticky (frozen) headers while scrolling; the stat row sits fixed under the data *(group-header pinning and scroll-coupled footers: TODO)*
- Fixed columns with a draggable splitter
- Alternating rows, grid lines, row selector pane, custom content templates per column
- Scroll tips (row preview while dragging the scrollbar), `ItemContainerStyle(Selector)`
- Themes: default (light/dark), classic, Zune — one StyleInclude each, swapped live
- Column chooser: header right-click menu with clear-sorting and live show/hide; the chooser window stages show/hide/move behind apply/cancel

**Sorting & grouping**
- Multi-column sorting with sort index shown in headers (`MaxSortLevels`)
- Drag column headers into the group-by area; reorder levels by dragging chips
- Hierarchical group-by: the group-by area is a tree — the master's levels plus one row per detail relation; chips drag between rows to move a level across contexts (detail relations own their grouping, shared by every nested grid)
- Flattened tree mode: `MasterDetailLayout = Flatten` renders the children as inline rows under their master — each cell at the mapped master column's position (field-name mapping; unmapped strips stay empty), the relation's sort first with the master's sort as the secondary, and the keyboard currency walking onto child rows
- CSV + Excel file export: `ExportToCsv`/`ExportToExcel` (stream or file) with a `CsvExporter`/`ExcelExporter` option surface — headers vs. field names, detail depth, repeat-parent data, culture and date/number formats, per-column `Exportable` gating, group-header rows, and the stats row as **real Excel formulas** (`ExportStatFunctionsAsFormulas`, default on)
- Expandable groups with customizable group headers and inline stats *(group footers: TODO)*

**Filtering**
- Filter row with debounced per-column editors and a mini expression syntax (`>`, `<>`, `Contains`, `AND`, `OR`, …)
- Auto-filter dropdown with distinct-values checklist per column
- Advanced AND/OR expression editor (header right-click): nested criteria per column, operand editors reusing the column's cell editors, unrepresentable criteria pass through untouched

**Editing & validation**
- Configurable edit triggers (F2, click, type-to-edit, per-editor key gestures)
- Default editors by data type (text, numeric, date, checkbox, enum/fk combos) + custom `CellEditor`s
- Cell/row validation with restrictive vs. non-restrictive errors and cascade validation
- Insertion row with rapid continuous-entry mode

**Data**
- Foreign-key lookups (show display values everywhere, edit via combo boxes)
- Master-detail: expanding a master row hosts a nested grid with its own columns, recursively nestable; lazy-load hooks and cancelable expansion
- Selection: row or cell unit, ranges, group selection
- Clipboard copy (Ctrl+C) as text, CSV and HTML at once, with replaceable per-format exporters; drag selected content out (opt-in)
- Built-in search (Ctrl+F): incremental, debounced, highlight matches, expand collapsed groups around hits, F3 navigation
- Stats/aggregates (count, sum, avg, min, max, …) in a stat row and inline in group headers, with format/culture/label placement and an editor window
- Settings persistence (`SaveUserSettings`/`LoadUserSettings`) through a host-provided repository: widths, positions, visibility, titles, fixed columns, sorting, grouping, filters, stat cells — scope flag-selectable
- CSV + Excel file export; print with a built-in preview (zoom, one/two-page, orientation) and Print-to-PDF via a public `KeplerGridPaginator`

## Status

🚧 Early development. **Tier 1 is done** — table view with recycling, fixed columns, multi-column sort, filter row, auto-filter, grouping, selection and currency, foreign-key display values, theming. **Tier 2 is complete** — the editing pipeline (triggers, type-to-edit, default editors by type, custom editors, commit timing, read-only layering, unbound/calculated columns — which sort and filter by their computed values), the insertion row (Default/Continuous modes, default seeding, empty-commit discard, `OverrideReadOnlyForInsertion`, opt-in Delete-key removal), validation (rules on grid and columns, `IDataErrorInfo`, restrictive vs. non-restrictive, cascade), the column chooser and header context menu, the advanced filter editor, clipboard copy and drag-out, search, the stats UI, settings persistence, scroll tips, item container styles and three themes. **Master-detail, the hierarchical group-by tree, the flattened tree mode and CSV/Excel file export are done**; Tier 3 continues with print (done: paginator + preview + PDF) and merged headers, cell spanning, card views; the feature list above marks what is not in yet.

### Insertion row

```xml
<k:KeplerGrid ShowInsertionRow="True"
              InsertionMode="Continuous"
              IsDeleteCommandEnabled="True" />
```

```csharp
grid.InitializingInsertionRow += (_, e) => ((Employee)e.Item).DepartmentId = 1;   // defaults, not user input
grid.DeletingSelectedItems += (_, e) => e.Cancel = !Confirm(e.Items);             // the confirmation seam
```

Editing any cell of the ★ row starts the view's new-item transaction; leaving the row commits what the user typed and discards what they only looked at.

### Validation

Rules attach at grid level and column level and run live as the cell's buffer changes; a rule error blocks its row's commit and keeps the editor open. Data-object errors (`IDataErrorInfo`) style the cell from the first realization on and never block — `CellErrorStyle` or the theme's `:error` visuals show them.

```csharp
grid.Columns["Age"]!.CellValidationRules.Add(new PassthroughCellValidationRule((v, culture) =>   // or subclass CellValidationRule
    int.TryParse(v?.ToString(), out var age) && age < 18 ? CellValidationResult.Invalid("Too young") : null));

grid.ValidationErrorChanging += (_, e) => e.NewValidationError = Localize(e.NewValidationError);   // replace or cancel
```

## Getting started

```bash
dotnet add package KeplerGrid
```

```xml
xmlns:k="clr-namespace:KeplerGrid;assembly=KeplerGrid"

<k:KeplerGrid ItemsSource="{Binding Orders}"
              MaxSortLevels="16"
              SelectionUnit="Row"
              ShowFilterRow="True"
              ShowColumnManager="True" />
```

Cells edit by their type when the grid is not read-only (F2 or typing on the current cell, Enter commits, Escape restores). A column's editor is a template whose data context is the row's item; the control the user edits binds to the cell through `CellEditorBinding`:

```xml
xmlns:kge="clr-namespace:KeplerGrid.Editing;assembly=KeplerGrid"

<k:Column FieldName="Email" Width="200">
    <k:Column.CellEditor>
        <kge:CellEditor>
            <kge:CellEditor.EditTemplate>
                <DataTemplate>
                    <TextBox Classes="kg-editor" Text="{kge:CellEditorBinding}" />
                </DataTemplate>
            </kge:CellEditor.EditTemplate>
            <kge:CellEditor.ActivationGestures>
                <kge:TextInputActivationGesture />
            </kge:CellEditor.ActivationGestures>
        </kge:CellEditor>
    </k:Column.CellEditor>
</k:Column>
```

## Why another grid?

Avalonia ships a basic `DataGrid` and an excellent `TreeDataGrid` — but nothing that recreates the mature UX of a mature WPF DataGrid: sticky headers, the filter row, multi-column sort with visible sort indexes, hierarchical group-by, per-column filter expressions. KeplerGrid exists to close that gap, with a from-scratch implementation (no third-party code inherited).

## License

[MIT](LICENSE) — free for any use. KeplerGrid is written from scratch; no proprietary code is included.

## Support

If KeplerGrid saves you time, consider leaving a tip — it directly funds development:

[![Ko-fi](https://img.shields.io/badge/Ko--fi-support%20KeplerGrid-ff5f5f)](https://ko-fi.com/YOUR_KOFI_ID)