using ProjectLens.Shared.Services;
using Microsoft.AspNetCore.Components;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Components.Features.ExternalReview.Components;
using ProjectLens.Components.Features.ExternalReview.Models;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using Radzen;
using Radzen.Blazor;

namespace ProjectLens.Components.Features.ExternalReview.Pages;

// Coordinate filters and dialogs; all data ownership and write validation remain in the service.
public partial class ExternalReviewRegister : IDisposable
{
    [SupplyParameterFromQuery(Name = "project")] public int? DashboardProject { get; set; }
    [SupplyParameterFromQuery(Name = "from")] public string? DashboardFrom { get; set; }
    [SupplyParameterFromQuery(Name = "through")] public string? DashboardThrough { get; set; }
    [SupplyParameterFromQuery(Name = "category")] public int? DashboardCategory { get; set; }
    private bool dashboardEntryPending;
    [Inject] public IExternalReviewService Service { get; set; } = default!;
    [Inject] public DialogService Dialogs { get; set; } = default!;
    [Inject] public NotificationService Notifications { get; set; } = default!;
    [Inject] public ILogger<ExternalReviewRegister> Logger { get; set; } = default!;
    [Inject] public TimeProvider Clock { get; set; } = default!;
    private ExternalReviewPermissions permissions = ExternalReviewPermissions.None;
    private ExternalReviewLookups lookups = new([], [], [], [], []);
    private IReadOnlyList<ExternalReviewProject> projectOptions = [];
    private IReadOnlyList<ExternalReviewChildOption> childOptions = [];
    private IReadOnlyList<ExternalReviewGroup> groups = [];
    private IReadOnlyList<ExternalReviewRow> rows = [];
    private ExternalReviewSummary? summary;
    private readonly ExternalReviewBreakdownState breakdownState = new();
    private ExternalReviewFilter? activeFilter;
    private ExternalReviewDrill? drill;
    private RadzenDataGrid<ExternalReviewGroup>? groupGrid;
    // Restore sort indicators through Radzen settings, without rebinding live column SortOrder parameters.
    private DataGridSettings groupGridSettings = new()
    {
        CurrentPage = 0, PageSize = 10,
        Columns = [new DataGridColumnSettings { Property = nameof(ExternalReviewGroup.ReviewDate), Visible = true, SortOrder = SortOrder.Descending }]
    };
    private DataGridSettings findingGridSettings = new()
    {
        CurrentPage = 0, PageSize = 10,
        Columns = [new DataGridColumnSettings { Property = nameof(ExternalReviewRow.ReviewDate), Visible = true, SortOrder = SortOrder.Descending }]
    };
    private ExternalReviewFindings? findingPager;
    private static readonly IReadOnlyDictionary<string, object> fromAttributes = new Dictionary<string, object> { ["aria-label"] = "Review date from" };
    private static readonly IReadOnlyDictionary<string, object> throughAttributes = new Dictionary<string, object> { ["aria-label"] = "Review date through" };
    private int projectId, count, selectedTab, generation, pageSkip;
    private int groupPageSize = 10;
    private ExternalReviewGroupSort? groupSort = ExternalReviewGroupSort.ReviewDate;
    private bool groupSortDescending = true;
    private ExternalReviewFindingSort? findingSort = ExternalReviewFindingSort.ReviewDate;
    private bool findingSortDescending = true;
    private bool groupSettingsRestored;
    private int? motherId, childId;
    private ExternalReviewDateFilter dates = default!;
    private bool grouped = true, loading, gridLoading, dialogOpen, dialogBusy, disposed;
    private bool noProjectsInView;
    private bool hasProjectReviews = true;
    private bool showSettingsDrawer = false;
    private string search = "";
    private string? error;
    private string? dateRangeError => dates.Error;
    private bool isWarning;
    private ExternalReviewInterval interval = ExternalReviewInterval.Monthly;
    private CancellationTokenSource? requestCancellation, pageCancellation, searchCancellation;
    private readonly CancellationTokenSource lifetime = new();
    private bool Busy => loading || gridLoading || dialogOpen || exporting;
    private DateOnly Today => ExternalReviewRules.Today(Clock.GetUtcNow());
    private bool CanClearFilters => motherId.HasValue || childId.HasValue || !string.IsNullOrEmpty(search)
        || drill != null || !dates.IsDefault(Today);
    private string AppliedProjectName => projectOptions.FirstOrDefault(p => p.Id == activeFilter?.ProjectId)?.Name ?? "All projects";
    private string AppliedMotherName => lookups.Phases.FirstOrDefault(p => p.Id == activeFilter?.ReviewPhaseId)?.Name ?? "All standard review phases";
    private string? AppliedChildName => lookups.Children.FirstOrDefault(p => p.Id == activeFilter?.ProjectPhaseId)?.Name;

    private string? entryKey;
    private string? entryValidationError;
    [SupplyParameterFromQuery(Name = "view")] public string? DashboardView { get; set; }
    [Inject] private NavigationManager Navigation { get; set; } = default!;
    private ProjectLifecycleView? lifecycle;
    private ExternalReviewScope? reviewScope;
    private bool ReadOnlyView => reviewScope is ExternalReviewScope.History or ExternalReviewScope.Preparation || lifecycle is ProjectLifecycleView.Completed or ProjectLifecycleView.Cancelled or ProjectLifecycleView.Archived;
    private string SelectedView => reviewScope == ExternalReviewScope.Preparation
        ? "Inactive"
        : reviewScope?.ToString() ?? lifecycle?.ToString() ?? "Active";
    private ViewOption? SelectedViewOption => StatusViews.FirstOrDefault(option => option.Value == SelectedView);
    private string SelectedViewName => SelectedViewOption?.Name ?? SelectedView;
    private sealed record ViewOption(string Value, string Name);
    private static readonly ViewOption[] StatusViews =
    [
        new("Active", "Active"),
        new("Inactive", "Inactive"),
        new("OnHold", "On hold"),
        new("Completed", "Completed"),
        new("Cancelled", "Cancelled"),
        new("Archived", "Archived")
    ];
    private void ViewChanged(object? value) => Navigation.NavigateTo(Navigation.GetUriWithQueryParameters(new Dictionary<string, object?> { ["view"] = value?.ToString(), ["project"] = null, ["category"] = null, ["from"] = dates.AppliedFrom.ToString("yyyy-MM-dd"), ["through"] = dates.AppliedThrough.ToString("yyyy-MM-dd") }));
    protected override async Task OnParametersSetAsync()
    {
        var key = $"{DashboardView}|{DashboardProject}|{DashboardFrom}|{DashboardThrough}|{DashboardCategory}";
        if (entryKey == key) return;
        entryKey = key;
        entryValidationError = null;
        noProjectsInView = false;
        ++generation;
        requestCancellation?.Cancel(); pageCancellation?.Cancel();
        searchCancellation?.Cancel(); searchCancellation = null;
        motherId = childId = null; childOptions = []; search = ""; drill = null; selectedTab = pageSkip = 0;
        summary = null; activeFilter = null; groups = []; rows = []; count = 0;
        permissions = ExternalReviewPermissions.None; loading = false;
        projectId = DashboardProject ?? 0;
        dates = new(Today); dashboardEntryPending = false;
        try
        {
            lifecycle = null; reviewScope = null;
            // Existing report links keep their original scope after the combined options leave the selector.
            if (string.Equals(DashboardView, "Inactive", StringComparison.OrdinalIgnoreCase))
                reviewScope = ExternalReviewScope.Preparation;
            else if (Enum.GetNames<ExternalReviewScope>().Any(name => string.Equals(name, DashboardView, StringComparison.OrdinalIgnoreCase)))
                reviewScope = Enum.Parse<ExternalReviewScope>(DashboardView!, true);
            else
                lifecycle = ProjectLifecycleRules.Parse(DashboardView);
        }
        catch (ArgumentException ex) { permissions = ExternalReviewPermissions.None; error = entryValidationError = ex.Message; return; }
        if (DashboardProject.HasValue)
        {
            projectId = DashboardProject.Value;
            if (projectId < 0) { error = entryValidationError = "Choose a valid project."; return; }
            dashboardEntryPending = true;
        }
        if (DashboardFrom != null || DashboardThrough != null)
        {
            if (!DateOnly.TryParseExact(DashboardFrom, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var from) ||
                !DateOnly.TryParseExact(DashboardThrough, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var through))
            { error = entryValidationError = "Choose a valid review date range."; return; }
            dates.From = from.ToDateTime(TimeOnly.MinValue); dates.Through = through.ToDateTime(TimeOnly.MinValue);
            if (dates.Error != null) { error = entryValidationError = dates.Error; return; }
            dates.Apply(); dashboardEntryPending = true;
        }
        await Reload(true);
    }

    // Keep filter selections and pending dates intact while collapsing the drawer.
    private void ToggleSettingsDrawer()
    {
        if (Busy) return;
        CloseActionTooltip();
        showSettingsDrawer = !showSettingsDrawer;
    }

    // Cancel superseded loads so a late response cannot restore another project's data.
    private async Task Reload(bool refreshContext = false, bool applyDates = false)
    {
        if (disposed) return;
        // Refresh/filter actions must not turn an invalid URL into an unscoped service read.
        if (entryValidationError != null) { error = entryValidationError; return; }
        if (noProjectsInView && !refreshContext) return;
        CloseActionTooltip();
        requestCancellation?.Cancel(); pageCancellation?.Cancel();
        PrepareRegisterSettings();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        requestCancellation = cancellation;
        var current = ++generation; loading = true; error = null; isWarning = false; drill = null;
        noProjectsInView = false;
        summary = null; groups = []; rows = []; count = 0; activeFilter = null; hasProjectReviews = true;
        groupGrid = null; findingPager = null;
        groupSettingsRestored = false;
        try
        {
            if (refreshContext)
            {
                var access = await Service.GetAccessAsync(cancellation.Token, lifecycle, reviewScope);
                if (current != generation || disposed) return;
                projectOptions = access.Projects.Count > 0
                    ? new[] { new ExternalReviewProject(0, "All projects", 0) }.Concat(access.Projects).ToArray() : access.Projects;
                if (projectOptions.Count == 0)
                {
                    var emptyGrants = access.IsAdministrator ? await Service.GetPermissionsAsync(0, cancellation.Token) : ExternalReviewPermissions.None;
                    var emptyLookups = access.IsAdministrator ? await Service.GetLookupsAsync(0, cancellation.Token, lifecycle, reviewScope) : new ExternalReviewLookups([], [], [], [], []);
                    if (current != generation || disposed) return;
                    projectId = 0; permissions = emptyGrants; lookups = emptyLookups;
                    childOptions = []; childId = null;
                    noProjectsInView = true;
                    return;
                }
                if ((dashboardEntryPending || (lifecycle.HasValue || reviewScope.HasValue) && projectId != 0) && !projectOptions.Any(p => p.Id == projectId))
                {
                    if ((lifecycle.HasValue || reviewScope.HasValue) && projectId > 0 && (await Service.GetPermissionsAsync(projectId, cancellation.Token)).View)
                        { permissions = ExternalReviewPermissions.None; throw new InvalidOperationException("The selected project is outside this lifecycle view. Choose another project view or project."); }
                    throw new UnauthorizedAccessException("You no longer have access to the selected project.");
                }
                if (!projectOptions.Any(p => p.Id == projectId) || (DashboardProject == null && activeFilter == null && projectId == 0 && lookups.Phases.Count == 0))
                    projectId = access.Projects[0].Id;
            }
            var grants = await Service.GetPermissionsAsync(projectId, cancellation.Token);
            if (current != generation || disposed) return;
            permissions = grants;
            if (!grants.View) { lookups = new([], [], [], [], []); throw new UnauthorizedAccessException("External Review access is no longer available for this project."); }
            if (refreshContext) lookups = await Service.GetLookupsAsync(projectId, cancellation.Token, lifecycle, reviewScope);
            if (current != generation || disposed) return;
            childOptions = lookups.Children.Where(c => c.ReviewPhaseId.HasValue && (!motherId.HasValue || c.ReviewPhaseId == motherId)).ToList();
            if (childId.HasValue && !childOptions.Any(c => c.Id == childId)) childId = null;
            if (applyDates && dateRangeError != null) return;
            var filter = new ExternalReviewFilter(projectId,
                applyDates ? DateOnly.FromDateTime(dates.From!.Value) : dates.AppliedFrom,
                applyDates ? DateOnly.FromDateTime(dates.Through!.Value) : dates.AppliedThrough,
                motherId, childId, search.Trim(), Lifecycle: lifecycle, Scope: reviewScope);
            ExternalReviewRules.ValidateRange(filter.Start, filter.End);
            activeFilter = filter;
            if (dashboardEntryPending)
            {
                if (DashboardCategory is > 0) drill = new(filter.Start, filter.End, CategoryId: DashboardCategory.Value);
                dashboardEntryPending = false;
            }
            var result = await Service.GetSummaryAsync(filter, interval, cancellation.Token);
            if (current != generation || disposed) return;
            if (applyDates) dates.Apply();
            summary = result;
            // Seed the first page explicitly, including grids mounted after asynchronous authorization.
            await ReloadGrid();
        }
        catch (OperationCanceledException) { }
        catch (UnauthorizedAccessException ex) { if (current == generation) { permissions = ExternalReviewPermissions.None; error = ex.Message; } }
        catch (InvalidOperationException ex) { if (current == generation) { error = ex.Message; isWarning = true; } }
        catch (Exception ex) { Logger.LogError(ex, "Could not load external reviews"); if (current == generation) error = "External reviews could not be loaded. Use Refresh to try again."; }
        finally { if (current == generation) loading = false; if (ReferenceEquals(requestCancellation, cancellation)) requestCancellation = null; }
    }

    // Let Radzen own header interaction; retain its single-column sort across reloads and view switches.
    private Task LoadGroups(LoadDataArgs args)
    {
        if (disposed || !grouped || activeFilter == null) return Task.CompletedTask;
        var sort = args.Sorts?.FirstOrDefault();
        groupSort = sort?.Property switch
        {
            nameof(ExternalReviewGroup.ReviewDate) => ExternalReviewGroupSort.ReviewDate,
            nameof(ExternalReviewGroup.ProjectName) => ExternalReviewGroupSort.ProjectName,
            nameof(ExternalReviewGroup.TaskName) => ExternalReviewGroupSort.TaskName,
            nameof(ExternalReviewGroup.ChildPhaseName) => ExternalReviewGroupSort.ChildPhaseName,
            nameof(ExternalReviewGroup.Total) => ExternalReviewGroupSort.Total,
            _ => null
        };
        groupSortDescending = sort?.SortOrder != SortOrder.Ascending;
        return LoadPage(args, true);
    }
    private Task LoadFindings(LoadDataArgs args)
    {
        if (disposed || grouped || activeFilter == null) return Task.CompletedTask;
        var sort = args.Sorts?.FirstOrDefault();
        findingSort = sort?.Property switch
        {
            nameof(ExternalReviewRow.ReviewNo) => ExternalReviewFindingSort.ReviewNo,
            nameof(ExternalReviewRow.ReviewDate) => ExternalReviewFindingSort.ReviewDate,
            nameof(ExternalReviewRow.TaskName) => ExternalReviewFindingSort.TaskName,
            nameof(ExternalReviewRow.ChildPhaseName) => ExternalReviewFindingSort.ChildPhaseName,
            nameof(ExternalReviewRow.CategoryJa) => ExternalReviewFindingSort.CategoryJa,
            nameof(ExternalReviewRow.ReviewPoint) => ExternalReviewFindingSort.ReviewPoint,
            nameof(ExternalReviewRow.Remark) => ExternalReviewFindingSort.Remark,
            _ => null
        };
        findingSortDescending = sort?.SortOrder != SortOrder.Ascending;
        return LoadPage(args, false);
    }

    // Seed a recreated grid from the applied server sort while preserving Radzen's column widths.
    private void PrepareRegisterSettings()
    {
        groupGridSettings = PrepareGridSettings(groupGridSettings, groupSort?.ToString(), groupSortDescending, groupPageSize);
        findingGridSettings = PrepareGridSettings(findingGridSettings, findingSort?.ToString(), findingSortDescending, findingGridSettings.PageSize ?? 10);
    }
    private static DataGridSettings PrepareGridSettings(DataGridSettings settings, string? sortProperty, bool descending, int pageSize)
    {
        var columns = settings.Columns?.ToList() ?? [];
        foreach (var column in columns)
        {
            var selected = sortProperty != null && column.Property == sortProperty;
            column.SortOrder = selected ? (descending ? SortOrder.Descending : SortOrder.Ascending) : null;
            column.SortIndex = selected ? 0 : null;
        }
        return new() { Columns = columns, CurrentPage = 0, PageSize = pageSize };
    }
    // Reload can retain the mounted grid after clearing @ref; Blazor captures @ref only on creation.
    // Recover its live reference on each render, then restore settings once columns have registered.
    private async Task RestoreGroupGridSettings(DataGridRenderEventArgs<ExternalReviewGroup> args)
    {
        var renderedGrid = args.Grid;
        if (!grouped || renderedGrid == null) return;
        groupGrid = renderedGrid;
        var savedColumns = groupGridSettings.Columns;
        if (groupSettingsRestored || savedColumns == null ||
            !savedColumns.All(saved => renderedGrid.ColumnsCollection.Any(column => column.Property == saved.Property))) return;
        groupSettingsRestored = true;
        await renderedGrid.ReloadSettings(true);
    }
    private async Task LoadPage(LoadDataArgs args, bool forGroups)
    {
        if (disposed || activeFilter == null || forGroups != grouped) return;
        CloseActionTooltip();
        pageCancellation?.Cancel();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        pageCancellation = cancellation;
        var current = generation; var filter = activeFilter with { Drill = drill }; gridLoading = true;
        try
        {
            var page = await Service.GetPageAsync(new(filter, forGroups, args.Skip ?? 0, args.Top ?? 10)
            {
                GroupSort = groupSort ?? ExternalReviewGroupSort.ReviewDate,
                GroupSortDescending = groupSort == null || groupSortDescending,
                FindingSort = findingSort ?? ExternalReviewFindingSort.ReviewDate,
                FindingSortDescending = findingSort == null || findingSortDescending
            }, cancellation.Token);
            if (cancellation.IsCancellationRequested || current != generation || forGroups != grouped || disposed) return;
            count = page.Count; groups = page.Groups; rows = page.Rows; pageSkip = args.Skip ?? 0;
            hasProjectReviews = page.HasProjectReviews;
        }
        catch (OperationCanceledException) { }
        // SQL can report a superseded query as SqlException rather than OperationCanceledException.
        catch (Exception) when (cancellation.IsCancellationRequested) { }
        catch (UnauthorizedAccessException ex) { if (current == generation) { groups = []; rows = []; summary = null; permissions = ExternalReviewPermissions.None; error = ex.Message; } }
        catch (Exception ex) { Logger.LogError(ex, "Could not load external review page"); if (current == generation) error = "The register could not be loaded. Use Refresh to try again."; }
        finally { if (ReferenceEquals(pageCancellation, cancellation)) { pageCancellation = null; gridLoading = false; } }
    }

    private async Task ProjectChanged(object? _) { motherId = childId = null; await Reload(true); }
    private async Task MotherChanged(object? _) { childId = null; await Reload(); }
    private Task FiltersChanged(object? _) => Reload();

    private void SelectDatePreset(ExternalReviewDatePreset preset) => dates.Select(preset, Today);
    private Task ApplyDates() => Busy || dateRangeError != null ? Task.CompletedTask : Reload(applyDates: true);

    // Reset local filters in one reload while retaining the chosen project and report view.
    private Task ClearFilters()
    {
        if (Busy) return Task.CompletedTask;
        searchCancellation?.Cancel();
        motherId = childId = null; search = "";
        dates.Reset(Today);
        return Reload(applyDates: true);
    }

    private async Task SearchChanged(ChangeEventArgs args)
    {
        search = args.Value?.ToString() ?? "";
        searchCancellation?.Cancel();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        searchCancellation = cancellation;
        try { await Task.Delay(300, cancellation.Token); await Reload(); }
        catch (OperationCanceledException) { }
        finally { if (ReferenceEquals(searchCancellation, cancellation)) searchCancellation = null; }
    }
    private async Task GroupingChanged(bool value)
    {
        CloseActionTooltip();
        // Prepare only the grid being mounted; a retiring grid must not overwrite the other view's sort.
        if (value) groupGridSettings = PrepareGridSettings(groupGridSettings, groupSort?.ToString(), groupSortDescending, groupPageSize);
        else findingGridSettings = PrepareGridSettings(findingGridSettings, findingSort?.ToString(), findingSortDescending, findingGridSettings.PageSize ?? 10);
        grouped = value; groupGrid = null; findingPager = null; groups = []; rows = []; count = 0;
        groupSettingsRestored = false;
        await ReloadGrid();
    }
    private async Task IntervalChanged(ExternalReviewInterval value) { interval = value; await Reload(); }
    private async Task Drill(ExternalReviewDrill selection) { drill = selection; selectedTab = 0; await ReloadGrid(); }
    private async Task ClearDrill() { drill = null; await ReloadGrid(); }
    // Radzen toggles the current row in Single mode, including collapse on a second click.
    private Task ToggleGroup(ExternalReviewGroup group)
    {
        CloseActionTooltip();
        return groupGrid?.ExpandRow(group) ?? Task.CompletedTask;
    }
    private async Task ReloadGrid()
    {
        // Keep explicit reloads aligned with the current pager's selected page size.
        // Radzen restores each view's sort and columns when filters or the view recreate its grid.
        groupGridSettings.CurrentPage = 0;
        findingGridSettings.CurrentPage = 0;
        await LoadPage(new LoadDataArgs { Skip = 0, Top = grouped ? groupPageSize : findingGridSettings.PageSize ?? 10 }, grouped);
        if (grouped && groupGrid != null) await groupGrid.FirstPage();
        else if (!grouped && findingPager != null) await findingPager.FirstPage();
    }

    // Use the existing Radzen dialog lifecycle and the shared smoky/frosted dialog classes.
    private DialogOptions EditorOptions(string width) => new()
    {
        Width = width, CssClass = "external-review-dialog wbs-frosted pl-smoky-glass pl-glass-dialog pl-glass-dialog--frosted",
        WrapperCssClass = "pl-glass-dialog-wrapper", CloseDialogOnEsc = true, CloseDialogOnOverlayClick = false,
        AutoFocusFirstElement = true, Draggable = false, Resizable = false, CanClose = () => Task.FromResult(!dialogBusy)
    };
    private Task EditFinding(ExternalReviewRow row) => OpenEditor(row);
    private async Task OpenEditor(ExternalReviewRow? row = null)
    {
        if (Busy) return;
        CloseActionTooltip();
        dialogOpen = true;
        try
        {
            var owner = row?.ProjectId ?? projectId;
            var grants = await Service.GetPermissionsAsync(owner);
            if (row == null ? !grants.Add : !grants.Edit) throw new UnauthorizedAccessException("You no longer have permission to save this review.");
            var options = await Service.GetEditorLookupsAsync(owner, row?.Id);
            await Dialogs.OpenAsync<ExternalReviewEditor>(row == null ? "Add external review" : $"Edit review {row.ReviewNo}", new Dictionary<string, object?>
            {
                [nameof(ExternalReviewEditor.ProjectId)] = owner, [nameof(ExternalReviewEditor.ProjectName)] = row?.ProjectName ?? projectOptions.First(p => p.Id == owner).Name,
                [nameof(ExternalReviewEditor.Lookups)] = options, [nameof(ExternalReviewEditor.Original)] = row,
                [nameof(ExternalReviewEditor.InitialMotherId)] = motherId, [nameof(ExternalReviewEditor.Today)] = ExternalReviewRules.Today(Clock.GetUtcNow()),
                [nameof(ExternalReviewEditor.OnSaved)] = EventCallback.Factory.Create<ExternalReviewRow>(this, Saved),
                [nameof(ExternalReviewEditor.BusyChanged)] = EventCallback.Factory.Create<bool>(this, value => dialogBusy = value)
            }, EditorOptions("720px"));
        }
        catch (Exception ex) { ShowFailure(ex, "Could not open the review editor"); }
        finally { dialogOpen = dialogBusy = false; }
    }
    private async Task Saved(ExternalReviewRow row) { Notify(NotificationSeverity.Success, "Review saved", $"Review No {row.ReviewNo} was saved."); await Reload(true); }
    private async Task OpenSetup()
    {
        if (Busy || !permissions.Setup) return;
        CloseActionTooltip();
        dialogOpen = true;
        try
        {
            // Recheck the selected project's grants before opening privileged setup controls.
            permissions = await Service.GetPermissionsAsync(projectId);
            if (!permissions.Setup) throw new UnauthorizedAccessException("Manage External Review setup permission is required for this project.");
            // Only setup delegates X/Escape closing to its unsaved mapping guard.
            Func<Task<bool>> canCloseSetup = () => Task.FromResult(true);
            var options = EditorOptions("860px");
            options.CanClose = () => dialogBusy ? Task.FromResult(false) : canCloseSetup();
            await Dialogs.OpenAsync<ExternalReviewSetup>("External Review setup", new Dictionary<string, object?>
            {
                [nameof(ExternalReviewSetup.ProjectId)] = projectId, [nameof(ExternalReviewSetup.ProjectName)] = projectOptions.FirstOrDefault(p => p.Id == projectId)?.Name ?? "Shared configuration",
                [nameof(ExternalReviewSetup.InitialLookups)] = await Service.GetLookupsAsync(projectId),
                [nameof(ExternalReviewSetup.CanManageCategories)] = permissions.ManageCategories,
                [nameof(ExternalReviewSetup.CanManageMappings)] = permissions.ManageMappings,
                [nameof(ExternalReviewSetup.OnSaved)] = EventCallback.Factory.Create(this, () => Reload(true)),
                [nameof(ExternalReviewSetup.CloseGuardReady)] = EventCallback.Factory.Create<Func<Task<bool>>>(this, guard => canCloseSetup = guard),
                [nameof(ExternalReviewSetup.BusyChanged)] = EventCallback.Factory.Create<bool>(this, value => dialogBusy = value)
            }, options);
        }
        catch (Exception ex) { ShowFailure(ex, "Could not open review setup"); }
        finally { dialogOpen = dialogBusy = false; }
    }
    private async Task DeleteFinding(ExternalReviewRow row)
    {
        if (Busy) return;
        dialogOpen = true;
        try
        {
            if (!(await Service.GetFindingActionsAsync(row.ProjectId, row.Id)).Delete)
                throw new UnauthorizedAccessException("You no longer have permission to delete this review. Refresh the register and try again.");
            var confirmed = await Dialogs.Confirm(builder => builder.AddContent(0, $"Delete Review No {row.ReviewNo} for {row.TaskName} on {row.ReviewDate:yyyy-MM-dd}? Only this review will be removed; summary totals will update."),
                "Delete external review", new ConfirmOptions { OkButtonText = "Delete review", CancelButtonText = "Cancel", Width = "470px", CssClass = "pl-smoky-glass pl-glass-dialog pl-glass-dialog--danger", WrapperCssClass = "pl-glass-dialog-wrapper", CloseDialogOnOverlayClick = false });
            if (confirmed != true) return;
            await Service.DeleteAsync(row.ProjectId, row.Id, row.RowVersion);
            Notify(NotificationSeverity.Success, "Review deleted", $"Review No {row.ReviewNo} was deleted."); await Reload();
        }
        catch (Exception ex) { ShowFailure(ex, "Could not delete the review"); }
        finally { dialogOpen = false; }
    }

    private void ShowFailure(Exception ex, string summaryText)
    {
        if (ex is not (InvalidOperationException or UnauthorizedAccessException)) Logger.LogError(ex, "{Summary}", summaryText);
        Notify(NotificationSeverity.Error, summaryText, ex is InvalidOperationException or UnauthorizedAccessException ? ex.Message : "Refresh and try again.");
    }
    private void Notify(NotificationSeverity severity, string title, string detail) => Notifications.Notify(new NotificationMessage
    { Severity = severity, Summary = title, Detail = detail, Duration = 5000, Style = "--pl-smoky-message: 1" });

    public void Dispose()
    {
        CloseActionTooltip();
        disposed = true; lifetime.Cancel(); requestCancellation?.Cancel(); pageCancellation?.Cancel(); searchCancellation?.Cancel(); lifetime.Dispose();
    }
}
