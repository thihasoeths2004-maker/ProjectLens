using System.Globalization;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Constants;

namespace ProjectLens.Components.Features.ExternalReview.Models;

// Project existing report aggregates into aligned native chart series without querying or changing filters.
public sealed class ExternalReviewChartData
{
    public IReadOnlyList<ExternalReviewChartPoint> Totals { get; }
    public IReadOnlyList<ExternalReviewChartSeries> Series { get; }
    public double AxisStep { get; }
    public double AxisMaximum { get; }
    public double CategoryStep { get; }

    public ExternalReviewChartData(ExternalReviewSummary? summary)
    {
        string Label(ExternalReviewPeriod period) => summary?.Interval == ExternalReviewInterval.Weekly
            ? period.Start.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) : period.Label;

        Totals = summary?.Periods.Select(period => new ExternalReviewChartPoint(Label(period), period.Total, period)).ToArray() ?? [];
        Series = summary?.Phases.OrderBy(phase => phase.SortOrder).ThenBy(phase => phase.Id).Select(phase =>
            new ExternalReviewChartSeries(phase.Id, phase.ReportLabel ?? phase.Name, ExternalReviewPhaseColors.Resolve(phase),
                summary.Periods.Select(period => new ExternalReviewChartPoint(Label(period),
                    period.MotherCounts.GetValueOrDefault(phase.Id), period, phase.Id, phase.Name)).ToArray())).ToArray() ?? [];

        var maximum = Totals.Select(point => point.Count).DefaultIfEmpty(0).Max();
        AxisStep = Math.Max(1, Math.Ceiling(maximum / 5d));
        // Total labels need one full tick above the rounded stack height, including an empty window.
        AxisMaximum = (Math.Ceiling(maximum / AxisStep) + 1) * AxisStep;
        CategoryStep = Math.Max(1, Math.Ceiling(Totals.Count / 5d));
    }

    // Share stable phase identity with the category group headings.
    public static string ColorForPhase(int phaseId, ExternalReviewSummary? summary = null) =>
        summary?.Phases.FirstOrDefault(p => p.Id == phaseId) is { } phase
            ? ExternalReviewPhaseColors.Resolve(phase) : ExternalReviewPhaseColors.Resolve(phaseId);
}

public sealed record ExternalReviewChartSeries(int PhaseId, string Name, string Color,
    IReadOnlyList<ExternalReviewChartPoint> Points);

public sealed record ExternalReviewChartPoint(string Label, int Count, ExternalReviewPeriod Period,
    int? PhaseId = null, string? PhaseName = null)
{
    public ExternalReviewDrill ToDrill() => new(Period.Start, Period.End, PhaseId);
}
