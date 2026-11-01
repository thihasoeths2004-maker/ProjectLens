using ProjectLens.Components.Features.ExternalReview.Models;
using Radzen;
using Radzen.Blazor;

namespace ProjectLens.Components.Features.ExternalReview.Components;

// Keep native total-label layout while preventing the invisible carrier from intercepting phase clicks or tooltips.
public sealed class ExternalReviewTotalSeries : RadzenLineSeries<ExternalReviewChartPoint>
{
    public override (object, Point) DataAt(double x, double y) => (null!, new Point());
}
