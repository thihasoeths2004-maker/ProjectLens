using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.JSInterop;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Components.Features.Tasks.Components;
using ProjectLens.Domain.Entities;
using ProjectLens.Domain.Enums;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using Radzen;
using Radzen.Blazor;
using System.Globalization;
using System.Net.NetworkInformation;

namespace ProjectLens.Components.Features.Tasks.Pages
{
    public partial class TaskDetails
        : IAsyncDisposable
    {
        [Inject]
        protected IJSRuntime? JSRuntime { get; set; }

        [Inject]
        protected NavigationManager? NavigationManager { get; set; }

        [Inject]
        protected DialogService? DialogService { get; set; }

        [Inject]
        protected TooltipService? TooltipService { get; set; }

        [Inject]
        protected ContextMenuService? ContextMenuService { get; set; }

        [Inject]
        protected NotificationService? NotificationService { get; set; }

        /*  [Inject]
          protected NorthwindService NorthwindService { get; set; }*/

        [Inject]
        protected IWBSService IWBSService { get; set; }


        // Radzen's initial LoadData request requires Data to be null until loaded.
        List<WBSGridRowDTO>? allWBSTasks;
        List<WBSPhaseDTO> allWBSPhases = new List<WBSPhaseDTO>();
        List<ProjectResponseDto> allProjects = new List<ProjectResponseDto>();
        IEnumerable<int> selectedPhases = Array.Empty<int>();
        int selectedProject = 1;

        RadzenDataGrid<WBSGridRowDTO> wbsGrid;

        DotNetObjectReference<TaskDetails> dotNetRef;

        protected string search = "";

        int projectId = 1;
        int teamId = 1;
        int countMain = 0;
        int count = 0;
        private bool isLoading = false;
        private bool isPageLoading = true;
        private bool showSettingsDrawer = true;
        bool isVisibleDefaultColumn = true;
        int currentSkip = 0;
        protected List<string> selectedColumns { get; set; } = new List<string>();
        private bool isExportInProgress = false;
        // Custom per-dynamic-column filters. Key format: "{Property}_{phaseIndex}" (e.g. "TaskName_0").
        private readonly Dictionary<string, string> columnFilters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Cached prebuilt columns per phase to ensure a single source of truth used by the UI render
        private List<(GridColumn Column, int PhaseIndex)> cachedPhaseColumns = new List<(GridColumn Column, int PhaseIndex)>();



        private void ToggleSettingsDrawer()
        {
            CloseActionTooltip();
            showSettingsDrawer = !showSettingsDrawer;
        }

        protected override async Task OnInitializedAsync()
        {
            // Load projects 
            isPageLoading = true;
            try
            {
                await LoadProjectData();
                await LoadPhaseData();

                await base.OnInitializedAsync();
            }
            catch (Exception ex)
            {
                allWBSPhases.Clear();
                progressNeedsRefresh = true;
                NotificationService?.Notify(NotificationSeverity.Error, "Error loading WBS phases!", ex.Message, 4000);
            }
            finally
            {
                isPageLoading = false;
            }

        }



        // Build columns from phase definitions, independently of populated task rows.
        private void BuildPhaseColumns()
        {
            cachedPhaseColumns.Clear();
            if (allWBSPhases == null || allWBSPhases.Count == 0)
                return;

            for (int phaseIndex = 0; phaseIndex < allWBSPhases.Count; phaseIndex++)
            {
                // Clone base default-mode columns
                var defaultColumns = WBSDefaults.WBSColumns
                    .Where(c => c.Visible && c.Col_Mode == GridColumnMode.Default)
                    .Select(c => c.Clone())
                    .ToList();

                WBSDefaults.AddCustomColumns(allWBSPhases[phaseIndex].CustomColumns, defaultColumns);

                foreach (var col in defaultColumns.Where(c => c.Visible))
                {
                    cachedPhaseColumns.Add((col, phaseIndex));
                }
            }
        }

        /// <summary>
        /// Loads WBS phases for the current projectId and applies default phase selection.
        /// </summary>
        protected async Task LoadPhaseData()
        {
            // Get total distinct task count for the project (for accurate paging UI)
            countMain = await IWBSService.GetDistinctTaskCountByProjectAsync(projectId);

            allWBSPhases = await IWBSService.GetWBSPhasesByProjectIDAsync(projectId) ?? new List<WBSPhaseDTO>();
            if (allWBSPhases.Count > 0)
            {
                PhaseSetting(new[] { allWBSPhases[0].PhaseId });
            }
            else
            {
                PhaseSetting(Array.Empty<int>());
            }
            BuildPhaseColumns();
        }

        /// <summary>
        /// Loads active projects for the configured team and sets the selected project.
        /// </summary>
        protected async Task LoadProjectData()
        {
            allProjects = await IWBSService.GetActiveProjectsByTeamAsync(teamId) ?? new List<ProjectResponseDto>();
            if (allProjects.Count > 0)
            {
                selectedProject = allProjects.Select(p => p.Id).Where(p => p == projectId).FirstOrDefault();
                projectId = selectedProject;
            }
            else
            {
                selectedProject = 0;
                projectId = 0;
            }
        }

        /// <summary>
        /// Loads WBS task data for the current projectId, applying filtering, sorting, and paging
        /// </summary> 
        protected async Task LoadData(LoadDataArgs args)
        {
            if (isLoading || HasPendingEdit || (IsRemovingRow && !isReloadingAfterRemoval)) return;

            isLoading = true;
            InvalidateFilteredExport();

            try
            {
                // Use the metadata and phase order that produced these rows.
                var gridProjectId = projectId;
                var gridData = await IWBSService.GetWBSGridDataAsync(gridProjectId);
                if (gridProjectId != projectId) return;
                var progressDate = await ResolveProgressDateAsync();
                if (gridProjectId != projectId) return;
                var taskList = gridData.Rows;
                allWBSPhases = gridData.Phases;
                countMain = taskList.Count;
                var availablePhaseIds = allWBSPhases.Select(p => p.PhaseId).ToHashSet();
                PhaseSetting(selectedPhases.Where(availablePhaseIds.Contains).ToArray());
                BuildPhaseColumns();

                // Work with an IQueryable for the grid operations (filter, sort, paging)
                IQueryable<WBSGridRowDTO> query = taskList.AsQueryable();

                // Apply filtering and sorting safely even if args is null
                query = ApplyFiltering(query, args?.Filters, FilterCaseSensitivity.CaseInsensitive);
                query = ApplySorting(query, args?.OrderBy);

                // Set total count then apply paging
                var matchingRows = query.ToList();
                count = matchingRows.Count;
                var skip = args?.Skip ?? 0;
                var top = args?.Top ?? 10;
                currentSkip = skip;
                allWBSTasks = matchingRows.Skip(skip).Take(top).ToList();
                filteredExportRows = matchingRows;
                filteredExportProjectId = gridProjectId;
                CaptureProgress(gridData, gridProjectId, progressDate);
            }
            catch (Exception ex)
            {
                progressNeedsRefresh = true;
                if (isReloadingAfterRemoval)
                    NotificationService?.Notify(NotificationSeverity.Warning, "Task removed; refresh failed",
                        "The task is no longer in this project. Refresh the grid to load the latest data.", 5000);
                else
                    NotificationService?.Notify(NotificationSeverity.Error, "Error loading WBS data!", ex.Message, 4000);
            }
            finally
            {
                isLoading = false;
                // Important:
                // Once the first grid load has finished,
                // remove the page-level loading screen.
                isPageLoading = false;
            }
        }

        /// <summary>
        /// Central handler for Radzen DropDown Change event.
        /// Accepts an object (as Radzen passes) and updates project state, reloads phases and grid.
        /// </summary>
        protected async Task HandleProjectChanged(object value)
        {
            if (BlockPendingEdit()) return;
            if (value == null) return;

            if (!int.TryParse(value.ToString(), out var newProjectId))
                return;

            if (newProjectId <= 0) return;

            // update selection state
            selectedProject = newProjectId;
            projectId = newProjectId;

            // Clear old grid data
            InvalidateFilteredExport();
            ClearProgress();
            allWBSTasks?.Clear();
            count = 0;
            countMain = 0;

            // Clear custom filters dictionary
            if (columnFilters.Count > 0) columnFilters.Clear();

            // Reset phase visibility
            PhaseSetting(Array.Empty<int>());

            // Load new project's phases first
            await LoadPhaseData();


            // then reload the grid (reset to first page)
            if (wbsGrid != null)
            {
                try
                {
                    // Clear any existing query arguments so the grid reload starts from a clean state
                    // (reset filters, ordering, paging arguments)
                    await InvokeAsync(async () =>
                    {
                        wbsGrid.Reset();
                        wbsGrid.CurrentPage = 0;
                        await wbsGrid.Reload();
                    });
                }
                catch (Exception ex)
                {
                    // Likely a disconnected SignalR connection; notify user and return
                    progressNeedsRefresh = true;
                    NotificationService?.Notify(NotificationSeverity.Warning, "Unable to reload grid", ex.Message, 4000);
                    return;
                }
            }

            await InvokeAsync(StateHasChanged);
        }

        /// <summary>
        /// Invoked when the selected phases change in the RadzenDropDown.
        /// </summary>
        protected async Task OnSelectedPhasesChanged(IEnumerable<int> newSelected)
        {
            if (BlockPendingEdit()) return;
            PhaseSetting(newSelected);

            await InvokeAsync(StateHasChanged);
        }

        private void PhaseSetting(IEnumerable<int> selected)
        {
            selectedPhases = selected ?? Array.Empty<int>();
            isVisibleDefaultColumn = selectedPhases.Count() > 0 && countMain > 0;
            // Update visibility flags based on selected phase ids
            // If a phase id is present in the selection, the corresponding visibility flag is enabled(True); otherwise it is disabled(False).
            if (countMain == 0) return;

            if (selectedPhases.Count() > 0)
            {
                foreach (WBSPhaseDTO phaseDTO in allWBSPhases)
                {
                    if (selectedPhases.Contains(phaseDTO.PhaseId))
                    {
                        phaseDTO.Status = true;  
                    }
                    else
                    {
                        phaseDTO.Status = false;
                    }
                }
            }else
            {
                foreach (WBSPhaseDTO phaseDTO in allWBSPhases)
                {
                    phaseDTO.Status = false;
                }
            }
        }

        /// <summary>
        /// Refresh the data displayed in the RadzenDataGrid.
        ///
        /// This method is invoked by the Refresh icon button and also by the
        /// keyboard shortcut handler (Ctrl+R / F5). It calls
        /// RadzenDataGrid.Reload(), which triggers the grid's LoadData
        /// lifecycle and causes the component to re-query and re-render the
        /// current page of data without performing a full browser reload.
        ///
        /// Safe to call even if the grid reference is null; the method will
        /// simply be a no-op in that case.
        /// </summary>
        protected async Task RefreshClick()
        {
            CloseActionTooltip();
            if (BlockPendingEdit()) return;
            if (wbsGrid != null)
            {
                try
                {
                    await wbsGrid.Reload();
                }
                catch (Exception ex)
                {
                    // If connection is lost this can throw; surface a friendly notification and skip
                    NotificationService?.Notify(NotificationSeverity.Warning, "Refresh failed", ex.Message, 3000);
                }
            }
        }

        [JSInvokable]
        public async Task TriggerRefresh()
        {
            // Called from JS keyboard handler
            await InvokeAsync(async () => await RefreshClick());
        }

        protected override async Task OnAfterRenderAsync(bool firstRender)
        {
            await base.OnAfterRenderAsync(firstRender);
            if (firstRender)
            {
                dotNetRef = DotNetObjectReference.Create(this);
                try
                {
                    // JS interop may fail if the SignalR connection is not established yet; swallow and continue
                    await JSRuntime.InvokeVoidAsync("taskDetailsKeyHandler.register", dotNetRef);
                }
                catch (Exception ex)
                {
                    // Defensive: notify and ignore connection-related JS failures
                    NotificationService?.Notify(NotificationSeverity.Warning, "Client registration failed", ex.Message, 3000);
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            CancelPendingFilterReload();
            try
            {
                await JSRuntime.InvokeVoidAsync("taskDetailsKeyHandler.unregister");
            }
            catch
            {
                // ignore JS errors during dispose
            }
            dotNetRef?.Dispose();
        }

        /// <summary>
        /// Sortig Helper.
        /// </summary>
        private IQueryable<WBSGridRowDTO> ApplySorting(IQueryable<WBSGridRowDTO> query,string? orderBy)
        {
            if (string.IsNullOrWhiteSpace(orderBy))
                return query;

            // orderBy expected format: "{property}_{phaseIndex} [asc|desc]"
            // property may contain spaces and underscores, so parse from the end.
            var trimmed = orderBy.Trim();

            // Extract optional sort direction (asc/desc) from the end
            bool descending = false;
            var lastSpace = trimmed.LastIndexOf(' ');
            if (lastSpace >= 0)
            {
                var lastToken = trimmed.Substring(lastSpace + 1).Trim();
                if (string.Equals(lastToken, "desc", StringComparison.OrdinalIgnoreCase))
                {
                    descending = true;
                    trimmed = trimmed.Substring(0, lastSpace).TrimEnd();
                }
                else if (string.Equals(lastToken, "asc", StringComparison.OrdinalIgnoreCase))
                {
                    // explicit asc, consume it
                    trimmed = trimmed.Substring(0, lastSpace).TrimEnd();
                }
            }

            // The remaining trimmed string should be: "{property}_{phaseIndex}"
            var lastUnderscore = trimmed.LastIndexOf('_');
            if (lastUnderscore <= 0)
                return query;

            string dtoProperty = trimmed.Substring(0, lastUnderscore);
            var phaseIndexStr = trimmed.Substring(lastUnderscore + 1);
            if (!int.TryParse(phaseIndexStr, out int phaseIndex) || phaseIndex < 0)
                return query;

            Func<WBSGridRowDTO, object?> selector = row =>
            {
                if (row.Phases == null || phaseIndex >= row.Phases.Count)
                    return null;

                var phase = row.Phases[phaseIndex];

                // First try to get a direct property on WBSTaskDetailDTO
                var prop = typeof(WBSTaskDetailDTO).GetProperty(dtoProperty);
                if (prop != null)
                {
                    var val = prop.GetValue(phase);
                    if (val == null) return null;

                    // Normalize numeric types to decimal for consistent comparisons
                    if (val is DateTime dtVal)
                        return dtVal;

                    if (val is IConvertible)
                    {
                        try
                        {
                            var typeCode = Type.GetTypeCode(val.GetType());
                            switch (typeCode)
                            {
                                case TypeCode.Byte:
                                case TypeCode.SByte:
                                case TypeCode.Int16:
                                case TypeCode.UInt16:
                                case TypeCode.Int32:
                                case TypeCode.UInt32:
                                case TypeCode.Int64:
                                case TypeCode.UInt64:
                                case TypeCode.Decimal:
                                case TypeCode.Double:
                                case TypeCode.Single:
                                    return Convert.ToDecimal(val, CultureInfo.InvariantCulture);
                                default:
                                    return val.ToString();
                            }
                        }
                        catch
                        {
                            return val.ToString();
                        }
                    }

                    return val;
                }

                // Resolve custom columns by ID, while accepting legacy name-based keys.
                var custom = FindCustomColumn(phase, dtoProperty);

                if (custom == null || string.IsNullOrEmpty(custom.Value))
                    return null;

                var str = custom.Value;
                var dataType = custom.DataType?.Trim()?.ToLowerInvariant() ?? string.Empty;

                try
                {
                    switch (dataType)
                    {
                        case "datetime":
                            if (DateTime.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                                return dt;
                            break;
                        case "decimal":
                            if (decimal.TryParse(str, NumberStyles.Any, CultureInfo.InvariantCulture, out var dec))
                                return dec;
                            break;
                        case "integer":
                        case "int":
                            if (int.TryParse(str, NumberStyles.Any, CultureInfo.InvariantCulture, out var i))
                                return Convert.ToDecimal(i, CultureInfo.InvariantCulture);
                            break;
                        case "double":
                        case "float":
                            if (double.TryParse(str, NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
                                return Convert.ToDecimal(d, CultureInfo.InvariantCulture);
                            break;
                        case "string":
                        default:
                            return str;
                    }
                }
                catch
                {
                    // ignore parsing errors and fallback to string
                }

                // Fallback to raw string when conversion based on DataType fails
                return str;
            };

            return descending
                ? query.OrderByDescending(selector).AsQueryable()
                : query.OrderBy(selector).AsQueryable();
        }

        /// <summary>
        /// Filtering Helper.
        /// </summary>
        private IQueryable<WBSGridRowDTO> ApplyFiltering(IQueryable<WBSGridRowDTO> query,
                                                        IEnumerable<FilterDescriptor>? filters,
                                                        FilterCaseSensitivity caseSensitivity)
        {
            // Start with base query
            IEnumerable<WBSGridRowDTO> result = query;

            // Apply custom per-column filters collected from our FilterTemplate inputs
            if (columnFilters != null && columnFilters.Count > 0)
            {
                foreach (var kvp in columnFilters)
                {
                    var key = kvp.Key; // expected formats: "Property_phaseIndex", "Property_phaseIndex_from", "Property_phaseIndex_to"
                    var keyword = kvp.Value;
                    if (string.IsNullOrWhiteSpace(keyword))
                        continue;

                    string suffix = null;
                    string baseKey = key;
                    if (key.EndsWith("_from", StringComparison.OrdinalIgnoreCase))
                    {
                        suffix = "_from";
                        baseKey = key.Substring(0, key.Length - 5);
                    }
                    else if (key.EndsWith("_to", StringComparison.OrdinalIgnoreCase))
                    {
                        suffix = "_to";
                        baseKey = key.Substring(0, key.Length - 3);
                    }

                    // Only the final underscore separates the phase index.
                    // Custom field names can themselves contain underscores.
                    var separator = baseKey.LastIndexOf('_');
                    if (separator <= 0 ||
                        !int.TryParse(baseKey.AsSpan(separator + 1), out int phaseIndex) ||
                        phaseIndex < 0)
                        continue;

                    var propertyName = baseKey.Substring(0, separator);

                    // Choose operator based on suffix
                    FilterOperator op = suffix switch
                    {
                        "_from" => FilterOperator.GreaterThanOrEquals,
                        "_to" => FilterOperator.LessThanOrEquals,
                        _ => FilterOperator.Contains
                    };

                    result = result
                                .Where(row =>
                                {
                                    if (row.Phases == null || phaseIndex >= row.Phases.Count)
                                        return false;

                                    var phase = row.Phases[phaseIndex];

                                    // Try direct property on WBSTaskDetailDTO
                                    var property = typeof(WBSTaskDetailDTO).GetProperty(propertyName);
                                    if (property != null)
                                    {
                                        var val = property.GetValue(phase);
                                        if (suffix != null && IsNumericType(property.PropertyType))
                                            return MatchesNumericRange(val, keyword, op);

                                        if (val == null)
                                            return false;

                                        // Normalize numeric types to decimal for consistent comparisons
                                        if (val is DateTime dtVal)
                                            return ApplyFilterOperator(dtVal, keyword, op, caseSensitivity);

                                        if (val is IConvertible)
                                        {
                                            try
                                            {
                                                var typeCode = Type.GetTypeCode(val.GetType());
                                                switch (typeCode)
                                                {
                                                    case TypeCode.Byte:
                                                    case TypeCode.SByte:
                                                    case TypeCode.Int16:
                                                    case TypeCode.UInt16:
                                                    case TypeCode.Int32:
                                                    case TypeCode.UInt32:
                                                    case TypeCode.Int64:
                                                    case TypeCode.UInt64:
                                                    case TypeCode.Decimal:
                                                    case TypeCode.Double:
                                                    case TypeCode.Single:
                                                        var decVal = Convert.ToDecimal(val, CultureInfo.InvariantCulture);
                                                        return ApplyFilterOperator(decVal, keyword, op, caseSensitivity);
                                                    default:
                                                        return ApplyFilterOperator(val.ToString(), keyword, op, caseSensitivity);
                                                }
                                            }
                                            catch
                                            {
                                                return ApplyFilterOperator(val.ToString(), keyword, op, caseSensitivity);
                                            }
                                        }

                                        return ApplyFilterOperator(val.ToString(), keyword, op, caseSensitivity);
                                    }

                                    // Fallback to custom columns
                                    var custom = FindCustomColumn(phase, propertyName);

                                    if (custom == null)
                                        return false;

                                    var dataType = custom.DataType?.Trim()?.ToLowerInvariant() ?? string.Empty;
                                    if (suffix != null && (dataType is "integer" or "int" or "decimal" or "double" or "float"))
                                        return MatchesNumericRange(custom.Value, keyword, op);

                                    if (string.IsNullOrEmpty(custom.Value))
                                        return false;

                                    var str = custom.Value;

                                    switch (dataType)
                                    {
                                        case "datetime":
                                            if (DateTime.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                                                return ApplyFilterOperator(dt, keyword, op, caseSensitivity);
                                            break;
                                        case "decimal":
                                            if (decimal.TryParse(str, NumberStyles.Any, CultureInfo.InvariantCulture, out var dec))
                                                return ApplyFilterOperator(dec, keyword, op, caseSensitivity);
                                            break;
                                        case "integer":
                                        case "int":
                                            if (int.TryParse(str, NumberStyles.Any, CultureInfo.InvariantCulture, out var i))
                                                return ApplyFilterOperator(Convert.ToDecimal(i, CultureInfo.InvariantCulture), keyword, op, caseSensitivity);
                                            break;
                                        case "double":
                                        case "float":
                                            if (double.TryParse(str, NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
                                                return ApplyFilterOperator(Convert.ToDecimal(d, CultureInfo.InvariantCulture), keyword, op, caseSensitivity);
                                            break;
                                        case "string":
                                        default:
                                            return ApplyFilterOperator(str, keyword, op, caseSensitivity);
                                    }

                                    // Fallback to string comparison if parsing failed
                                    return ApplyFilterOperator(str, keyword, op, caseSensitivity);
                                })
                                .AsQueryable();
                }
            }

            return result.AsQueryable();
        }

        private static WBSPhaseCustomColumnDto? FindCustomColumn(WBSTaskDetailDTO phase, string property)
        {
            if (property.StartsWith(GridColumn.CustomFieldPropertyPrefix, StringComparison.Ordinal) &&
                int.TryParse(property.AsSpan(GridColumn.CustomFieldPropertyPrefix.Length), out var fieldId))
                return phase.CustomColumns?.FirstOrDefault(c => c.Id == fieldId);

            // Accept existing name-based filter/sort keys; newly built columns use IDs.
            return phase.CustomColumns?.FirstOrDefault(c =>
                string.Equals(c.FieldName, property, StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsNumericType(Type type)
        {
            return Type.GetTypeCode(Nullable.GetUnderlyingType(type) ?? type) is
                TypeCode.Byte or TypeCode.SByte or TypeCode.Int16 or TypeCode.UInt16 or
                TypeCode.Int32 or TypeCode.UInt32 or TypeCode.Int64 or TypeCode.UInt64 or
                TypeCode.Decimal or TypeCode.Double or TypeCode.Single;
        }

        private static bool MatchesNumericRange(object? value, string keyword, FilterOperator op)
        {
            if (value == null ||
                !decimal.TryParse(keyword, NumberStyles.Float, CultureInfo.InvariantCulture, out var bound))
                return false;

            decimal number;
            if (value is string text)
            {
                // Stored custom numbers use invariant notation; reject invalid data
                // rather than comparing it alphabetically or treating it as zero.
                if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number))
                    return false;
            }
            else
            {
                try
                {
                    number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
                }
                catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
                {
                    return false;
                }
            }

            return op switch
            {
                FilterOperator.GreaterThanOrEquals => number >= bound,
                FilterOperator.LessThanOrEquals => number <= bound,
                _ => false
            };
        }

        /// <summary>
        /// Handler for FilterTemplate text changes. Stores/removes the filter value and reloads the grid.
        /// </summary>
        protected async Task OnColumnFilterChanged(string key, object value)
        {
            if (BlockPendingEdit()) return;
            var s = value is decimal number
                ? number.ToString(CultureInfo.InvariantCulture)
                : value?.ToString()?.Trim();
            if (string.IsNullOrEmpty(s))
            {
                if (columnFilters.ContainsKey(key))
                    columnFilters.Remove(key);
            }
            else
            {
                columnFilters[key] = s;
            }

            // Schedule a debounced reload so rapid input changes don't trigger multiple reloads
            ScheduleDebouncedReload();
        }

        /// <summary>
        /// Immediate filter change handler used for non-debounced inputs (e.g., Date pickers).
        /// Cancels any pending debounced reload and reloads the grid immediately.
        /// </summary>
        protected async Task OnColumnFilterChangedImmediate(string key, object value)
        {
            if (BlockPendingEdit()) return;
            var s = value?.ToString()?.Trim();
            if (string.IsNullOrEmpty(s))
            {
                if (columnFilters.ContainsKey(key))
                    columnFilters.Remove(key);
            }
            else
            {
                columnFilters[key] = s;
            }

            // Cancel any pending debounced reload to avoid duplicate reloads
            lock (filterDebounceLock)
            {
                try
                {
                    filterDebounceCts?.Cancel();
                    filterDebounceCts?.Dispose();
                    filterDebounceCts = null;
                }
                catch
                {
                    // ignore cancellation errors
                }
            }

            if (wbsGrid != null)
            {
                currentSkip = 0;
                wbsGrid.CurrentPage = 0;
                await wbsGrid.Reload();
            }
        }

        // Debounce support for column filtering changes.
        // Schedules a reload to occur after a short delay and cancels any previous pending reload.
        private CancellationTokenSource? filterDebounceCts;
        private readonly object filterDebounceLock = new object();
        private const int FilterDebounceMs = 450;

        private void ScheduleDebouncedReload()
        {
            lock (filterDebounceLock)
            {
                // Cancel previous pending reload
                filterDebounceCts?.Cancel();
                filterDebounceCts?.Dispose();
                filterDebounceCts = new CancellationTokenSource();
                var token = filterDebounceCts.Token;

                // Fire-and-forget the debounced task
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(FilterDebounceMs, token);
                        if (token.IsCancellationRequested) return;

                        if (wbsGrid != null)
                        {
                            // Ensure UI updates happen on the renderer thread
                            await InvokeAsync(async () =>
                            {
                                if (token.IsCancellationRequested || HasPendingEdit) return;
                                // Release the pending-filter guard before loading. Editing
                                // remains disabled by isLoading until the new rows arrive.
                                lock (filterDebounceLock)
                                {
                                    filterDebounceCts?.Dispose();
                                    filterDebounceCts = null;
                                }
                                currentSkip = 0;
                                wbsGrid.CurrentPage = 0;
                                await wbsGrid.Reload();
                            });
                        }
                    }
                    catch (TaskCanceledException)
                    {
                        // expected when a new change arrives before delay expires
                    }
                    catch
                    {
                        // swallow other exceptions to avoid crashing the background task
                    }
                });
            }
        }

        /// <summary>
        /// Clear multiple column filter keys in a single operation and reload the grid once.
        /// </summary>
        private async Task ClearColumnFilters(IEnumerable<string> keys)
        {
            if (BlockPendingEdit()) return;
            if (keys == null) return;

            bool changed = false;
            foreach (var key in keys)
            {
                if (string.IsNullOrEmpty(key)) continue;
                if (columnFilters.ContainsKey(key))
                {
                    columnFilters.Remove(key);
                    changed = true;
                }
            }

            if (!changed) return;
            CancelPendingFilterReload();

            if (wbsGrid != null)
            {
                currentSkip = 0;
                wbsGrid.CurrentPage = 0;
                await wbsGrid.Reload();
            }
        }

        /// <summary>
        /// Clear all filters (both custom columnFilters and Radzen column FilterValue) and reload once.
        /// </summary>
        protected async Task ClearAllFiltersClick()
        {
            if (BlockPendingEdit()) return;
            CancelPendingFilterReload();
            // Clear custom filters dictionary
            if (columnFilters.Count > 0)
                columnFilters.Clear();

            // Clear Radzen column-level filter UI values
            if (wbsGrid != null)
            {
                foreach (var col in wbsGrid.ColumnsCollection)
                {
                    try
                    {
                        col.FilterValue = null;
                    }
                    catch
                    {
                        // ignore any columns that don't support filter value assignment
                    }
                }

                currentSkip = 0;
                wbsGrid.CurrentPage = 0;
                await wbsGrid.Reload();
            }
        }

        /// <summary>
        /// Returns the current column filter value for use by the FilterTemplate controls.
        /// </summary>
        protected string GetColumnFilter(string key)
        {
            return columnFilters.TryGetValue(key, out var v) ? v : string.Empty;
        }

        // Helper to parse nullable decimal from stored filter string
        protected decimal? ParseNullableDecimal(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            if (decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
            return null;
        }

        // Helper to parse nullable DateTime from stored filter string
        protected DateTime? ParseNullableDate(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            if (DateTime.TryParse(s, out var dt)) return dt.Date;
            return null;
        }

        private bool ApplyFilterOperator(object value,
                                        string keyword,
                                        FilterOperator op,
                                        FilterCaseSensitivity caseSensitivity)
        {
            // Evaluate a single filter operator against the provided value.
            // Supports string comparisons and numeric/date comparisons via CompareValues.
            // Returns true when the value satisfies the operator with the keyword.

            var comparison =
                caseSensitivity == FilterCaseSensitivity.CaseInsensitive
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;


            string textValue = value.ToString() ?? "";


            switch (op)
            {
                case FilterOperator.Equals:
                    return string.Equals(textValue,keyword,comparison);


                case FilterOperator.NotEquals:
                    return !string.Equals(textValue,keyword,comparison);


                case FilterOperator.Contains:
                    return textValue.Contains(keyword,comparison);


                case FilterOperator.StartsWith:
                    return textValue.StartsWith(keyword,comparison);


                case FilterOperator.EndsWith:
                    return textValue.EndsWith(keyword,comparison);


                case FilterOperator.LessThan:
                    return CompareValues(value, keyword, comparison) < 0;


                case FilterOperator.LessThanOrEquals:
                    return CompareValues(value, keyword, comparison) <= 0;


                case FilterOperator.GreaterThan:
                    return CompareValues(value, keyword, comparison) > 0;


                case FilterOperator.GreaterThanOrEquals:
                    return CompareValues(value, keyword, comparison) >= 0;


                default:
                    return true;
            }
        }
        private int CompareValues(object value,
                                string keyword,
                                StringComparison comparison)
        {
            if (value == null)
                return -1;

            try
            {
                // DateTime comparison
                if (value is DateTime dateValue)
                {
                    if (DateTime.TryParse(keyword, out DateTime compareDate))
                    {
                        return DateTime.Compare(
                            dateValue.Date,
                            compareDate.Date);
                    }
                }


                // Numeric comparison
                if (value is decimal ||
                    value is double ||
                    value is float ||
                    value is int ||
                    value is long)
                {
                    var converted =
                        Convert.ChangeType(
                            keyword,
                            value.GetType());

                    return ((IComparable)value)
                        .CompareTo(converted);
                }


                // General comparable types
                if (value is IComparable comparable)
                {
                    var converted =
                        Convert.ChangeType(
                            keyword,
                            value.GetType());

                    return comparable.CompareTo(converted);
                }
            }
            catch
            {
                // Ignore conversion errors
            }


            // String fallback
            return string.Compare(
                value.ToString(),
                keyword,
                comparison);
        }

        /// <summary>
        /// Format numeric column value for UI without modifying underlying data.
        /// Returns a string to render in the grid.
        /// </summary>
        protected string FormatNumericColumn(GridColumn column, WBSTaskDetailDTO phase)
        {
            if (column == null || phase == null)
                return string.Empty;

            var valObj = column.Selector(phase);
            if (valObj == null || string.IsNullOrEmpty(valObj?.ToString()))
                return string.Empty;

            try
            {
                if (valObj is IFormattable fmt)
                    return fmt.ToString(null, CultureInfo.InvariantCulture);
            }
            catch
            {
                // ignore and fallback to ToString
            }

            return valObj.ToString();
        }

        /// <summary>
        /// Format DateTime column value for UI without modifying underlying data.
        /// Returns a string to render in the grid.
        /// </summary>
        protected string FormatDateColumn(GridColumn column, WBSTaskDetailDTO phase)
        {
            if (column == null || phase == null)
                return string.Empty;

            var valObj = column.Selector(phase);
            if (valObj == null || string.IsNullOrEmpty(valObj?.ToString()))
                return "N/A";

            if (valObj is DateTime dtVal)
                return string.Format("{0:d}", dtVal);

            if (DateTime.TryParse(valObj.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                return string.Format("{0:d}", parsed);

            return valObj.ToString();
        }

        /*protected string FormatStatusColumn(GridColumn column, WBSTaskDetailDTO phase)
        {
            if (column == null || phase == null)
                return string.Empty;
            var valObj = column.Selector(phase);
            if (valObj == null || string.IsNullOrEmpty(valObj?.ToString()))
                return "Unknown";
            if (int.TryParse(valObj.ToString(), out int statusCode))
            {
                return statusCode switch
                {
                    0 => "Not Started",
                    1 => "In Progress",
                    2 => "Completed",
                    3 => "On Hold",
                    4 => "Cancelled",
                    _ => "Unknown"
                };
            }
            return valObj.ToString();
        }*/
        protected RenderFragment FormatStatusColumn(GridColumn column,WBSTaskDetailDTO phase)
        {
            var value = column?.Selector(phase);
            if (value == null)
                return _ => { };

            int.TryParse(value.ToString(), out var status);

            return builder =>
            {
                builder.OpenComponent<StatusBadge>(0);
                builder.AddAttribute(1, "Status", status);
                builder.CloseComponent();
            };
        }

    }
}
