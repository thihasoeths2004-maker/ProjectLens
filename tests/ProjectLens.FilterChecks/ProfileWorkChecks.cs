using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using ProjectLens.Components.Features.Profile.Components;
using ProjectLens.Components.Features.Profile.Pages;
using ProjectLens.Infrastructure;
using ProjectLens.Services;
using ProjectLens.Shared.Constants;

internal static class ProfileWorkChecks
{
    private static readonly DateTime Today = new(2026, 10, 7);
    private static readonly MethodInfo CalculateMethod = typeof(StaffProfileWorkSummaryService)
        .GetMethod("Calculate", BindingFlags.Static | BindingFlags.NonPublic)!;
    private static StaffProfileWorkSummary Calculate(IEnumerable<StaffProfileWorkAssignment> work, DateTime? today = null) =>
        (StaffProfileWorkSummary)CalculateMethod.Invoke(null, [work, today ?? Today])!;
    private static StaffProfileWorkAssignment Assignment(int id, byte status = WBSDefaults.TASK_STATUS_IN_PROGRESS) =>
        new(id, 10, "Customer Portal", id, $"Task {id}", "Coding", status, Today.AddDays(-5), Today.AddDays(2), null, 8, 8);

    private static StaffProfileWorkAssignment[] Fixture() =>
    [
        Assignment(1) with { TaskId = 100, PlanEndDate = Today.AddDays(-1), ActualHours = 10 },
        Assignment(2, WBSDefaults.TASK_STATUS_NOT_STARTED) with { TaskId = 100, PhaseName = "Testing", PlannedHours = 4, ActualHours = null },
        Assignment(3, WBSDefaults.TASK_STATUS_COMPLETED) with { ActualEndDate = Today, ActualHours = 9, PlanEndDate = Today.AddDays(-1) },
        Assignment(4, WBSDefaults.TASK_STATUS_ON_HOLD) with { PlanEndDate = Today.AddDays(-1), PlannedHours = null, ActualHours = 2 },
        Assignment(5, WBSDefaults.TASK_STATUS_CANCELLED) with { PlannedHours = 0, ActualHours = 1 },
        Assignment(6, 255) with { PlannedHours = -2, ActualHours = -2 },
        Assignment(7, WBSDefaults.TASK_STATUS_COMPLETED) with { ActualEndDate = Today.AddMonths(-1), PlannedHours = 2, ActualHours = 2 }
    ];

    public static async Task RunAsync(Action<bool, string> check)
    {
        var repository = new WorkRepository { Work = Fixture() };
        foreach (var (identity, id) in new (string?, string?)[]
                 { (null, "42"), ("Test", null), ("Test", "invalid"), ("Test", "0"), ("Test", "-1") })
        {
            var result = await new StaffProfileWorkSummaryService(new WorkAuthentication(identity, id), repository).GetCurrentAsync();
            check(result.Assigned == 0 && repository.Calls == 0, "Invalid work-summary identity cannot read task assignments");
        }
        using var cancellation = new CancellationTokenSource();
        var service = new StaffProfileWorkSummaryService(new WorkAuthentication("Test", "42"), repository);
        await service.GetCurrentAsync(cancellation.Token);
        check(repository.Calls == 1 && repository.LastStaffId == 42 && repository.LastToken == cancellation.Token,
            "Work summary reads only the authenticated database staff ID and forwards cancellation");

        var work = Fixture();
        var summary = Calculate(work.Concat([work[0]]));
        check(summary.Assigned == 7 && summary.Open == 3 && summary.NotStarted == 1 && summary.InProgress == 1 &&
              summary.OnHold == 1 && summary.Completed == 2 && summary.Cancelled == 1 && summary.Unknown == 1,
            "Personal work counts distinct saved phase assignments, including separate phases of the same task");
        check(summary.HoursOverdue == 3 && summary.PastDue == 2,
            "WBS hour overruns include closed assignments while past-due dates apply only to open work");
        check(summary.Priority.Select(item => item.Assignment.DetailId).SequenceEqual([1, 4, 2]),
            "Priority snapshot orders past-due work first, then hour overruns, then upcoming due dates");
        check(summary.PlannedHours == 22 && summary.ActualHours == 24 && summary.PlannedHoursRecorded == 5 && summary.ActualHoursRecorded == 5,
            "Effort totals include valid recorded hours once and expose incomplete recording coverage");
        check(summary.CompletedThisMonth == 1 && summary.AsOfDate == Today,
            "Completed-this-month count uses saved completed status and actual completion date");

        var monthStart = new DateTime(2026, 10, 1);
        var completionDates = new DateTime?[] { monthStart.AddDays(-1), monthStart, Today.AddHours(23), Today.AddDays(1), null };
        var monthWork = completionDates.Select((date, index) => Assignment(index + 1, WBSDefaults.TASK_STATUS_COMPLETED) with { ActualEndDate = date })
            .Append(Assignment(99) with { ActualEndDate = monthStart });
        check(Calculate(monthWork, Today.AddHours(12)).CompletedThisMonth == 2,
            "Monthly completion includes the first day and today, excluding prior months, future dates and non-completed statuses");
        check(Calculate([Assignment(1) with { PlanEndDate = Today.AddHours(23) }]).PastDue == 0 &&
              Calculate([Assignment(1) with { PlanStartDate = default, PlanEndDate = Today.AddDays(-1) }]).PastDue == 0 &&
              Calculate([Assignment(1) with { PlanStartDate = Today, PlanEndDate = Today.AddDays(-1) }]).PastDue == 0,
            "Due today, missing dates and reversed planned dates do not inflate the past-due count");
        var future = Enumerable.Range(1, 8).Select(id => Assignment(id) with { PlanEndDate = Today.AddDays(id) }).ToArray();
        var futureSummary = Calculate(future);
        check(futureSummary.PriorityCount == 7 && futureSummary.Priority.Count == 5 &&
              futureSummary.Priority.Select(item => item.Assignment.DetailId).SequenceEqual([1, 2, 3, 4, 5]),
            "Priority window includes day seven, excludes day eight and shows the first five without losing its total count");
        check(Calculate([Assignment(1) with { PlanEndDate = Today }]).PriorityCount == 1 &&
              Calculate([Assignment(1) with { PlanEndDate = Today.AddDays(50), ActualHours = 9 }]).PriorityCount == 1,
            "Due-today and hour-overrun assignments enter the priority queue regardless of its upcoming window");
        var noHours = Calculate([Assignment(1) with { PlannedHours = null, ActualHours = -1 }]);
        var zeroHours = Calculate([Assignment(1) with { PlannedHours = 0, ActualHours = 0 }]);
        check(noHours.PlannedHours is null && noHours.ActualHours is null && noHours.HoursOverdue == 0 &&
              zeroHours.PlannedHours == 0 && zeroHours.ActualHours == 0 && zeroHours.PlannedHoursRecorded == 1,
            "Unrecorded or invalid hours remain unknown, while recorded zero hours remain valid");
        var empty = Calculate([]);
        check(empty.Assigned == 0 && empty.Open == 0 && empty.CompletedThisMonth == 0 && empty.PlannedHours is null && empty.Priority.Count == 0,
            "A staff member with no assigned phase work receives a clean empty summary");

        await CheckQueryAsync(check);
        await CheckRenderingAsync(check, summary);
    }

    private static async Task CheckQueryAsync(Action<bool, string> check)
    {
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=ProfileWorkQueryChecks;Integrated Security=True;TrustServerCertificate=True").Options);
        var createQuery = typeof(StaffProfileWorkRepository).GetMethod("CreateQuery", BindingFlags.Static | BindingFlags.NonPublic)!;
        var sql = ((IQueryable<StaffProfileWorkAssignment>)createQuery.Invoke(null, [db, 42])!).ToQueryString();
        check(sql.Contains("WHERE") && sql.Contains("[StaffId] =") && sql.Contains("42") && sql.Contains("[TaskDetails]") &&
              sql.Contains("[Projects]") && sql.Contains("[Tasks]"),
            "Work query translates to SQL and filters phase assignees before loading project and task data");
        check(!sql.Contains("[InternalReviewerId]") && !sql.Contains("[Staffs]") && !sql.Contains("[Password]") &&
              !sql.Contains("[IsActive]"), "Work query excludes reviewer-only and sensitive staff data while including inactive project history");
    }

    private static async Task CheckRenderingAsync(Action<bool, string> check, StaffProfileWorkSummary fixture)
    {
        var service = new PageWorkService { Summary = fixture };
        await using var services = new ServiceCollection().AddLogging().AddSingleton<Radzen.NotificationService>().AddSingleton<IStaffProfileWorkSummaryService>(service)
            .AddSingleton<IStaffProfileService, PageProfileService>()
            .AddSingleton<IStaffProfileProjectsService, ProfileProjectChecks.PageProjectsService>()
            .AddSingleton<IStaffProfilePhotoService, ProfilePhotoChecks.PagePhotoService>()
            .AddSingleton<IJSRuntime, HolidayTestJS>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        async Task<string> Render() => await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<MyProfile>()).ToHtmlString());

        var html = await Render();
        check(html.Contains("My Work Summary") && html.Contains("22 h") && html.Contains("24 h") && html.Contains("5 of 7 assignments") &&
              html.Contains("Overdue (hours)") && html.Contains("Past due (dates)") && html.Contains("Completed this month") &&
              html.Contains("href=\"/task-details\"") && html.Contains("My Projects") && html.Contains("Edit photo"),
            "Personal summary renders effort coverage, distinct attention metrics and links beside existing profile features");
        service.Summary = Calculate([Assignment(1) with { PlannedHours = null, ActualHours = null, TaskName = "<script>unsafe</script>" }]);
        html = await Render();
        check(html.Contains("Not recorded") && html.Contains("0 of 1 assignments") && !html.Contains("<script>"),
            "Summary rendering distinguishes missing effort and escapes assignment text");
        service.Summary = Calculate([]);
        html = await Render();
        check(html.Contains("No phase work assigned yet") && !html.Contains("Planned effort"), "Empty work data avoids misleading zero effort metrics");

        var pending = new TaskCompletionSource<StaffProfileWorkSummary>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Pending = pending.Task;
        var root = await renderer.Dispatcher.InvokeAsync(() => renderer.BeginRenderingComponent<ProfileWorkSummary>());
        html = await renderer.Dispatcher.InvokeAsync(root.ToHtmlString);
        check(html.Contains("Loading your work summary") && !html.Contains("Open assignments"), "Loading work data does not display provisional zero counts");
        pending.SetResult(fixture);
        await root.QuiescenceTask;
        service.Pending = null;
        service.Error = new InvalidOperationException("Sensitive database diagnostic");
        html = await Render();
        check(html.Contains("Could not load your work summary") && html.Contains("Try again") && html.Contains("Workspace details") &&
              html.Contains("My Projects") && html.Contains("Edit photo") && !html.Contains("Sensitive database diagnostic"),
            "Summary failure leaves the rest of the profile usable and hides diagnostics");
        await using var componentRenderer = new WorkRenderer(services);
        var failed = await componentRenderer.Dispatcher.InvokeAsync(componentRenderer.RenderWorkAsync);
        service.Error = null;
        service.Summary = fixture;
        await componentRenderer.Dispatcher.InvokeAsync(async () =>
        {
            await (Task)typeof(ProfileWorkSummary).GetMethod("LoadSummaryAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(failed, null)!;
        });
        check(!(bool)typeof(ProfileWorkSummary).GetField("hasError", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(failed)! &&
              ((StaffProfileWorkSummary)typeof(ProfileWorkSummary).GetField("summary", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(failed)!).Assigned == 7,
            "Retry restores the summary after a failed data load");

        html = await Render();
        var css = await File.ReadAllTextAsync("ProjectLens/Components/Features/Profile/Pages/MyProfile.razor.css") +
                  await File.ReadAllTextAsync("ProjectLens/Components/Features/Profile/Components/ProfileProjects.razor.css") +
                  await File.ReadAllTextAsync("ProjectLens/Components/Features/Profile/Components/ProfileWorkSummary.razor.css");
        var directory = Path.GetFullPath("artifacts/profile-stage5");
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "profile-preview.html"),
            "<!doctype html><html lang='en'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>" +
            "<title>Stage 5 | ProjectLens Profile</title><link href='https://fonts.googleapis.com/css2?family=Inter:wght@400;500;600;700&family=Material+Icons&display=swap' rel='stylesheet'>" +
            "<style>body{margin:0;padding:24px;background:#f6f8fc}*{box-sizing:border-box}@media(max-width:640px){body{padding:16px}}" + css +
            "</style></head><body>" + html + "</body></html>");
    }

    public sealed class PageWorkService : IStaffProfileWorkSummaryService
    {
        public StaffProfileWorkSummary Summary = new() { AsOfDate = DateTime.Today };
        public Exception? Error;
        public Task<StaffProfileWorkSummary>? Pending;
        public Task<StaffProfileWorkSummary> GetCurrentAsync(CancellationToken cancellationToken = default) =>
            Pending ?? (Error is null ? Task.FromResult(Summary) : Task.FromException<StaffProfileWorkSummary>(Error));
    }
    private sealed class WorkRepository : IStaffProfileWorkRepository
    {
        public IReadOnlyList<StaffProfileWorkAssignment> Work = [];
        public int Calls, LastStaffId;
        public CancellationToken LastToken;
        public Task<IReadOnlyList<StaffProfileWorkAssignment>> GetAssignedAsync(int staffId, CancellationToken cancellationToken = default)
        { Calls++; LastStaffId = staffId; LastToken = cancellationToken; return Task.FromResult(Work); }
    }
    private sealed class WorkAuthentication(string? identity, string? id) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(new ClaimsPrincipal(
            new ClaimsIdentity((id is null ? Array.Empty<Claim>() : [new Claim(ClaimTypes.NameIdentifier, id)])
                .Concat([new Claim("staff_id", "someone-else"), new Claim("team_id", "99")]), identity))));
    }
    private sealed class PageProfileService : IStaffProfileService
    {
        public Task<StaffProfile?> GetCurrentAsync(CancellationToken cancellationToken = default) => Task.FromResult<StaffProfile?>(
            new("Min Thant", "PL-0042", new(2024, 1, 15), null, "Engineering", "Platform Team", "Project Manager"));
    }
#pragma warning disable BL0006
    private sealed class WorkRenderer(IServiceProvider services) : Renderer(services, services.GetRequiredService<ILoggerFactory>())
    {
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
        protected override Task UpdateDisplayAsync(in RenderBatch batch) => Task.CompletedTask;
        protected override void HandleException(Exception exception) => throw new InvalidOperationException("Work summary rendering failed", exception);
        public async Task<ProfileWorkSummary> RenderWorkAsync()
        {
            var component = (ProfileWorkSummary)InstantiateComponent(typeof(ProfileWorkSummary));
            await RenderRootComponentAsync(AssignRootComponentId(component), ParameterView.Empty);
            return component;
        }
    }
#pragma warning restore BL0006
}
