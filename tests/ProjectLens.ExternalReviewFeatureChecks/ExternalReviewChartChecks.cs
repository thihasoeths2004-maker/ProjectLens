using ProjectLens.Components.Features.ExternalReview.Models;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

// Verify phase composition, stable identity and drill targets without touching the application database.
static class ExternalReviewChartChecks
{
    public static void Run(Action<bool, string> check)
    {
        ExternalReviewPhaseOption[] phases = [new(1, "Manufacturing", 0, true), new(2, "Unit test", 1, true), new(3, "Design", 2, false)];
        ExternalReviewDailyCount[] facts = [new(new(2026, 9, 30), 2, 10, 2), new(new(2026, 10, 26), 1, 20, 18), new(new(2026, 10, 27), 2, 10, 6)];
        var periods = ExternalReviewRules.Periods(new(2026, 8, 1), new(2026, 10, 27), ExternalReviewInterval.Monthly, facts);
        var summary = new ExternalReviewSummary(26, 6, 3, ExternalReviewInterval.Monthly, periods, phases, []);
        var chart = new ExternalReviewChartData(summary);
        check(chart.Totals.Select(p => p.Count).SequenceEqual([0, 2, 24]), "Chart totals retain empty and partial months");
        check(chart.Series.All(s => s.Points.Select(p => p.Label).SequenceEqual(chart.Totals.Select(p => p.Label))), "Every phase shares the same period positions");
        check(Enumerable.Range(0, periods.Count).All(i => chart.Series.Sum(s => s.Points[i].Count) == chart.Totals[i].Count), "Stacked phase counts equal each period total");
        check(chart.Series.Single(s => s.PhaseId == 3).Points.All(p => p.Count == 0), "Missing phase counts become zero without shifting the other series");
        var unit = chart.Series.Single(s => s.PhaseId == 2);
        var selected = unit.Points[2].ToDrill();
        check(selected == new ExternalReviewDrill(new(2026, 10, 1), new(2026, 10, 31), 2), "Segment drill-down carries the selected mother and complete reporting period");
        var filtered = new ExternalReviewChartData(summary with { Total = 8,
            Phases = [phases[1] with { Name = "Renamed", SortOrder = 99 }],
            Periods = periods.Select(p => p with { Total = p.MotherCounts.GetValueOrDefault(2),
                MotherCounts = new Dictionary<int, int> { [2] = p.MotherCounts.GetValueOrDefault(2) } }).ToArray() });
        check(filtered.Series.Single().Color == unit.Color, "Filtering, renaming and reordering do not change a phase color");
        check(filtered.Series.Single().Points.Select(p => p.Count).SequenceEqual([0, 2, 6]), "Single-phase charts use that phase's counts");
        check(chart.Series.Select(s => s.Color).Distinct().Count() == 3, "Default mother phases have distinct colors");
        check(chart.AxisMaximum == 30 && chart.AxisStep == 5, "Axis headroom is based on the complete stack height");
        var weeklyPeriods = ExternalReviewRules.Periods(new(2026, 10, 1), new(2026, 10, 27), ExternalReviewInterval.Weekly, facts);
        var weekly = new ExternalReviewChartData(summary with { Interval = ExternalReviewInterval.Weekly, Periods = weeklyPeriods });
        check(weekly.Series.All(s => s.Points.Count == weeklyPeriods.Count) && weekly.Totals.Sum(p => p.Count) == 24, "Weekly stacks retain all buckets and the filtered finding total");
        check(weekly.Series[1].Points.Last().ToDrill() == new ExternalReviewDrill(new(2026, 10, 26), new(2026, 11, 1), 2), "Partial boundary weeks preserve Monday-Sunday drill dates");
        var empty = new ExternalReviewChartData(null);
        check(empty.Series.Count == 0 && empty.Totals.Count == 0 && empty.AxisMaximum == 1, "An empty report has a valid zero-based axis and no stale series");
        var zero = new ExternalReviewChartData(summary with { Periods = periods.Select(p => p with { Total = 0, MotherCounts = new Dictionary<int, int>() }).ToArray() });
        check(zero.AxisMaximum == 1 && zero.Series.All(s => s.Points.All(p => p.Count == 0)), "All-zero periods remain aligned with visible zero totals");
    }
}
