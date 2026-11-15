using Microsoft.AspNetCore.Components;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Enums;
using ProjectLens.Infrastructure.Services.Copilot;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Services;

namespace ProjectLens.Components.Features.Projects.Components;

public partial class ProjectOverview
{
    [Parameter, EditorRequired] public ProjectResponseDto Project { get; set; } = default!;
    [Parameter] public EventCallback<DashboardProjectSummary?> OnSummaryLoaded { get; set; }
    [Inject] private IDashboardService Dashboard { get; set; } = default!;
    [Inject] private IProjectService Projects { get; set; } = default!;
    [Inject] private IProjectAuthorization Authorization { get; set; } = default!;
    [Inject] private ICurrentUserService CurrentUser { get; set; } = default!;
    [Inject] private TimeProvider Clock { get; set; } = default!;
    [Inject] private ILogger<ProjectOverview> Logger { get; set; } = default!;
    private readonly CancellationTokenSource lifetime = new();
    private DashboardDelivery? delivery;
    private DashboardReviews? reviews;
    private ProjectMemberDto? mine;
    private bool loading, disposed, canTasks, canProgress, planning;
    private int? actorId;
    private string userName = "you";
    private string? error, deliveryError, reviewError, personalError;
    private DateOnly today;
    private bool IsLive => !Project.IsArchived && Project.Status == ProjectStatus.Active && Project.IsActive;
    private ProjectLifecycleView View => Project.IsArchived ? ProjectLifecycleView.Archived : Project.Status switch
    {
        ProjectStatus.OnHold => ProjectLifecycleView.OnHold, ProjectStatus.Completed => ProjectLifecycleView.Completed,
        ProjectStatus.Cancelled => ProjectLifecycleView.Cancelled, _ => ProjectLifecycleView.Active
    };
    protected override Task OnInitializedAsync() => Load();
    private async Task Load()
    {
        if (loading || disposed) return;
        loading = true; error = deliveryError = reviewError = personalError = null;
        delivery = null; reviews = null; mine = null;
        today = ExternalReviewRules.Today(Clock.GetUtcNow());
        try
        {
            await Authorization.EnsureAsync(Project.Id, "projects.view");
            actorId = await CurrentUser.GetUserIdAsync();
            userName = await CurrentUser.GetNameAsync() ?? "you";
            canTasks = await Authorization.CanAsync(Project.Id, "tasks.view");
            canProgress = canTasks && await Authorization.CanAsync(Project.Id, "tasks.progress.view");
            planning = !Project.IsArchived && (Project.Status == ProjectStatus.Inactive || Project.Status == ProjectStatus.Active && !Project.IsActive);
            if (canProgress && !planning)
            {
                try { delivery = await Dashboard.GetDeliveryAsync(new(Project.Id, View: View), lifetime.Token); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { Logger.LogWarning(ex, "Project {ProjectId} delivery overview unavailable", Project.Id); deliveryError = "Delivery signals could not be loaded. Refresh to try again."; }
            }
            if (canProgress && actorId.HasValue)
            {
                try { mine = (await Projects.GetMembersAsync(Project.Id, lifetime.Token)).FirstOrDefault(m => m.StaffId == actorId); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { Logger.LogWarning(ex, "Personal project overview unavailable for {ProjectId}", Project.Id); personalError = "Your assignments could not be loaded. Refresh to try again."; }
            }
            if (!planning && await Authorization.CanAsync(Project.Id, ExternalReviewRules.View))
            {
                try { reviews = await Dashboard.GetReviewsAsync(Project.Id, new(today.Year, today.Month, 1), lifetime.Token, View); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { Logger.LogWarning(ex, "Review overview unavailable for {ProjectId}", Project.Id); reviewError = "Review activity could not be loaded. Refresh to try again."; }
            }
            lifetime.Token.ThrowIfCancellationRequested();
            await OnSummaryLoaded.InvokeAsync(delivery?.Projects.FirstOrDefault(p => p.Id == Project.Id));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (UnauthorizedAccessException) { error = "You no longer have access to this project overview."; }
        catch (Exception ex) { Logger.LogError(ex, "Project overview load failed for {ProjectId}", Project.Id); error = "Project insights could not be loaded. Refresh to try again."; }
        finally { loading = false; if (disposed) lifetime.Dispose(); }
    }
    private string TaskListHref(DashboardTaskFilter filter) => $"/dashboard/tasks?project={Project.Id}&view={View}&filter={filter}&returnProject={Project.Id}";
    private string TaskHref(int? task = null) => $"/task-details?project={Project.Id}&view={(Project.IsArchived ? "Archived" : planning ? "Inactive" : View.ToString())}" + (task.HasValue ? $"&task={task}&focus=Overdue" : "");
    private string MyTasksHref => AtlasTaskLink.Create(Project.Id, new() { AssigneeId = actorId });
    private string MyReviewsHref => AtlasTaskLink.Create(Project.Id, new() { ReviewerId = actorId });
    private string ReviewHref(int? category = null) => $"/external-review?project={Project.Id}&view={View}&from={reviews?.Start:yyyy-MM-dd}&through={reviews?.End:yyyy-MM-dd}" + (category.HasValue ? $"&category={category}" : "");
    private static string Hours(decimal? value) => value?.ToString("0.##") ?? "—";
    private static string Date(DateOnly? value) => value?.ToString("d MMM yyyy") ?? "Not recorded";
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; lifetime.Cancel();
        if (!loading) lifetime.Dispose();
    }
}
