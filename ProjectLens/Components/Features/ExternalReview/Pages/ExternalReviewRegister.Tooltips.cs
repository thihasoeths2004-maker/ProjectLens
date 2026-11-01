using Microsoft.AspNetCore.Components;
using ProjectLens.Components.Features.ExternalReview.Models;
using Radzen;

namespace ProjectLens.Components.Features.ExternalReview.Pages;

public partial class ExternalReviewRegister
{
    [Inject] private TooltipService ActionTooltips { get; set; } = default!;
    private void ShowActionTooltip(ElementReference element, string text)
    {
        if (!Busy) ExternalReviewActionTooltip.Open(ActionTooltips, element, text);
    }
    private void CloseActionTooltip() => ActionTooltips.Close();
}
