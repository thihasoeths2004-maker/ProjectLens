using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.JSInterop;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using Radzen;
using Radzen.Blazor;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace ProjectLens.Components.Features.Tasks.Pages
{
    public partial class TaskDetails
        : IAsyncDisposable
    {
        [Inject]
        protected IJSRuntime JSRuntime { get; set; }

        [Inject]
        protected NavigationManager NavigationManager { get; set; }

        [Inject]
        protected DialogService DialogService { get; set; }

        [Inject]
        protected TooltipService TooltipService { get; set; }

        [Inject]
        protected ContextMenuService ContextMenuService { get; set; }

        [Inject]
        protected NotificationService NotificationService { get; set; }

        [Inject]
        protected ITaskDetailsRepository taskDetailsRepository { get; set; } = default;


        //protected IEnumerable<TaskDetail> taskDetails;
        IQueryable<TaskDetail> query;
        IEnumerable<TaskDetail> taskDetails;

        RadzenDataGrid<TaskDetail> taskDetailsGrid;

        DotNetObjectReference<TaskDetails> dotNetRef;

        protected string search = "";

        int count;
        bool isLoading = false;
        bool isOrdered = false;
        bool resetSortRequested = false;

        private static readonly string[] DefaultColumnOrder =
        [
            nameof(TaskDetail.Id),
            nameof(TaskDetail.ProjectPhaseId),
            nameof(TaskDetail.TaskId),
            nameof(TaskDetail.PlanStartDate),
            nameof(TaskDetail.PlanEndDate),
            nameof(TaskDetail.ActualStartDate),
            nameof(TaskDetail.ActualEndDate),
            nameof(TaskDetail.StaffId),
            nameof(TaskDetail.Remark),
            nameof(TaskDetail.InternalReviewer),
            nameof(TaskDetail.ManHours),
            nameof(TaskDetail.ProjectPhase),
            nameof(TaskDetail.Task),
            nameof(TaskDetail.Staff),
        ];

        protected async Task Search(ChangeEventArgs args)
        {
            search = $"{args.Value}";

            await taskDetailsGrid.GoToPage(0);

            // TODO: Populate taskDetails
        }

        /*  protected override async Task OnInitializedAsync()
        {
            await base.OnInitializedAsync();

            query = dbContext.TaskDetails.AsQueryable();
        }*/


        protected async Task LoadData(LoadDataArgs args)
        {
            isLoading = true;
            await InvokeAsync(StateHasChanged);

            try
            {
                await Task.Yield();

                query = taskDetailsRepository.GetAll();

                if (!string.IsNullOrEmpty(args?.Filter) && taskDetailsGrid != null)
                {
                    // Query cannot be translated to SQL and filtering will be performed in-memory.
                    // Filter via the Where method
                    query = query.Where(taskDetailsGrid.ColumnsCollection);
                }

                // Determine whether the grid is currently ordered (sorting applied).
                isOrdered = !string.IsNullOrEmpty(args?.OrderBy);

                if (resetSortRequested)
                {
                    // Reset requested: ignore any incoming OrderBy and clear the flag.
                    resetSortRequested = false;
                    isOrdered = false;
                }
                else if (isOrdered)
                {
                    // Apply sorting when present and not resetting.
                    query = query.OrderBy(args?.OrderBy);
                }

                // Important!!! Make sure the Count property of RadzenDataGrid is set.
                count = query.Count();

                // Perform paging via Skip and Take. Guard against null skip/top.
                var skip = args?.Skip ?? 0;
                var top = args?.Top ?? 10;
                taskDetails = query.Skip(skip).Take(top).ToList();
            }
            catch (Exception ex)
            {
                // Notify the user and keep the component stable
                NotificationService.Notify(new NotificationMessage
                {
                    Severity = NotificationSeverity.Error,
                    Summary = "Error loading task details",
                    Detail = ex.Message,
                    Duration = 4000
                });
            }
            finally
            {
                isLoading = false;
                await InvokeAsync(StateHasChanged);
            }
        }

        protected void ExportClick()
        {

        }

        private void ResetColumnOrderClick()
        {
            // Request LoadData to ignore incoming OrderBy and reload without sorting.
            resetSortRequested = true;
            isOrdered = false;
            if (taskDetailsGrid != null)
            {
                taskDetailsGrid.Reset();
            }
        }

        private void OnColumnReordering(DataGridColumnReorderingEventArgs<TaskDetail> args)
        {
            if (args?.Column == null || args.ToColumn == null || taskDetailsGrid?.ColumnsCollection == null)
            {
                return;
            }

            if (args?.ToColumn?.Property == nameof(TaskDetail.Id))
            {
                args.Cancel = true;
                return;
            }

            var columns = taskDetailsGrid.ColumnsCollection.ToList();
            var fromIndex = columns.IndexOf(args.Column);
            var toIndex = columns.IndexOf(args.ToColumn);

            if (fromIndex < 0 || toIndex < 0 || fromIndex == toIndex)
            {
                return;
            }

            var column = columns[fromIndex];
            columns.RemoveAt(fromIndex);
            columns.Insert(toIndex, column);

            var simulatedOrder = columns
                .Where(c => !string.IsNullOrEmpty(c.Property))
                .Select(c => c.Property)
                .ToArray();

            if (!simulatedOrder.SequenceEqual(DefaultColumnOrder))
            {
                isOrdered = true;
            }
            else
            {
                isOrdered = false;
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
            if (taskDetailsGrid != null)
            {
                await taskDetailsGrid.Reload();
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
                await JSRuntime.InvokeVoidAsync("taskDetailsKeyHandler.register", dotNetRef);
            }
        }

        public async ValueTask DisposeAsync()
        {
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
    }
}