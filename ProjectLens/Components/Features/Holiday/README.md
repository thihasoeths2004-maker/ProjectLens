# Holiday configuration

Route: `/holidays`. Administrators can open **Configuration → Holidays** in the sidebar.

The feature uses `WorkingCalendars` and follows the existing `Pages`, `Components` and `Models` structure. The list includes year/search/working-day filters, date/name/flag sorting and paging. Add/Edit and confirmed Delete use focused, keyboard-accessible dialogs. Holiday-only styling retains the navy banner and cyan/blue accents with opaque frosted surfaces, subtle borders and inset rims. Regular controls, filter menus and export menus use no backdrop blur. Dialogs and notifications retain the shared smoky glass design. Styling adapts to the application theme and honors reduced motion. Wide tables scroll inside their containers.

All configuration operations and the template endpoint require `AdminOnly`. Shared validation trims Unicode text, normalizes dates to midnight and applies name/description limits of 200/1000 characters. Dates are unique by calendar day, including legacy rows with timestamps. Original-value snapshots prevent silent overwrites or deletes after a record changes.

Add/Edit dialogs opt into `pl-glass-dialog--frosted` from the shared confirmation stylesheet. Their smoky grey panels, fields, header and controls use opaque gradients and inset rims, with no panel or backdrop blur and a short opacity entrance. The blue Save action, calendar behavior, validation, focus restoration and theme colors are preserved.

## Excel import

The import content retains the navy introductory banner, teal workbook panel and warm required-sheet card from the previous design, using opaque frosted fills and inset rims. The existing step progress bar remains separate and unchanged.

Download the runtime template at `/downloads/holiday-import-template`. Only the `Holidays` sheet is imported; row 1 must contain `Date`, `Name`, `IsNonWorkingDay`, `Description` in that order. Guidance and the sample New Year row are on separate sheets, so the import sheet starts empty. The database generates Id.

- Date: native Excel date or `yyyy-MM-dd` text; both Excel date systems are supported. Fictitious 1900-02-29 and ambiguous text are rejected.
- IsNonWorkingDay: numeric or text `1` or `0`; blank, Boolean cells and other values are invalid.
- Limits: `.xlsx`, 5 MB compressed, 5,000 nonempty records, 50 MB total expanded package content, 20 MB per part, 500 package parts, 20,000 worksheet rows including blank/style-only rows. XML DTDs are prohibited. Macros, external links, formula/error cells and unsupported nonblank columns are rejected.
- Upload validates every row, retains original worksheet row numbers and shows New/Update/Skipped/Invalid actions. Existing dates default to Skip; explicit Update shows current and incoming values. Duplicate dates invalidate all matching upload rows.
- Any invalid row blocks the whole import. An Excel error report is available. Skipped-only files have nothing to import.
- Import rechecks the reviewed snapshots inside one serializable SQL transaction. Changed data requires a new preview. All inserts/updates roll back together on failure. Missing dates are never deleted.

Calendar changes affect the next working-day calculation. Flag 1 excludes weekdays; flag 0 leaves weekdays working; weekends stay excluded. Existing task dates/man-hours are not rewritten. Overdue remains based on actual versus planned man-hours.

## Verification

The application and test project build successfully. Verification completed:

- 55 Holiday checks: shared validation, dates/flags/Unicode, Excel formats/formulas/limits/templates/error reports, authorization on every operation, and actual component rendering/filter/dialog behavior. Year and Show use searchable Radzen dropdowns; selection callbacks update the grid and retain the All years option.
- 15 SQL checks against a separate GUID-named temporary database: create/update/delete, whole-date duplicates, stale snapshots, mixed import actions, revalidation, failure after inserts with full rollback, and immediate working-day calculation changes. The test database was removed afterward; application data was not changed.
- All 563 existing WBS checks passed.
- Browser verification with isolated test data: create and list refresh, weekend guidance, invalid upload blocking, default skips, explicit update preview, successful import counts, desktop/mobile fit, internal table scrolling, Escape and focus restoration.

Tests are in `tests/ProjectLens.FilterChecks`. Supported flags: `--holiday-checks`, `--holiday-database-checks` (explicit opt-in, requires permission to create/drop a disposable database), `--holiday-browser-preview` (isolated in-memory service on port 7159), and `--holiday-upload-fixtures`. The default run retains the existing WBS suite.
