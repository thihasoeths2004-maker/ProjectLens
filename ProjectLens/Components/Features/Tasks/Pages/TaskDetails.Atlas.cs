using Microsoft.AspNetCore.Components;
using ProjectLens.Infrastructure.Services.Copilot;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    [SupplyParameterFromQuery(Name = "atlas")] public string? AtlasFilter { get; set; }
    private bool HasAtlasFilter => !string.IsNullOrWhiteSpace(AtlasFilter) && DashboardProject == projectId;
    private string? atlasFilterError;
    private async Task<List<WBSGridRowDTO>> ApplyAtlasFilterAsync(WBSGridDataDTO data)
    {
        if (!HasAtlasFilter) return data.Rows;
        atlasFilterError = null;
        try
        {
            var filter = AtlasTaskLink.Parse(AtlasFilter!);
            if (!string.IsNullOrWhiteSpace(filter.ExceptionKind) && !await CheckTaskPermissionAsync(projectId, "tasks.progress.view"))
                throw new UnauthorizedAccessException("Project-progress access is required for this Atlas filter.");
            return AtlasTaskLink.Filter(data, filter, ProjectLens.Shared.Constants.ExternalReviewRules.Today(DateTimeOffset.UtcNow).ToDateTime(TimeOnly.MinValue));
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException)
        {
            atlasFilterError = ex.Message;
            return [];
        }
    }
    private void ClearAtlasFilter()
    {
        if (BlockPendingEdit()) return;
        NavigationManager?.NavigateTo($"/task-details?project={projectId}&view={lifecycleView}", forceLoad: true);
    }
}
