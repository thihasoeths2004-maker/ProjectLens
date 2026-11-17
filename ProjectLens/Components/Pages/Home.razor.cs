using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Radzen;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Services;

namespace ProjectLens.Components.Pages;

public partial class Home : IDisposable
{
    [Inject] public IDashboardService Service { get; set; } = default!;
    [Inject] public TimeProvider Clock { get; set; } = default!;
    [Inject] public ILogger<Home> Logger { get; set; } = default!;
    [Inject] public NavigationManager Navigation { get; set; } = default!;
    [Inject] public PersistentComponentState ApplicationState { get; set; } = default!;
    [Inject] public ICurrentUserService CurrentUser { get; set; } = default!;
    [Inject] public TooltipService TooltipService { get; set; } = default!;
    private ElementReference refreshTooltip, activeProjectsTooltip, completedTasksTooltip,
        overdueTasksTooltip, effortOverrunsTooltip, completionTooltip;
    private void ShowDashboardTooltip(ElementReference element, string text) =>
        TooltipService.Open(element, text, new TooltipOptions
        {
            Position = TooltipPosition.Bottom,
            Style = "background-color: #1F2937; color: #ffffff; font-size: 11px;",
            Duration = null
        });
    private void CloseDashboardTooltip() => TooltipService.Close();
    [SupplyParameterFromQuery(Name = "view")] public string? InitialView { get; set; }
    private ProjectLifecycleView view;
    private sealed record ViewOption(ProjectLifecycleView Value, string Label);
    private static readonly ViewOption[] ViewOptions =
    [
        new(ProjectLifecycleView.Active, "Active projects"),
        new(ProjectLifecycleView.OnHold, "On hold projects"),
        new(ProjectLifecycleView.Completed, "History · Completed projects"),
        new(ProjectLifecycleView.Cancelled, "History · Cancelled projects"),
        new(ProjectLifecycleView.Archived, "History · Archived projects")
    ];
    private bool IsLive => view == ProjectLifecycleView.Active;
    private string ViewLabel => view switch { ProjectLifecycleView.OnHold => "On hold projects", ProjectLifecycleView.Completed => "Completed projects", ProjectLifecycleView.Cancelled => "Cancelled projects", ProjectLifecycleView.Archived => "Archived projects", _ => "Active projects" };
    private IEnumerable<DashboardProjectOption> ViewProjects => (access?.Projects ?? []).Where(p => ProjectLifecycleRules.Includes(view, p.Status, p.Archived));
    private int PausedCount => access?.OnHoldCount ?? 0;
    private async Task ViewChanged(ProjectLifecycleView selectedView)
    {
        if (ControlsUnavailable || view == selectedView) return;
        view = selectedView;
        projectId = projectPage = 0;
        upcoming = false;
        SaveFilters();
        await LoadScope(preserveData: false);
    }
    [SupplyParameterFromQuery(Name = "project")] public int? InitialProject { get; set; }
    [SupplyParameterFromQuery(Name = "month")] public string? InitialMonth { get; set; }
    [SupplyParameterFromQuery(Name = "upcoming")] public bool? InitialUpcoming { get; set; }
    private bool initialized;
    private DashboardAccess? access;
    private DashboardDelivery? delivery;
    private DashboardReviews? reviews;
    private int projectId, projectPage, scopeGeneration, deliveryGeneration, reviewGeneration;
    private int? actorId;
    private bool loading = true, checkingAccess, reviewLoading, deliveryLoading, refreshing, upcoming, disposed;
    private string? error, deliveryError, reviewError;
    private DateOnly month;
    private CancellationTokenSource? accessCancellation, deliveryCancellation, reviewCancellation;
    private PersistingComponentStateSubscription? persistenceSubscription;
    private DeliveryUpdate deliveryUpdate;
    private bool IsBusy => loading || refreshing || deliveryLoading || reviewLoading;
    private bool ControlsUnavailable => !RendererInfo.IsInteractive || checkingAccess;
    private bool ProjectsLoading => deliveryLoading && deliveryUpdate == DeliveryUpdate.Projects;
    private bool AttentionLoading => deliveryLoading && deliveryUpdate == DeliveryUpdate.Attention;
    private const string InitialStateKey = "ProjectLens.Dashboard.Initial.v3";
    private const int LimitedProjectPageSize = 6;
    private enum DeliveryUpdate { All, Projects, Attention }
    private sealed record InitialState(int ActorId, DateOnly Day, int ProjectId, DateOnly Month, bool Upcoming,
        DateTimeOffset CreatedAt, DashboardAccess Access, DashboardDelivery? Delivery, DashboardReviews? Reviews,
        string? DeliveryError, string? ReviewError, ProjectLifecycleView View = ProjectLifecycleView.Active);
    private DateOnly Today => ExternalReviewRules.Today(Clock.GetUtcNow());
    private IEnumerable<DashboardProjectOption> Scope => ViewProjects.Where(p => projectId == 0 || p.Id == projectId);
    private sealed record ProjectFilterOption(int Id, string Name);
    private IEnumerable<ProjectFilterOption> ProjectOptions =>
        new[] { new ProjectFilterOption(0, "All " + ViewLabel.ToLowerInvariant()) }
            .Concat(projectId != 0 && !ViewProjects.Any(p => p.Id == projectId)
                ? [new ProjectFilterOption(projectId, "Selected project unavailable")] : [])
            .Concat(ViewProjects.Select(p => new ProjectFilterOption(p.Id, p.Name)));
    private bool HasProgress => Scope.Any(p => p.Progress);
    private bool HasReviews => Scope.Any(p => p.Reviews);
    private bool HasFilters => !IsLive || projectId != 0 || upcoming || month != new DateOnly(Today.Year, Today.Month, 1);
    private int Peak => Math.Max(5, (int)Math.Ceiling((reviews?.Periods.Select(p => p.Count).DefaultIfEmpty().Max() ?? 0) / 5d) * 5);
    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    private static string Ratio(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);
    private static string Date(DateTime? value) => value?.ToString("d MMM", CultureInfo.InvariantCulture) ?? "Not assessed";
    private string Updated(DateTimeOffset value) => value.ToOffset(TimeSpan.FromHours(6.5)).ToString("d MMM, HH:mm", CultureInfo.InvariantCulture) + " MMT";
    private string TaskHref(DashboardTaskFilter filter, int? project = null) => $"/dashboard/tasks?project={project ?? projectId}&filter={filter}&view={view}&month={month:yyyy-MM-dd}&upcoming={upcoming.ToString().ToLowerInvariant()}";
    private static string WbsHref(int project, int? task = null) => $"/task-details?project={project}" + (task.HasValue ? $"&task={task}" : "");
    private string ReviewHref(int? category = null, DashboardReviewPeriod? period = null) => "/external-review?project=" + projectId + "&view=" + view +
        $"&from={(period?.Start ?? reviews?.Start ?? month):yyyy-MM-dd}&through={(period?.End ?? reviews?.End ?? Today):yyyy-MM-dd}" +
        (category.HasValue ? $"&category={category.Value}" : "");
    protected override async Task OnParametersSetAsync()
    {
        ProjectLifecycleView requestedView;
        try { requestedView = ProjectLifecycleRules.Parse(InitialView); }
        catch (ArgumentException ex) { error = ex.Message; loading = false; delivery = null; reviews = null; return; }
        var requestedMonth = new DateOnly(Today.Year, Today.Month, 1);
        if (DateOnly.TryParseExact(InitialMonth, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var selectedMonth)) requestedMonth = selectedMonth;
        if (initialized && view == requestedView && projectId == (InitialProject ?? 0) && upcoming == (InitialUpcoming == true) && month == requestedMonth) return;
        var firstLoad = !initialized;
        initialized = true; view = requestedView; month = requestedMonth; projectId = InitialProject ?? 0; upcoming = InitialUpcoming == true; projectPage = 0;
        InitialState? initial = null;
        if (firstLoad)
        {
            actorId = await CurrentUser.GetUserIdAsync();
            ApplicationState.TryTakeFromJson(InitialStateKey, out initial);
        }
        await LoadScope(preserveData: false, initial);
        if (!disposed && persistenceSubscription == null)
            persistenceSubscription = ApplicationState.RegisterOnPersisting(PersistInitialState, RenderMode.InteractiveServer);
    }
    private void SaveFilters() => Navigation.NavigateTo(Navigation.GetUriWithQueryParameters(new Dictionary<string, object?>
        { ["view"] = view.ToString(), ["project"] = projectId == 0 ? null : projectId, ["month"] = month.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["upcoming"] = upcoming ? true : null }), replace: true);

    private Task Reload()
    {
        CloseDashboardTooltip();
        return LoadScope(preserveData: true);
    }

    private async Task LoadScope(bool preserveData, InitialState? initial = null)
    {
        accessCancellation?.Cancel(); deliveryCancellation?.Cancel(); reviewCancellation?.Cancel();
        var current = ++scopeGeneration; ++deliveryGeneration; ++reviewGeneration;
        using var cts = new CancellationTokenSource(); accessCancellation = cts;
        var keepCurrent = preserveData && access != null && error == null;
        error = deliveryError = reviewError = null;
        var restoring = MatchesInitialState(initial);
        if (restoring)
        {
            // This protected, same-user snapshot is already visible in the prerendered page.
            // Retain it through hydration while controls stay disabled for the live access check.
            access = initial!.Access;
            RestoreSummaries(initial);
        }
        refreshing = keepCurrent || restoring;
        checkingAccess = true;
        loading = !refreshing; deliveryLoading = reviewLoading = false;
        if (!refreshing) { delivery = null; reviews = null; }
        try
        {
            var fresh = await Service.GetAccessAsync(cts.Token, view, projectId);
            if (disposed || current != scopeGeneration) return;
            // Revalidate grants even during hydration. Only the expensive summaries are reused.
            if (!SameAccess(access, fresh)) { delivery = null; reviews = null; deliveryError = reviewError = null; }
            access = fresh;
            if (projectId != 0 && !Scope.Any()) throw new UnauthorizedAccessException(fresh.SelectedProjectOutsideView ? "The selected project moved out of this lifecycle view. Choose another view or clear filters." : "Access to the selected project changed. Clear filters to see your available projects.");
            if (!HasProgress)
                projectPage = Math.Min(projectPage, Math.Max(0, Scope.Count() - 1) / LimitedProjectPageSize);
            loading = checkingAccess = false;
            if (CanRestore(initial, fresh))
            {
                RestoreSummaries(initial!);
                return;
            }
            if (!HasProgress) delivery = null;
            if (!HasReviews) reviews = null;
            deliveryLoading = HasProgress; reviewLoading = HasReviews;
            await InvokeAsync(StateHasChanged);
            // Every service operation creates its own DbContext through IDbContextFactory.
            // Each completion renders independently; a slow review query never holds delivery back.
            await Task.WhenAll(LoadDelivery(DeliveryUpdate.All, cts.Token), LoadReviewsCore(clearData: false, cts.Token));
        }
        catch (OperationCanceledException) { }
        catch (UnauthorizedAccessException ex) { if (current == scopeGeneration) { error = ex.Message; delivery = null; reviews = null; } }
        catch (Exception ex) { Logger.LogError(ex, "Dashboard access load failed"); if (current == scopeGeneration) { error = "The dashboard could not be loaded. Refresh to try again."; delivery = null; reviews = null; access = null; } }
        finally
        {
            if (current == scopeGeneration) { loading = checkingAccess = refreshing = false; if (error != null) deliveryLoading = reviewLoading = false; }
            if (ReferenceEquals(accessCancellation, cts)) accessCancellation = null;
        }
    }

    private static bool SameAccess(DashboardAccess? previous, DashboardAccess fresh) =>
        previous != null && previous.OnHoldCount == fresh.OnHoldCount && previous.Projects.SequenceEqual(fresh.Projects);

    private bool MatchesInitialState(InitialState? state) => state != null &&
        actorId > 0 && state.ActorId == actorId && state.Day == Today && state.ProjectId == projectId &&
        state.Month == month && state.Upcoming == upcoming && state.View == view &&
        Clock.GetUtcNow() - state.CreatedAt >= TimeSpan.Zero && Clock.GetUtcNow() - state.CreatedAt <= TimeSpan.FromMinutes(2);

    private bool CanRestore(InitialState? state, DashboardAccess fresh) => MatchesInitialState(state) && SameAccess(state!.Access, fresh);

    private void RestoreSummaries(InitialState state)
    {
        delivery = state.Delivery; reviews = state.Reviews;
        deliveryError = state.DeliveryError; reviewError = state.ReviewError;
    }

    private Task PersistInitialState()
    {
        if (!disposed && !IsBusy && error == null && actorId is > 0 && access != null)
            ApplicationState.PersistAsJson(InitialStateKey, new InitialState(actorId.Value, Today, projectId, month, upcoming,
                Clock.GetUtcNow(), access, delivery, reviews, deliveryError, reviewError, view));
        return Task.CompletedTask;
    }

    private Task LoadReviews() => LoadReviewsCore(clearData: true);

    private async Task LoadReviewsCore(bool clearData, CancellationToken scopeToken = default)
    {
        reviewCancellation?.Cancel();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(scopeToken); reviewCancellation = cts;
        var current = ++reviewGeneration; var scope = scopeGeneration;
        reviewLoading = HasReviews; reviewError = null;
        if (clearData || !HasReviews) reviews = null;
        bool Current() => !disposed && current == reviewGeneration && scope == scopeGeneration;
        try { if (!HasReviews) return; var result = await Service.GetReviewsAsync(projectId, month, cts.Token, view); if (Current()) reviews = result; }
        catch (OperationCanceledException) { }
        catch (UnauthorizedAccessException) { if (Current()) { reviews = null; reviewError = "External-review access is no longer available. Refresh to recheck permissions."; } }
        catch (Exception ex) { Logger.LogError(ex, "Dashboard review load failed"); if (Current()) { reviews = null; reviewError = "Review summaries could not be loaded. Retry this section."; } }
        finally { if (Current()) { reviewLoading = false; await InvokeAsync(StateHasChanged); } if (ReferenceEquals(reviewCancellation, cts)) reviewCancellation = null; }
    }

    private async Task LoadDelivery(DeliveryUpdate update, CancellationToken scopeToken = default)
    {
        deliveryCancellation?.Cancel();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(scopeToken); deliveryCancellation = cts;
        var current = ++deliveryGeneration; var scope = scopeGeneration;
        deliveryLoading = HasProgress; deliveryUpdate = update; deliveryError = null;
        if (!HasProgress) delivery = null;
        bool Current() => !disposed && current == deliveryGeneration && scope == scopeGeneration;
        try
        {
            if (!HasProgress) return;
            var result = await Service.GetDeliveryAsync(new(projectId, projectPage, upcoming, view), cts.Token);
            if (Current()) delivery = result;
        }
        catch (OperationCanceledException) { }
        catch (ArgumentException ex) { if (Current()) { delivery = null; deliveryError = ex.Message; } }
        catch (UnauthorizedAccessException) { if (Current()) { delivery = null; deliveryError = "Task-progress access is no longer available. Refresh to recheck permissions."; } }
        catch (Exception ex) { Logger.LogError(ex, "Dashboard delivery refresh failed"); if (Current()) { delivery = null; deliveryError = "Delivery summaries could not be loaded. Refresh to try again."; } }
        finally { if (Current()) { deliveryLoading = false; await InvokeAsync(StateHasChanged); } if (ReferenceEquals(deliveryCancellation, cts)) deliveryCancellation = null; }
    }
    private async Task ProjectChanged(int id) { projectId = id; projectPage = 0; SaveFilters(); await LoadScope(preserveData: false); }
    private async Task MonthChanged(string value) { if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return; month = date; SaveFilters(); await LoadReviews(); }
    private async Task AttentionChanged(bool next) { upcoming = next; SaveFilters(); await LoadDelivery(DeliveryUpdate.Attention); }
    private async Task ProjectPageChanged(int page) { projectPage = page; await LoadDelivery(DeliveryUpdate.Projects); }
    private async Task ClearFilters() { view = ProjectLifecycleView.Active; projectId = projectPage = 0; upcoming = false; month = new(Today.Year, Today.Month, 1); SaveFilters(); await LoadScope(preserveData: false); }
    public void Dispose()
    {
        CloseDashboardTooltip();
        disposed = true; ++scopeGeneration; ++deliveryGeneration; ++reviewGeneration;
        accessCancellation?.Cancel(); deliveryCancellation?.Cancel(); reviewCancellation?.Cancel();
        persistenceSubscription?.Dispose();
    }
}
