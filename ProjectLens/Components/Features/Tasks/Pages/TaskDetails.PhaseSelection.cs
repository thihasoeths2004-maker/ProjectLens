using Microsoft.JSInterop;
using Radzen.Blazor;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    private RadzenDropDown<IEnumerable<int>>? phaseSelector;
    private bool focusPhaseSelector;
    private bool ShowPhaseSelectionPrompt => projectId > 0 && !selectedPhases.Any() &&
        !HasPendingEdit && !IsRemovingRow;

    private void OpenPhaseSelection()
    {
        if (HasPendingGridOperation || isLoading || isPageLoading) return;
        showSettingsDrawer = true;
        focusPhaseSelector = true;
    }

    private async Task FocusPhaseSelectorAsync()
    {
        if (!focusPhaseSelector || phaseSelector == null) return;
        focusPhaseSelector = false;
        try
        {
            await phaseSelector.FocusAsync();
            await phaseSelector.OpenPopup();
        }
        catch (JSDisconnectedException) { }
    }
}
