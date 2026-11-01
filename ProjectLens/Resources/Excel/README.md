# External Review default workbook template

`ExternalReviewDefault.xlsx` is the reusable, blank server-side workbook template for the External Review export. It is embedded as `ProjectLens.Resources.Excel.ExternalReviewDefault.xlsx`; it is loaded privately by `ExternalReviewExcelExporter`.

## Approved report design

- Keep five visible sheets: **Report information**, **Reviews**, **Standard review phase pivot**, **Category pivot**, **Weekly analysis**.
- Do not include a Summary sheet. Keep Field guide hidden as optional reference.
- Use soft sage title bands, muted text, readable dark body text and light pivot styles.
- **Latest RD:** Reviews uses Excel's **White, Table Style Light 21** (`TableStyleLight21`) with thin, muted vertical separators between every table column. Avoid direct fill overrides that conceal the selected white table style.
- Keep header filters, wrapped descriptions, frozen header rows and the first three frozen columns. Hide pivot/identity helper columns M:Q by default.
- Report information contains only Scope, Review period, Filters, Prepared and Reviews, plus a short pivot-refresh instruction.

## Source table contract

The `ReviewData` Excel table starts at A4. Preserve these exact column names and order:

1. Team
2. Project
3. Review No
4. Review date
5. Standard review phase
6. Project phase
7. Task / program
8. Responsible member
9. Review category — Japanese
10. Review category — English
11. Review
12. Remark
13. Review ID
14. Review count
15. Review month
16. Review week start
17. Task detail ID

One exported row must represent one individual review, including when the register displays grouped rows. Preserve Review No as text, use actual Excel dates, and leave missing optional text blank. Responsible member is the saved review member, not a fresh current-task-assignee lookup.

The blank template contains one **empty insertion row**, A5:Q5, with Review count = 0. This is not a review. The exporter must replace this row, resize the table to the actual exported record range, and preserve the insertion row's formats and vertical separators on all populated rows. Real review rows have Review count = 1. Month is the first day of Review date's month; week start is the Monday of Review date's week. Empty exports must not invent a review or assign a count of 1 to the insertion row.

## Metadata locations

- C5: `{{ProjectScope}}`
- C6: `{{ReviewPeriod}}`
- C7: `{{AppliedFilters}}`
- C8: `{{ExportedAt}}` (display in Asia/Rangoon business time)
- C9: numeric exported review count (initially 0)

Replace the merged-cell anchors, retaining their existing formats. The prepared date, scope, filters and review count are populated for each export; they are not fixed template values.

## Pivots and loading

All three pivots share the `ReviewData` source/cache and sum Review count:

- Standard review phase pivot: rows = Standard review phase; columns = Review month; filters = Team, Project.
- Category pivot: rows = Standard review phase, Review category — Japanese; columns = Review month; filters = Project, Responsible member.
- Weekly analysis: rows = Standard review phase, Review category — Japanese; columns = Review week start; filters = Team, Project. Weeks run Monday–Sunday.

Use `typeof(Program).Assembly.GetManifestResourceStream("ProjectLens.Resources.Excel.ExternalReviewDefault.xlsx")` and load that stream with the installed ClosedXML library. Work on a fresh in-memory workbook per export; never overwrite the embedded default.

After populating and resizing ReviewData, refresh the source cache and explicitly set `RefreshDataOnOpen = true` and `SaveSourceData = true` before saving. Validation found that the installed ClosedXML version can read back RefreshDataOnOpen as false even when the saved Open XML `refreshOnLoad` attribute is true; check the persisted attribute when validating. Pivot results require Excel refresh/rendering, and Excel desktop compatibility should be verified during export implementation.

Export wiring preserves the current user's server-enforced project/team visibility and exports all matching filtered reviews rather than only the visible register page. This template does not introduce new permissions or change any existing UI action.

## Implementation boundaries

- The base layout comes from the approved `ExternalReview_Template.xlsx`, with display terminology corrected consistently, including pivot caches and the hidden guide. The user's Downloads original is not modified.
- `ExternalReviewService.GetExportAsync` applies the existing View/team scope and the same register filters, including an active drill, before projecting a complete unpaged snapshot. It includes inactive project history where viewable. Editing/deleting task ownership does not narrow export viewing scope.
- `ExternalReviewExcelExporter` validates the fixed sheet/column/pivot contract, fills an isolated in-memory copy, refreshes the shared cache, and preserves template presentation. Each real row has Review count = 1; empty exports are rejected. It uses configured standard-phase report labels when available and otherwise the phase name.
- `ExternalReviewRegister.Export.cs` captures applied filters (excluding uncommitted date drafts), blocks duplicate clicks, rechecks each exported project's View access after generation, and downloads through the shared stream helper. Export uses the current results across every page, with a stable review-date/project/Review No/ID order independent of grouping.
- No new export permission, database schema, or data writes are introduced. Cancellation and Excel's worksheet row limit are enforced, with no silent truncation.
- Focused checks cover access revocation, cross-team scope, pagination, filter/drill parity, saved assignees, literal formula-like text, leading-zero Review Nos, Unicode, calendar boundaries, template styles, source cache completeness and Open XML validity.

## Verification (30 October 2026)

- Build passed; 494 service, validation, access and workbook checks passed using a generated disposable LocalDB database.
- Browser downloads from Grouped rows and Individual reviews both contained the same complete 125-row dataset while the individual register displayed only 10 rows on page 1 of 13. A no-match search disabled export.
- Desktop Excel opened the downloaded report without a repair warning and displayed the corrected review headers, source rows and vertical separators. This download opened in Protected View; no security setting was changed.
- A locally generated workbook from the same exporter refreshed all three pivots automatically on open. Monthly totals were December = 1 and January = 2; weekly totals were 28 December 2026 = 2 and 4 January 2027 = 1. Each pivot's grand total was 3. Protected View may defer pivot refresh for downloaded files according to Excel's security policy.
