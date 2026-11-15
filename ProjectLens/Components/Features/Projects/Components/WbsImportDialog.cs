using Microsoft.AspNetCore.Components;
using ProjectLens.Application.Interfaces.Services;
using Radzen;

namespace ProjectLens.Components.Features.Projects.Components;

public static class WbsImportDialog
{
    public static async Task OpenAsync(DialogService dialogs, IGitHubCopilotService copilot, NavigationManager navigation)
    {
        if (string.IsNullOrWhiteSpace(await copilot.GetConnectedGitHubLoginAsync()))
        {
            var openAtlas = await dialogs.Confirm(
                "Excel import uses Atlas to interpret your workbooks. Connect your GitHub Copilot account on the Atlas welcome page first, then return here to import your files.",
                "Connect Copilot to import Excel",
                new ConfirmOptions
                {
                    OkButtonText = "Open Atlas", CancelButtonText = "Not now", Width = "480px",
                    CssClass = "pl-smoky-glass pl-glass-dialog pl-glass-dialog--frosted",
                    WrapperCssClass = "pl-glass-dialog-wrapper", CloseDialogOnOverlayClick = false
                });
            if (openAtlas == true) navigation.NavigateTo("/atlas", forceLoad: true);
            return;
        }

        await dialogs.OpenAsync<WbsImportWizard>("Import WBS workbooks", null, new DialogOptions
        {
            Width = "1000px", ShowTitle = false, ShowClose = false, CloseDialogOnEsc = false,
            CloseDialogOnOverlayClick = false, WrapperCssClass = "pl-glass-dialog-wrapper",
            CssClass = "holiday-modal pl-smoky-glass pl-glass-dialog pl-glass-dialog--frosted wi-import-dialog",
            ContentCssClass = "p-4 overflow-x-hidden"
        });
    }
}
