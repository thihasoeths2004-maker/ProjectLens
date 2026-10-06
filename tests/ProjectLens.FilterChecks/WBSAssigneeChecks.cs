using System.Linq.Expressions;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Application.Repositories;
using ProjectLens.Components.Features.Tasks.Pages;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using Radzen;
using Radzen.Blazor;

internal static class WBSAssigneeChecks
{
    public static void Run(Action<bool, string> check)
    {
        // Exercise the same projection used by both the dropdown and transactional save.
        var projection = (Expression<Func<Staff, WBSStaffOptionDTO>>)typeof(WBSRepository)
            .GetField("StaffOptionProjection", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var project = projection.Compile();
        TeamMember Membership(string role, bool current = true) => new()
        {
            IsCurrent = current, Role = new() { Id = 77, Name = role }
        };
        void Verify(string name, string code, bool expected, params TeamMember[] memberships)
        {
            var option = project(new Staff { Id = 1, StaffId = code, Name = "Admin", TeamMemberships = memberships });
            check(WBSAssigneeEligibility.IsEligible(option.StaffId, option.HasAdministratorRole) == expected, name);
        }
        Verify("Record ID 1 and display name Admin do not exclude an ordinary staff member", "EMP001", true);
        Verify("A current Administrator role excludes any employee code and any role ID", "EMP002", false, Membership("Administrator"));
        Verify("Administrator role names are matched case-insensitively with surrounding whitespace", "EMP003", false, Membership(" administrator "));
        Verify("Any current Administrator membership excludes staff with multiple roles", "EMP004", false,
            Membership("Developer"), Membership("Administrator"));
        Verify("A historical Administrator membership does not exclude a current Developer", "EMP005", true,
            Membership("Administrator", false), Membership("Developer"));
        Verify("Default Admin001 without a role assignment is excluded", "Admin001", false);
        Verify("Additional admin employee codes are excluded regardless of case or whitespace", " admin002 ", false, Membership("Staff"));
        Verify("Admin without a numeric suffix is not classified by its employee code", "Admin", true);
        Verify("Admin-prefixed ordinary codes must match the entire numeric suffix pattern", "Admin001A", true);

        using var context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=ProjectionOnly;Integrated Security=true;TrustServerCertificate=true").Options);
        var sql = context.Staffs.Select(projection).ToQueryString();
        check(sql.Contains("EXISTS") && sql.Contains("[Roles]") && sql.Contains("[TeamMembers]") &&
              sql.Contains("[IsCurrent]") && sql.Contains("UPPER"),
            "SQL translates the current-role eligibility projection without loading memberships or contacting a database");
    }
}

internal static partial class WBSRowEditingChecks
{
    private static void CheckAssigneeEligibility(Action<bool, string> check)
    {
        var f = new Fixture();
        var draft = f.Row.Clone();
        draft.Phases[0].Remark = "Valid first phase";
        draft.Phases[1].AssigneeId = 3;
        var request = WBSRowEditing.CreateRequest(1, f.Row, draft);
        ExpectFailure(() => WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2, 3], [1, 2]),
            "A tampered assignment to an existing administrator", check);
        check(f.Details.All(d => d.StaffId == 1 && d.Remark == "Original"),
            "Administrator assignment rejection leaves all phases unchanged");

        // Forging the original snapshot cannot grandfather a newly selected admin.
        request.Phases[1].Original.AssigneeId = 3;
        ExpectFailure(() => WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2, 3], [1, 2]),
            "A forged original administrator assignment", check);

        f = new();
        draft = f.Row.Clone();
        draft.Phases[0].Remark = "Valid first phase";
        draft.Phases[1].InternalReviewerId = 3;
        request = WBSRowEditing.CreateRequest(1, f.Row, draft);
        ExpectFailure(() => WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2, 3], [1, 2]),
            "A tampered internal reviewer selection of an administrator", check);
        check(f.Details.All(d => d.InternalReviewerId == 2 && d.Remark == "Original"),
            "Administrator reviewer rejection leaves all phases unchanged");
        request.Phases[1].Original.InternalReviewerId = 3;
        ExpectFailure(() => WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2, 3], [1, 2]),
            "A forged original administrator reviewer", check);

        f = new();
        f.Details[0].InternalReviewerId = 3;
        f.Row.Phases[0].InternalReviewerId = 3;
        draft = f.Row.Clone();
        draft.Phases[0].Remark = "Updated after role change";
        WBSRowUpdater.Apply(WBSRowEditing.CreateRequest(1, f.Row, draft), f.Details, f.Fields, f.Values, [1, 2, 3], [2]);
        check(f.Details[0].Remark == "Updated after role change" && f.Details[0].StaffId == 1 && f.Details[0].InternalReviewerId == 3,
            "Unchanged historic administrator assignments and reviewers permit unrelated edits");

        // Refresh the snapshot after the unrelated edit above.
        f.Row.Phases[0].Remark = f.Details[0].Remark;
        draft = f.Row.Clone();
        draft.Phases[0].InternalReviewerId = 2;
        WBSRowUpdater.Apply(WBSRowEditing.CreateRequest(1, f.Row, draft), f.Details, f.Fields, f.Values, [1, 2, 3], [2]);
        check(f.Details[0].InternalReviewerId == 2,
            "An existing administrator reviewer can be changed to eligible staff");

        f = new();
        draft = f.Row.Clone();
        draft.Phases[0].InternalReviewerId = null;
        WBSRowUpdater.Apply(WBSRowEditing.CreateRequest(1, f.Row, draft), f.Details, f.Fields, f.Values, [1, 2], [1]);
        check(f.Details[0].InternalReviewerId == 0,
            "An administrator reviewer can be cleared without selecting a replacement");

        f = new();
        draft = f.Row.Clone();
        draft.Phases[0].TaskStatus = WBSDefaults.TASK_STATUS_CANCELLED;
        draft.Phases[0].AssigneeId = null;
        WBSRowUpdater.Apply(WBSRowEditing.CreateRequest(1, f.Row, draft), f.Details, f.Fields, f.Values, [1, 2], [2]);
        check(f.Details[0].TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED && f.Details[0].StaffId == 1,
            "Cancellation can retain the saved administrator assignment");

        f = new();
        draft = f.Row.Clone();
        draft.Phases[2].AssigneeId = 3;
        draft.Phases[2].TaskStatus = WBSDefaults.TASK_STATUS_NOT_STARTED;
        draft.Phases[2].PlanStartDate = new(2026, 10, 1);
        draft.Phases[2].PlanEndDate = new(2026, 10, 2);
        request = WBSRowEditing.CreateRequest(1, f.Row, draft, new HashSet<int> { 303 });
        ExpectFailure(() => WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2, 3], [1, 2],
            [new ProjectPhase { Id = 303, ProjectId = 1 }]), "A new phase assigned to an administrator", check);
        check(f.Details.Count == 2, "Rejected administrator assignment cannot create a phase");

        draft.Phases[2].AssigneeId = 1;
        draft.Phases[2].InternalReviewerId = 3;
        request = WBSRowEditing.CreateRequest(1, f.Row, draft, new HashSet<int> { 303 });
        ExpectFailure(() => WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2, 3], [1, 2],
            [new ProjectPhase { Id = 303, ProjectId = 1 }]), "A new phase reviewed by an administrator", check);
        check(f.Details.Count == 2, "Rejected administrator reviewer cannot create a phase");

        f = new();
        draft = f.Row.Clone();
        draft.Phases[0].AssigneeId = 2;
        WBSRowUpdater.Apply(WBSRowEditing.CreateRequest(1, f.Row, draft), f.Details, f.Fields, f.Values, [1, 2], [2]);
        check(f.Details[0].StaffId == 2, "An existing administrator assignment can be changed to an eligible staff member");
    }
}

internal static partial class WBSFirstLoadChecks
{
    private static async Task CheckAssigneeOptionsAsync(Action<bool, string> check)
    {
        var service = new FirstLoadService(true)
        {
            StaffOptions =
            [new() { Id = 1, StaffId = "EMP001", Name = "Assignee" },
             new() { Id = 2, StaffId = "EMP002", Name = "Role admin", HasAdministratorRole = true },
             new() { Id = 3, StaffId = " admin002 ", Name = "Default admin" },
             new() { Id = 4, StaffId = "EMP004", Name = "Developer" }]
        };
        service.Projects.TrySetResult([new() { Id = 1, Name = "Assignee test project" }]);
        using var provider = new ServiceCollection().AddLogging().AddRadzenComponents()
            .AddSingleton<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>(new TestTeamAuthenticationStateProvider())
            .AddSingleton<IJSRuntime, NoOpJSRuntime>().AddSingleton<NavigationManager, TestNavigationManager>()
            .AddSingleton<IWBSService>(service).BuildServiceProvider();
        await using var renderer = new FirstLoadRenderer(provider);
        var page = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderPageAsync());
        await renderer.Dispatcher.InvokeAsync(() => { });
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var row = ((List<WBSGridRowDTO>)typeof(TaskDetails).GetField("allWBSTasks", flags)!.GetValue(page)!).Single();
            await (Task)typeof(TaskDetails).GetMethod("EditRow", flags)!.Invoke(page, [row])!;
            typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(page, null);
        });
        var assignee = renderer.Components<RadzenDropDown<int?>>()
            .Single(control => control.Name == "Edit_101_AssigneeName");
        var reviewer = renderer.Components<RadzenDropDown<int?>>()
            .Single(control => control.Name == "Edit_101_InternalReviewerName");
        check(assignee.Data is { } assigneeData && assigneeData.Cast<WBSStaffOptionDTO>().Select(s => s.Id).SequenceEqual([1, 4]),
            "The rendered TaskDetails dropdown excludes both role administrators and default admin employee codes");
        check(reviewer.Data is { } reviewerData && reviewerData.Cast<WBSStaffOptionDTO>().Select(s => s.Id).SequenceEqual([1, 4]),
            "The rendered reviewer dropdown excludes both role administrators and default admin employee codes");
        check(reviewer.AllowClear, "Internal reviewers remain optional and can be cleared");
    }
}
