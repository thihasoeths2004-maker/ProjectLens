using Microsoft.AspNetCore.Components;
using Radzen;

namespace ProjectLens.Components.Features.ExternalReview.Models;

// Match TaskDetails' action tooltip without changing the application's other tooltip surfaces.
internal static class ExternalReviewActionTooltip
{
    public static void Open(TooltipService service, ElementReference element, string text) => service.Open(element, text,
        new TooltipOptions
        {
            Position = TooltipPosition.Bottom,
            Style = "background-color: #1F2937; color: #ffffff; font-size: 11px;",
            Duration = null
        });
}
