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

        protected string search = "";

        int count;
        bool isLoading = false;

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


        protected async void LoadData(LoadDataArgs args)
        {
            isLoading = true;

            await Task.Yield();

            query = taskDetailsRepository.GetAll();

            if (!string.IsNullOrEmpty(args.Filter))
            {
                // Query cannot be translated to SQL and filtering will be performed in-memory.
               /* if (selectedTitles?.Any() == true)
                {
                    query = query.ToList().AsQueryable();
                }*/
                // Filter via the Where method
                query = query.Where(taskDetailsGrid.ColumnsCollection);
            }

            if (!string.IsNullOrEmpty(args.OrderBy))
            {
                // Sort via the OrderBy method
                query = query.OrderBy(args.OrderBy);
            }

            // Important!!! Make sure the Count property of RadzenDataGrid is set.
            count = query.Count();

            // Perform paging via Skip and Take.
            taskDetails = query.Skip(args.Skip.Value).Take(args.Top.Value).ToList();

            isLoading = false;

        }

        protected void ExportClick()
        {

        }
    }
}