# Xceed WPF DataGrid — Capability Bucket List

Inventory of the user-facing capabilities of WPF Datagrid control — the feature checklist for recreating this control in Avalonia.
Source of this datagrid is in the folder READONLYFORREFERENCE.

DO NOT copy paste source code from this folder into the new keplergrid! Just analyze what's in READONLYFORREFERENCE and rebuild it optimized.


Items marked ★ are the ones which are highest priority for the Avalonia MVP.

---

## 1. Data sources & data layer

- [ ] ★ `DataGridCollectionView` / `DataGridCollectionViewSource` over any `IEnumerable` / `DataTable` / `DataView` — richer than a plain `CollectionView` (per-field descriptors, distinct values, criteria, stats)
- [ ] ★ Column auto-creation from the items source (`AutoCreateColumns`), with explicit `Columns` overrides
- [ ] ★ Per-field model: `DataGridItemProperty` (`ValuePath`, `XPath` for XML, `DataType`, `IsReadOnly`, converter culture/parameter)
- [ ] Unbound/calculated columns: `DataGridUnboundItemProperty` with `QueryValue` / `CommittingValue` events
- [ ] Full `IEditableCollectionView` lifecycle with cancelable events and a **manual mode that works without `IEditableObject`** on the data object:
      `CreatingNewItem → InitializingNewItem → CommittingNewItem (report Index/NewCount) → NewItemCommitted`; `BeginningEdit → CommittingEdit → EditCommitted`; `RemovingItem → ItemRemoved` (all cancelable, `Handled` mode for disconnected/remote sources)
- [ ] Batched refresh: all source changes coalesce into single refreshes (`DeferRefresh`)
- [ ] Data-level virtualization, event flavor: `DataGridVirtualizingCollectionView` — `QueryItemCount` / `QueryItems` / `QueryGroups` / `QueryAutoFilterDistinctValues` (+ abort events), async answers via `AsyncQueryInfo.EndQuery`
- [ ] Data-level virtualization, queryable flavor: `DataGridVirtualizingQueryableCollectionView` — LINQ `IQueryable` translated (filter/sort/group/paging) with implicit stable sort on keys
- [ ] Virtualization knobs: `PageSize` (200), `MaxRealizedItemCount` (1000), `PreemptivePageQueryRatio` (0.25 — prefetch next page), `CommitMode` (commit on page evicted vs. on edit committed)
- [ ] Connection-state surface: `ConnectionState` (Idle/Loading/Committing/Error) + `ConnectionError` + loading/error glyphs in the view

## 2. Columns

- [ ] ★ Pixel / star / fixed widths, `MinWidth`/`MaxWidth`, read-only `ActualWidth`, `HasFixedWidth`
- [ ] ★ `Visible` / `VisiblePosition` / `IsFirstVisible` / `IsLastVisible`
- [ ] ★ Title, title template, tooltip (`Description`), `ShowInColumnChooser`
- [ ] ★ `CellContentTemplate(Selector)`, `CellContentStringFormat`, horizontal/vertical cell alignment, `TextTrimming`, `TextWrapping`
- [ ] ★ Per-column gates: `AllowSort`, `AllowGroup`, `AllowAutoFilter`, `AllowAdvancedFilter`
- [ ] ★ `ForeignKeyConfiguration` — lookup list (`ItemsSource`, `ValuePath`, `DisplayMemberPath`) so the **display value** is shown everywhere: read cells, group headers, filter editors, distinct-values list, scroll tips; default ComboBox editor; auto-config from data relations
- [ ] `DraggableStatus` (`Draggable` / `FirstUndraggable` / `LastUndraggable` — pins edge columns)
- [ ] `CellSpanningDirection` (None / Row / Column / Both) + conflict resolution mode *(skipped for now — vertical category spans are the real value but not yet needed; the enum + the `Column.CellSpanningDirection` hook stay as the seed)*
- [ ] Merged headers (`MergedHeaders` — multi-column super headers) and `MergedColumn` (several real columns under one editable "super column" with its own editor tree) *(skipped by decision — header-band grouping only, no cell-level functionality in the reference; revisit if multi-level headers are ever needed)*
- [ ] `UnboundColumn` (display-only, never editable)
- [ ] `DefaultFilterCriterionType` per column (local addition: seeded from the app's `[FilterOperator]` attribute — controls what a bare value typed in the filter row means)

## 3. Views & layout

- [ ] ★ **TableView** — classic grid: horizontal/vertical grid lines (brush + thickness), alternating rows, row-selector pane, column stretch modes (`None`/`First`/`Last`/`All` + min width), row resize
- [ ] ★ **TableflowView** (TableView subclass) — *sticky/frozen* headers, footers, group headers/footers and parent rows while scrolling; animated column reordering; row fade-in; animated scrolling; flattened group rendering; `ContainerHeight` row height; deferrable loading
- [x] **CardView / CompactCardView** — record-per-card layout over the same walk, cells, selection and editing as the table (`grid.CardView`: Off / Card / CompactCard): title (item string or `CardTitleTemplate`) + one field (label + pooled cell) per visible column, flowing and wrapping into viewport-sized bands; `CardWidth`, `CardFieldHeight`, `CardTitleHeight`, `CardLabelWidth`, `HideEmptyCells` (`CardHideEmptyCells` — fields drop, uniform height stays), compact per-item resize grips; group/insertion/detail rows take full-width bands; table-only surfaces hide over cards *(deferred: variable card heights, per-card content templates, separator pen, decorative palettes, filter/insertion/stat cards)*
- [ ] **TreeGridflowView** — flattened hierarchical (tree) layout with multi-context cell spanning
- [ ] ★ Header/footer zones per view: `FixedHeaders` / `FixedFooters` (pinned, don't scroll) and `Headers` / `Footers` (scrolling) — arbitrary content rows can be stacked there (group-by area, filter row, column manager, stat rows…)
- [ ] Fixed columns: `FixedColumnCount` pins left-most columns outside horizontal scroll; draggable **fixed-column splitter** moves columns across the boundary; drop marks while dragging
- [ ] Column virtualization modes: `None` / `Recycling` / `Virtualizing` (per-column cell realization)
- [ ] ★ Themes: view+theme keyed default styles — Aero, Classic, Luna×3, Royale, Windows7, Windows8, **Zune**, `GenericPrintTheme`, plus `DictionaryTheme` (bring-your-own ResourceDictionary)
- [ ] Scroll tips: row-content preview popup next to the vertical scrollbar while dragging it (`ShowScrollTip`, content template/selector, FK-aware)
- [ ] `ItemContainerStyle(Selector)` for rows; `CellErrorStyle` for invalid cells

## 4. Rows

- [ ] ★ Row types composed into headers/footers/data: `DataRow`, `ColumnManagerRow` (headers), `GroupByControl`/`HierarchicalGroupByControl`, `FilterRow`, `InsertionRow`, `StatRow`, `GroupHeaderControl`, `MergedColumnManagerRow`, flexible template rows
- [ ] ★ Column-manager row user actions: click = sort, drag = reorder, drag to group-by area, drag across fixed splitter, filter toggle button, right-click = column chooser
- [ ] Row resize: `AllowRowResize` + drag thumb on the row selector
- [ ] Row state visuals: current row, selected, edited, dirty, validation-error, insertion, editing-row glyph, current-item glyph (all templatable per view)
- [ ] Alternating row styling (per-theme trigger on item index)

## 5. Sorting ★

- [ ] ★ Click a column header to cycle sort direction (default cycle Ascending → Descending → None, per-column `SortDirectionCycle`)
- [ ] ★ Multi-column sort: `MaxSortLevels` (−1 = unlimited; app uses 16), sort direction **and sort index** shown in the header (sort glyph + order number)
- [ ] ★ Local behavior deviation: every header click is **additive** (joins the multi-sort) instead of resetting the sort — recreate this, not stock behavior
- [ ] Cancelable `SortDirectionChanging` event; handler can override the next direction (set it back to current = cancel)
- [ ] Per-column/per-field sort comparers; group sort comparers
- [ ] Programmatic API: `SetSortDirection` / `SetSortIndex`, internal commands mirroring the UI

## 6. Grouping ★

- [x] ★ Drag a column header into the group-by area to add a group level; placeholder text when empty
- [x] ★ Reorder group levels by dragging chips onto each other; remove a level by dragging the chip out of the area
- [x] ★ **Hierarchical group-by** (the group-by area as a tree): the root row serves the view's levels; one indented, titled row per visible detail configuration serves that relation's `DetailConfiguration.GroupDescriptions`, which every nested grid adopts as its own collection — chips drag within a row (reorder), onto another row (cross-context move), out of the area (remove), click sorts the field; header drops accept on the root row only
- [ ] ★ Unlimited levels (`MaxGroupLevels` = −1 in app)
- [ ] ★ Expand/collapse groups: toggle in group header, commands (`ExpandGroup`/`CollapseGroup`/`ToggleGroupExpansion`), `InitiallyExpanded` default per group config, cancelable `GroupExpanding`/`GroupCollapsing` events
- [ ] ★ Group headers/footers fully customizable: `GroupConfiguration` (headers/footers templates, selectors per field name or per level), group value templates + string format, `DefaultGroupHeadersFootersType` (plain header / stat header / stat header with label / none)
- [ ] Click a group chip to sort by that column; click group header body to select all its rows (3-state `GroupSelectionState`, `SelectionBehavior`)
- [ ] Group navigation button: popup listing sibling groups to jump to
- [ ] Group level indicator pane (nested indentation markers), connection-line staircase visuals
- [ ] Group counts / stats inline in group headers (`StatGroupHeaderControl`)
- [ ] Virtual grouping: groups supplied on demand (`QueryGroups`) for virtualized sources

## 7. Filtering — three interactive surfaces ★

### 7a. Filter row
- [ ] ★ A dedicated row (placed in fixed headers) with a per-column filter editor
- [ ] ★ Debounced auto-apply: `ApplyFilterDelay` (700 ms; 0 = immediate; negative = on focus loss only)
- [ ] ★ Mini expression syntax per cell: `>`, `<`, `>=`, `<=`, `=`, `<>`, `Contains`, `StartsWith`, `EndsWith`, combined with `AND`/`OR`/`NOT` and correct precedence
- [ ] ★ Bare value → criterion via per-column default operator (local addition: driven by `[FilterOperator]` attribute on the bound property; default: `Contains` for strings, `EqualTo` otherwise)
- [ ] ★ Clear-filter button per cell (visibility Auto/Always/Never) + row-wide clear command
- [ ] ★ Foreign-key aware: typing a display value filters on the real key value
- [ ] Custom filter editor template per column (`FilterEditorTemplate`)

### 7b. Auto-filter dropdown
- [ ] Toggle button in each column header opens a popup with the **distinct-values checklist** (nulls as explicit "null" item)
- [ ] Checked values = auto-filter values (two-way sync), Select-all / Clear-all buttons, custom item templates/styles
- [ ] `AutoFilterMode`: `None` / `And` / `Or` — how checked values combine and how they combine with an advanced criterion
- [ ] Distinct-value supply: computed automatically, or via `QueryAutoFilterDistinctValues` for virtualized sources; `MaxDistinctValues`, custom comparers, `DistinctValuesConstraint` (`All` / `Filtered` / `FilteredWithAllFilters`), `DistinctValuesUpdateMode` (Manual/Auto)

### 7c. Advanced filter editor
- [ ] Advanced-filter entry opens a tool window with a **nested expression tree editor** (AND/OR nodes)
- [ ] Data-type-aware operator palette (null test always; comparisons for comparables; string ops for text; equal/different for FK columns)
- [ ] Operand value editors reuse the column's cell editors (e.g. FK combo, date picker)
- [ ] Per-property programmatic `FilterCriterion` objects (`EqualTo`, `DifferentThan`, comparisons, string ops, `And`/`Or`/`Not` composites); `FilterParser` for text; `AdvancedFilterMode` (`None`/`WithAutoFilter`/`Always`); top-level `FilterCriteriaMode` And/Or
- [ ] Criteria that can't be displayed are shown as a "not displayable" placeholder instead of being lost

## 8. Editing ★

- [ ] ★ `EditTriggers` flags: `BeginEditCommand` (F2), `ClickOnCurrentCell`, `SingleClick`, `CellIsCurrent`, `ActivationGesture`, `RowIsCurrent`
- [ ] ★ Type-to-edit: typing a printable char in the current cell enters edit mode and replays the keystroke into the editor (`TextInputActivationGesture`)
- [ ] ★ Per-editor activation key gestures: Space toggles CheckBox editors, F4/Alt+Down/Space open ComboBox editors, Alt+Down opens DatePicker
- [ ] ★ Default editors by data type: TextBox, numeric box (invalid state flagged), CheckBox, DatePicker, enum ComboBox, foreign-key ComboBox — `Nullable<>` unwrapping, TypeConverter fallback
- [ ] ★ Custom editors: per-column `CellEditor` (EditTemplate + activation gestures) bound via `CellEditorBinding` markup extension; `CellEditorSelector` per column/app; viewer↔editor template swap
- [ ] ★ `CellEditorDisplayConditions`: editors always visible (Excel-like) or on mouse-over row/cell / row-is-current / cell-is-current
- [ ] ★ Commit timing: `UpdateSourceTrigger` — `RowEndingEdit` (default) / `CellEndingEdit` / `CellContentChanged` (keystroke-level push)
- [ ] ★ Enter commits (row-level validation first), Escape cancels (restores pre-edit values); commit failure keeps the editor open
- [ ] ★ Read-only layering: cell → row → column → data item; `OverrideReadOnlyForInsertion`; two-way-binding check
- [ ] **Insertion row**: permanent "new item" row; `InsertionMode.Default` or `Continuous` (rapid multi-row entry: Tab cycles, auto-commits when wrapping past the first editable cell, jumps back to first editable column); `InitializingInsertionRow` event seeds defaults; empty commit is silently discarded
- [ ] Item create/delete interception: cancelable `CreatingNewItem`/`CommittingNewItem`/`RemovingItem` on the collection view; grid-level `DeletingSelectedItems` confirmation hook
- [ ] Delete errors recoverable per item: `DeletingSelectedItemError` with **Abort / Retry / Skip** action
- [ ] `AsyncDataRetrievalTimeout` for slow sources

## 9. Validation

- [ ] ★ Cell validation rules: `CellValidationRule` (value-based), `CellEditorValidationRule` (editor UI based), `EventCellValidationRule` (no-code `Validating` event), passthrough wrapper for WPF `ValidationRule`s, source-type-converter rule; rules attach at cell **and** column level
- [ ] ★ `IDataErrorInfo` errors from the data object surfaced on cells
- [ ] ★ **Restrictive vs. non-restrictive** errors: rule errors block row commit; data-object (IDataErrorInfo) errors only style the cell
- [ ] Cascade validation: editing one cell re-validates dependent/unbound cells
- [ ] Error presentation: style swap via inherited `CellErrorStyle` (no WPF `ErrorTemplate`), theme fallback visuals; `HasValidationError`, `IsValidationErrorRestrictive`, `ValidationError` on cell and row
- [ ] `ValidationErrorChanging` intercept event per cell/row

## 10. Selection ★

- [ ] ★ `SelectionUnit`: `Row` or `Cell`
- [ ] ★ `SelectionMode`: `Single` / `Extended` (WPF enum)
- [ ] Click, Shift+click (range), Ctrl+click (additive), Ctrl+A (SelectAll, spans details), Space toggles the focused row/cell
- [ ] Rubber-band drag selection with edge auto-scroll; row-selector click selects the row
- [ ] ★ Selection API: `SelectedItems` (mutable IList, two-way bindable via `SelectedItemsSource`), `SelectedItem`, `SelectedIndex`, `SelectedItemRanges` (index ranges), `SelectedCellRanges` (item × column ranges), `GlobalSelectedItems` across master + details
- [ ] ★ Events: cancelable `SelectionChanging`, `SelectionChanged` (with per-context add/remove info), `AfterSelectionChanged`
- [ ] `SynchronizeSelectionWithCurrent`, `PreserveExtendedSelection`, `PreserveSelectionWhenEnteringEdit`, `HideSelection` (visuals off when unfocused)
- [ ] 3-state group selection (unchecked/partial/checked) via group headers
- [ ] Selection ranges auto-shift on source insert/remove

## 11. Navigation & currency ★

- [ ] ★ Current item + current column tracking: `CurrentItem`, `CurrentColumn`, `CurrentColumnFieldName`; cancelable `CurrentChanging` / `CurrentChanged`
- [ ] ★ `NavigationBehavior`: `None` / `RowOnly` / `CellOnly` / `RowOrCell` (app uses `RowOnly` + `SynchronizeCurrent` + `SynchronizeSelectionWithCurrent`)
- [ ] Arrow keys move focus cell-to-cell; Tab cycles editable columns while editing / in the filter row; PageUp/PageDown scroll pages
- [ ] `AutoScrollCurrentItem` trigger flags: scroll the current item into view on current/sort/group/focus/items-source/view/theme changes
- [ ] `BringItemIntoView(item)` programmatic; `DeferInitialLayoutPass`
- [ ] Currency synced with the underlying CollectionView (incl. walking into detail contexts)

## 12. Search (built-in find)

- [ ] Ctrl+F opens the built-in search box (`OpenSearch`), Esc closes; bindable `SearchText`, `AllowSearch` gate
- [ ] Incremental search-as-you-type (250 ms debounce); F3 next match / Shift+F3 previous
- [ ] Case-insensitive "contains" over display text; matched rows/cells highlighted (visual states), current match tracked
- [ ] Collapsed groups containing matches are auto-expanded (and restored)
- [ ] Search moves currency to the match (does not change selection); work sliced into ≤100 ms chunks so the UI stays responsive

## 13. Master-detail (nested grids)

- [ ] ★ Nested child grids per relation — descriptions: `DataRelation` (DataSet), Entity (EF), Enumerable, ListSource, Property; auto-created (`AutoCreateDetailConfigurations`) or declared
- [ ] ★ Expand/collapse details per row: detail toggle indicator, `AllowDetailToggle`, commands + cancelable `DetailsExpanding/Collapsing` events
- [ ] `DetailConfiguration`: own columns, headers/footers, item container style, sort/group limits, stats, **nested details** (recursive); chosen per relation via `DetailConfigurationSelector` or `DefaultDetailConfiguration`
- [ ] Column width/position synchronization between master and detail grids *(flatten mode maps detail cells onto the master columns by field name; full width/position synchronization of the nested mode: deferred)*
- [x] Flattened tree rendering (`MasterDetailLayoutMode.Flatten`) instead of nested grids — inline child rows, cells at the mapped master columns' positions (unmapped strips stay empty), relation-sorted with the master's sort as the stateless secondary, keyboard currency walks onto child rows (view-space currency snaps to the owning master; selection stays master-space)
- [ ] Lazy child loading hooks (EF `QueryDetails` event) for on-demand detail fetch

## 14. UI virtualization & performance

- [ ] Row container recycling (custom generator + recycling pools)
- [ ] Column virtualization with fixed-region sub-panel virtualization
- [ ] Sticky containers (frozen headers/group headers) without realization cost
- [ ] `ItemScrollingBehavior`: `Deferred` (refresh scroll info at idle) vs `Immediate`
- [ ] Animated scrolling with cancelable animations; auto-scroll during drag operations
- [ ] Locally disabled: UI Automation peers (were too slow with the app's data volumes) — a caution flag for Avalonia accessibility work

## 15. Stats & aggregates

- [ ] 14 built-in stat functions: Count, Sum, Minimum, Maximum, Average, Median, Mode, StandardDeviation (sample/population), Variance (sample/population), RootMeanSquare, GeometricMean, HarmonicMean, Covariance, CorrelationCoefficient
- [ ] Cumulative (incrementally updated) vs. recompute function classes; custom via subclassing
- [ ] Stats attach per collection view and per detail description → **per group level** aggregation
- [ ] UI: `StatRow` (grid footers/headers), `StatCell` per column, inline stats in group headers; auto-create cells option
- [ ] `StatCellConfiguration`: export field name, string format + culture, label, label placement (left/right/previous/following cell)
- [ ] Stats editor window (add/remove stat functions at runtime, opened from context menu)
- [ ] Excel export of stats as **real formulas**

## 16. Clipboard & export

- [ ] ★ Ctrl+C copies the selection simultaneously in CSV, Unicode text, tab-CSV and HTML formats (replaceable exporter per format)
- [ ] Drag selected content out of the grid onto other apps (same multi-format data object)
- [x] File/stream exporters: `CsvExporter` (separator/text-qualifier/newline; strings always qualified, UTF-8 with BOM for files) and `ExcelExporter` (SpreadsheetML 2003: single worksheet, typed cells, multiline CDATA, freeze panes over the header row and `FixedColumnCount`, group-header rows, `ExportStatFunctionsAsFormulas` — default true — with R1C1-relative ranges over the exported rows and per-parameter column offsets); `ExportToCsv`/`ExportToExcel` stream + file overloads on the grid
- [x] Export options: include column headers / use field names, detail depth, repeat parent data, culture, date/numeric/floating-point formats, CSV separator/text-qualifier/newline; per-column `Exportable` gate; stat rows (root + `StatFunctionDepth` group levels) *(stats in details: deferred — detail relations have no stat configuration yet; raw-key FK export, OOXML, async/progress: deferred)*
- [ ] Per-column export customization via `ExportColumn` / `ExportContext` *(v1: `ExportColumn` model records + `Column.Exportable`; custom serialization by subclassing the exporter)*
- [x] ★ Print + print preview: `ShowPrintPreview` (navigation, zoom, one/two-page, orientation, Save PDF) and `PrintToPdf` over the public `KeplerGridPaginator` (pure pagination: fixed columns repeated per horizontal slice, column headers repeated per page, rows never split, horizontal/vertical page order, exact page count, page ranges with document numbering); page header/footer bands carry the title and "Page N of M" *(hardware printing stays app-side — Avalonia ships no print stack; vector PDF: deferred)*
- [x] ★ XPS export (`ExportToXps`) with page size, imageable area, page range (via `PrintSettings`), compression + progress callback (`XpsExportOptions`) — vector `XpsPageWriter`: FixedPage markup with paths/glyphs, fonts embedded as obfuscated OpenType parts with per-page Required Resource relationships; preview gained Save XPS

## 17. Printing & print preview

- [ ] ★ `Print(...)` with printer dialog, optional progress window (cancelable progress events), page-range option, PrintTicket
- [ ] ★ Built-in print preview: full window or popup, `DocumentViewer` UI (zoom, actual size, page width, whole page, two pages), paper size + orientation selection
- [ ] Page headers/footers templates (content sees current page number, first/last page flags)
- [ ] Page print order: horizontal-across vs. vertical-down
- [ ] PrintTableView: fixed-column count spanning across pages, grid-line brushes, alternating rows
- [ ] `DataGridPaginator` public `DocumentPaginator` for custom printing pipelines

## 18. Settings persistence

- [ ] ★ `SaveUserSettings` / `LoadUserSettings` with a `SettingsRepository` (host app provides storage; the grid provides the XML object graph), keyed per grid via `SettingsKey`
- [ ] What gets saved/restored (flag-selectable, default all): column widths (+unit type), positions, visibility, titles, string formats; merged columns; fixed-column counts; **sorting (incl. sort level)**; **grouping**; headers/footers layout (incl. where the filter row sits); **filter criteria + auto-filter values**; stat cells/functions/formats; card widths; cell spanning config

## 19. Drag & drop

- [ ] ★ Column reorder by dragging headers — plain or animated (Tableflow: slide + rollback animations), drop-mark adorner with near/far orientation
- [x] ★ Drag header onto group-by area (hierarchical) to group
- [ ] Drag column across the fixed-column splitter to fix/unfix it
- [ ] `DragBehavior`: `DragDrop` (content leaves the grid) vs `Select` (drag = rubber-band selection)
- [ ] Auto-scroll near edges during any drag (interval + threshold configurable)

## 20. Commands, gestures & keyboard

| Command | Default gesture |
|---|---|
| `BeginEdit` | F2 |
| `EndEdit` | Enter |
| `CancelEdit` | Escape |
| `Refresh` | F5 |
| `ApplyFilter` | Enter (filter cell) |
| `OpenSearch` / `CloseSearch` / `ToggleSearch` | Ctrl+F / Esc |
| `Next` / `Previous` (SearchControl) | F3 / Shift+F3 |
| `ExpandGroup` / `CollapseGroup` / `ToggleGroupExpansion` | (buttons) |
| `ExpandDetails` / `CollapseDetails` / `ToggleDetailExpansion` | (buttons) |
| `ClearFilter` | (button/command) |
| `SelectAllAutoFilterValues` / `ClearAutoFilterValues` | (buttons) |
| `SetAdvancedFilter` / `ClearAdvancedFilter` | (advanced filter UI) |
| `OpenStatsEditor` / `OpenHeadersFootersEditor` | (context menu) |
| Column chooser: `ShowColumn`, `HideColumn`, `MoveColumnUp/Down`, `ApplyChanges`, `CancelChanges` | (window) |
| WPF standard: `SelectAll` (Ctrl+A), `Copy` (Ctrl+C), `Delete` (Del, gated by `IsDeleteCommandEnabled`) | |

## 21. Usage snapshot (priority input for the MVP)

**Base grid** (`DGMain.xaml`, subclassed by all 21 grid views): TableflowView + Zune theme, `ReadOnly`, single-row selection, `RowOnly` navigation, `SynchronizeCurrent` + `SynchronizeSelectionWithCurrent`, `MaxSortLevels=16`, unlimited groups, `ItemScrollingBehavior=Immediate`, `ContainerHeight=22`, sort index shown, animations disabled. Fixed headers stack = HierarchicalGroupByControl → FilterRow (custom clear-filter glyph) → ColumnManagerRow.

**Heavy API use** (from app code): `FilterCriterion` (90×), `SortDescriptions` (63×), `GroupDescriptions` (46×), `BeginEdit`/`EndEdit`/`CancelEdit`, `AutoFilterValues` (19×), detail/group expand-collapse, `Print` (7×), `MoveColumnBefore/After` (9×), `BringItemIntoView`, `AddToSelection`/`RemoveFromSelection`, `SelectedCellRanges`/`SelectedItemRanges`, `SaveUserSettings`/`LoadUserSettings`, `ExportToXps`.

**XAML-level features in use**: ~66 custom `CellEditor`s (with `CellEditorBinding`), `TextInputActivationGesture` (11×), `InsertionRow`, `RowSelector`, `GroupHeaderControl`, custom `DataRow` overlay brushes (local addition).

**Suggested tiers:**
- **Tier 1 (MVP)**: table view + recycling virtualization; columns (widths/visibility/reorder/resize/fixed); sorting (multi-column, additive click, sort index); filter row + auto-filter dropdown; grouping incl. hierarchical drag area; row selection + currency; read-only; FK display values; Zune-equivalent styling.
- **Tier 2**: editing pipeline (triggers, editors, validation, insertion row); advanced filter editor; search; stats rows; settings persistence; column chooser; context menus; clipboard copy.
- **Tier 3**: master-detail nested grids; data virtualization; card views; print/preview/XPS/CSV/Excel export; merged columns/headers; spanned cells.

## 22. Local deviations of this vendored copy (recreate the *local* behavior, not stock v7)

- Header click sort is always **additive** (stock: plain click resets the sort, Shift+click adds).
- Extra `SortingLevel` column property (sort order number, styled in the Zune theme, persisted in settings).
- `Column.DefaultFilterCriterionType` (filter row default operator from the app's `[FilterOperator]` attribute).
- Column-resize drag logic rewritten (works correctly next to the fixed-column splitter; extra left resize thumb).
- Extra `DataRow` brushes: `OverlayBackground`, `Overlay2Background`, `TagBorderBrush`.
- UI Automation peers disabled (performance); a few `Debug.WriteLine` diagnostics left in `Row.EndEditCore`.
- `ValidationMode` API is a no-op in this port; `GroupStyles` throw `NotSupportedException`.
