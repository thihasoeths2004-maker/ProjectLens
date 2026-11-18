using ProjectLens.Components.Features.ExternalReview.Models;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

// Reconcile both breakdowns and drill targets against the same filtered facts.
static class ExternalReviewBreakdownChecks
{
    public static void Run(Action<bool, string> check)
    {
        ExternalReviewPhaseOption[] phases = [new(2, "Unit test", 1, true), new(1, "Manufacturing", 0, true), new(3, "Design", 2, false)];
        ExternalReviewCategoryOption[] categories = [
            new(10, 2, "001", "Shared name", "Unit category", 0, true, []),
            new(21, 1, "002", "Second", null, 1, true, []),
            new(20, 1, "001", "Shared name", "Manufacturing category", 0, false, []),
            new(22, 1, "003", "Unused", null, 2, true, [])];
        ExternalReviewDailyCount[] facts = [new(new(2026, 9, 30), 2, 10, 2),
            new(new(2026, 10, 26), 1, 20, 11), new(new(2026, 10, 26), 1, 21, 7), new(new(2026, 10, 27), 2, 10, 6)];
        var periods = ExternalReviewRules.Periods(new(2026, 8, 1), new(2026, 10, 27), ExternalReviewInterval.Monthly, facts);
        var summary = new ExternalReviewSummary(26, 6, 3, ExternalReviewInterval.Monthly, periods, phases, categories);
        var data = new ExternalReviewBreakdownData(summary);
        check(data.Phases.Select(row => row.ReviewPhaseId).SequenceEqual([1, 2, 3]), "Both breakdowns retain the configured phase order, including empty phases");
        var manufacturing = data.Groups[0];
        check(manufacturing.Categories.Select(row => row.CategoryId!.Value).SequenceEqual([20, 21, 22]), "Categories remain within their mother phase in configured order");
        check(data.Groups[1].Categories.Single().CategoryId == 10, "Identical category names and codes in different phases remain separate");
        check(manufacturing.Categories[0] is { IsActive: false, Total: 11 }, "Historical inactive categories remain in the category breakdown");
        check(manufacturing.Categories[2].Counts.SequenceEqual([0, 0, 0]), "Unused categories retain aligned zero values for the optional zero-count view");
        check(data.Groups.All(group => Enumerable.Range(0, periods.Count).All(index =>
            group.Categories.Sum(row => row.Counts[index]) == group.Phase.Counts[index])), "Category period subtotals reconcile to every mother phase");
        check(data.Phases.Sum(row => row.Total) == summary.Total && data.Groups.Sum(group => group.Categories.Sum(row => row.Total)) == summary.Total,
            "Mother and category totals reconcile to the filtered report total");
        check(manufacturing.Categories[0].ToDrill(periods[2]) == new ExternalReviewDrill(new(2026, 10, 1), new(2026, 10, 31), 1, 20),
            "Category count links include both mother and category IDs with the original reporting period");
        check(manufacturing.Phase.ToDrill(periods[2]).CategoryId == null, "Mother count links do not inherit a category selection");
        check(new ExternalReviewBreakdownData(summary, 2).Groups.Single().Categories.Single().Total == 8,
            "A selected mother retains only its own category breakdown");
        check(new ExternalReviewBreakdownData(summary, 99).Groups.Count == 0, "An unavailable phase cannot expose another phase's categories while filters reload");
        var weeklyPeriods = ExternalReviewRules.Periods(new(2026, 10, 1), new(2026, 10, 27), ExternalReviewInterval.Weekly, facts);
        var weekly = new ExternalReviewBreakdownData(summary with { Interval = ExternalReviewInterval.Weekly, Periods = weeklyPeriods, Total = 24 });
        var lastUnit = weekly.Groups[1].Categories.Single();
        check(lastUnit.Counts.Count == weeklyPeriods.Count && lastUnit.Total == 6 && weekly.Phases.Sum(row => row.Total) == 24,
            "Weekly category rows retain all period positions and respect the filtered date range");
        check(lastUnit.ToDrill(weeklyPeriods.Last()) == new ExternalReviewDrill(new(2026, 10, 26), new(2026, 11, 1), 2, 10),
            "Partial week category links retain the existing Monday-Sunday drill contract");
        check(new ExternalReviewBreakdownData(summary with { Periods = [] }).Groups.All(group => group.Phase.Total == 0 && group.Categories.All(row => row.Total == 0)),
            "An empty reporting window produces zero totals without stale category counts");

        var state = new ExternalReviewBreakdownState();
        state.Synchronize(data.Groups, null);
        check(state.IsExpanded(1) && !state.IsExpanded(2), "Only the first mother starts expanded in an all-phase report");
        state.TogglePhase(2); state.ShowZeroCategories = true;
        state.Synchronize(weekly.Groups, null);
        check(state.IsExpanded(1) && state.IsExpanded(2) && state.ShowZeroCategories,
            "Interval reloads preserve expanded phases and the zero-count choice");
        state.ToggleAll(data.Groups);
        check(state.AllExpanded(data.Groups), "Expand all includes empty phase groups");
        state.ToggleAll(data.Groups); state.Synchronize(data.Groups, null);
        check(data.Groups.All(group => !state.IsExpanded(group.Phase.ReviewPhaseId)), "Collapse all remains collapsed after a report reload");
        state.Synchronize(new ExternalReviewBreakdownData(summary, 2).Groups, 2);
        check(state.IsExpanded(2) && !state.IsExpanded(1), "Selecting a mother expands its own categories and removes unavailable expansion keys");
        state.TogglePhase(2); state.Synchronize(new ExternalReviewBreakdownData(summary, 2).Groups, 2);
        check(!state.IsExpanded(2), "Reloading the same selected mother respects an explicit collapse");
    }
}
