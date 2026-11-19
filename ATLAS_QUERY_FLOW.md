# Atlas dynamic query flow

Atlas now exposes **two composable work capabilities**, rather than a separate tool for each wording of a question. Domain tools for membership, calendar, review findings and recorded history remain separate because they answer different business questions.

## A question moving through the code

Example: **“Which of my tasks exceeded their estimates? Show the largest overruns first.”**

1. [`GitHubCopilotService.AskCoreAsync`](ProjectLens/Services/GitHubCopilotService.cs) authenticates the application user, reloads their access stamp, and obtains server-verified identity. A changed access stamp clears stale continuation context. GitHub login is the model connection; it does not identify the ProjectLens member.
2. [`AtlasConversationRunner.RunAsync`](ProjectLens/Services/Copilot/AtlasConversationRunner.cs) creates a model session with the shared prompt and authorized read-only tools. The app supplies its existing OAuth connection.
3. [`AtlasPrompts`](ProjectLens/Services/Copilot/AtlasPrompts.cs) explains the business vocabulary. The model chooses a capability and typed options. It does **not** produce SQL.
4. [`AtlasToolRegistry`](ProjectLens/Services/Copilot/AtlasToolRegistry.cs) maps the model's `analyze_work` call to `AtlasWorkQueryService.AnalyzeAsync`. Its execution boundary serializes calls, returns safe errors, and limits a request to 20 calls.
5. [`AtlasWorkQueryService.ResolveAsync`](ProjectLens/Services/Copilot/AtlasWorkQueryService.cs) verifies the application account and current team in the database. `Scope="me"` forces the authenticated assignee. It intersects task/progress permissions and enforces team boundaries. Regular users cannot select another team; administrators retain their authorized cross-team access.
6. [`AnalyzeTaskHoursSqlAsync`](ProjectLens/Services/Copilot/AtlasWorkQueryService.Analysis.cs) groups all matching phases into project/task totals, removes incomplete comparisons, calculates net differences, orders the full result, then pages it. It does not fetch the first task page and assume it contains the largest overrun.
7. The result includes exact counts, missing-data coverage and filtered `SourceUrl` destinations. [`AtlasConversationContext`](ProjectLens.Shared/DTOs/AtlasConversationContext.cs) retains the result's provenance and continuation cursor independently of the shortened chat transcript.
8. Atlas writes a concise answer from those facts. [`AtlasResultLinks`](ProjectLens/Services/Copilot/AtlasResultLinks.cs) gives the model short link references and replaces them with the exact server-generated URLs after the response. The model does not copy long encoded filters. Unknown or guessed destinations become plain labels. [`Atlas.razor`](ProjectLens/Components/Pages/Atlas.razor) resolves presentation and selects sources from the answer's dataset. Analyses stay summaries; a primary task list hydrates the complete retained task page rather than the small model sample.
9. A destination opens WBS, where [`AtlasTaskLink.Match`](ProjectLens/Services/Copilot/AtlasTaskLink.cs) applies the same filter semantics. Permissions are checked again by the destination page. Encoded filters are context, **not authorization**.

The reusable request in step 4 is equivalent to:

```csharp
new AtlasWorkAnalysis
{
    Scope = "me",             // resolved by the server, not guessed from a name
    GroupBy = "task",
    Metric = "overrunHours",
    Descending = true,
    Filter = new AtlasTaskQuery { Skip = 0, Take = 10 }
};
```

An answer such as “Delayed sync: 1 planned hour, 101 actual hours, 100 hours over plan” must come from the returned recorded totals. It cannot infer why the work exceeded its estimate.

## What “dynamic query” means here

The model composes **supported business options**, not arbitrary database expressions:

| Option | Supported values or meaning |
|---|---|
| Capability | `query_tasks` for records; `analyze_work` for complete aggregates |
| Scope | `me`, `my_reviews`, `team`, `accessible`, `projects` |
| Projects | Optional authorized project references; required for `projects` scope |
| Grouping | Task, project, member, status, phase |
| Metric | Task count, open count, completed count, overdue count, planned hours, actual hours, net overrun hours |
| Conditions | Assignee, reviewer, phase/task name, phase or rolled-up task status, inclusive saved dates, typed custom field, existing WBS exception rules |
| Ordering/page | Controlled sort fields, direction, offset and size; aggregate before paging |

For example:

```csharp
// Different wording, same capability: team members with the most unfinished work.
new AtlasWorkAnalysis
{
    Scope = "team",
    GroupBy = "member",
    Metric = "openTaskCount"
};

// A filtered task list combines several independent conditions.
new AtlasWorkRequest
{
    Scope = "me",
    Filter = new AtlasTaskQuery
    {
        OpenOnly = true,
        Start = "2026-11-15", End = "2026-11-22",
        DateField = "plannedEnd", SortBy = "plannedEnd"
    }
};
```

There is no new route for each sentence. A new business capability still requires implementation: available capacity, timesheets, unrecorded delay causes or future outcomes cannot be obtained by inventing a filter.

## Calculations and safeguards

- Task completion/status reuse existing WBS calculations. Schedule elapsed is a different measure.
- `Status` filters a phase. `TaskStatus` applies the rolled-up status over matching phases. `OpenOnly` means Not started, In progress or On hold.
- Whole-task delivery exceptions are assessed before personal/phase/date filtering. Personal hours include only that member's matching assignments.
- Net overrun is total actual minus total planned across matching phases. Every matched phase needs nonnegative recorded values for a reliable comparison. Missing values are not zero; a recorded zero is valid.
- Group summaries use all matches before pagination. Minimal phase projections have a 50,000-record read guard that asks the user to narrow project scope instead of returning partial totals. Task-hour rankings use a SQL aggregation plan before paging.
- Queries are read-only. This change adds no database migration, schema change or write transaction.
- Source selection follows the final search/analysis dataset. Project discovery links cannot replace its filtered task links.
- A per-answer link registry resolves short references from authorized results. The final URL comes from server code rather than model-generated encoded query text.
- Older saved query checkpoints are translated by `AtlasContinuation` to the new request shape while preserving filters, cursor and access stamp. They still undergo fresh authorization.
- Standard application logs capture answer duration and failures.
- Older internal methods remain compatibility adapters/readers; the model-facing registry no longer exposes the overlapping task/summary/ranking tools.
