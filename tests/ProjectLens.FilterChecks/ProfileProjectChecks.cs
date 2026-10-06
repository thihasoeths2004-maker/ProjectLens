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
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Services;

internal static class ProfileProjectChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var repository = new ProjectsRepository();
        foreach (var (identity, id) in new (string?, string?)[]
                 { (null, "42"), ("Test", null), ("Test", "invalid"), ("Test", "0"), ("Test", "-1") })
        {
            var service = new StaffProfileProjectsService(new ProjectsAuthentication(identity, id), repository);
            check((await service.GetCurrentAsync()).Count == 0 && repository.Calls == 0,
                "Invalid project identity cannot read assignments");
        }

        var today = new DateOnly(2026, 10, 7);
        StaffProfileProject Project(int id, string name, DateOnly start, DateOnly? end = null, bool active = true) =>
            new(id, name, "Platform Team", active, new(2026, 1, 1), new(2026, 12, 31), start, end);
        var current = Project(1, "Current project", today.AddDays(-10), today);
        var future = current with { AssignmentStartDate = today.AddDays(10), AssignmentEndDate = null };
        var ended = current with { AssignmentStartDate = today.AddDays(-20), AssignmentEndDate = today.AddDays(-1) };
        var laterFuture = Project(2, "Upcoming project", today.AddDays(30));
        var nearestFuture = laterFuture with { AssignmentStartDate = today.AddDays(5) };
        var oldHistory = Project(3, "Inactive project", today.AddDays(-40), today.AddDays(-30), false);
        var latestHistory = oldHistory with { AssignmentStartDate = today.AddDays(-20), AssignmentEndDate = today.AddDays(-10) };
        repository.Assignments = [new(1, current), new(2, future), new(3, ended), new(4, laterFuture),
            new(5, nearestFuture), new(6, oldHistory), new(7, latestHistory)];
        var summarize = typeof(StaffProfileProjectsService).GetMethod("Summarize", BindingFlags.Static | BindingFlags.NonPublic)!;
        var result = (IReadOnlyList<StaffProfileProject>)summarize.Invoke(null, [repository.Assignments, today])!;
        check(result.Count == 3 && result[0] == current && result[1] == nearestFuture && result[2] == latestHistory,
            "Duplicate assignment periods produce one card per project, preferring current, nearest future or latest past periods");
        check(current.AssignmentStatus(today) == ProfileAssignmentStatus.Current &&
              (current with { AssignmentStartDate = today, AssignmentEndDate = today }).AssignmentStatus(today) == ProfileAssignmentStatus.Current,
            "Assignment start and end dates include today");
        check(future.AssignmentStatus(today) == ProfileAssignmentStatus.Upcoming && ended.AssignmentStatus(today) == ProfileAssignmentStatus.Ended &&
              (current with { AssignmentEndDate = null }).AssignmentStatus(today) == ProfileAssignmentStatus.Current,
            "Upcoming, ended and open-ended periods are distinct from project Active/Inactive status");
        check((current with { AssignmentStartDate = default }).AssignmentStatus(today) == ProfileAssignmentStatus.Unknown &&
              (current with { AssignmentEndDate = today.AddDays(-100) }).AssignmentStatus(today) == ProfileAssignmentStatus.Unknown,
            "Missing or invalid assignment dates do not imply a current assignment");

        using var cancellation = new CancellationTokenSource();
        await new StaffProfileProjectsService(new ProjectsAuthentication("Test", "42"), repository).GetCurrentAsync(cancellation.Token);
        check(repository.Calls == 1 && repository.LastStaffId == 42 && repository.LastToken == cancellation.Token,
            "Project lookup uses the authenticated database staff ID, ignoring unrelated staff and team claims");
        repository.Assignments = [];
        check((await new StaffProfileProjectsService(new ProjectsAuthentication("Test", "42"), repository).GetCurrentAsync()).Count == 0,
            "A staff member without assignments receives an empty project list");

        await CheckQueryAsync(check);
        await CheckPageAsync(check);
    }

    private static async Task CheckQueryAsync(Action<bool, string> check)
    {
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=ProfileQueryChecks;Integrated Security=True;TrustServerCertificate=True").Options);
        var createQuery = typeof(StaffProfileProjectsRepository).GetMethod("CreateQuery", BindingFlags.Static | BindingFlags.NonPublic)!;
        var query = (IQueryable<StaffProfileProjectAssignment>)createQuery.Invoke(null, [db, 42])!;
        var sql = query.ToQueryString();
        check(sql.Contains("WHERE") && sql.Contains("[StaffId] =") && sql.Contains("42") && sql.Contains("[Projects]") && sql.Contains("[Teams]"),
            "The actual EF query translates to SQL and filters staff assignments before loading project data");
        check(!sql.Contains("[Password]") && !sql.Contains("[NRC]") && !sql.Contains("[BtithDay]") && !sql.Contains("[Staffs]"),
            "Project queries never load personal staff data");
        check(!db.Database.HasPendingModelChanges() && db.Database.GetMigrations().Count() == 2 &&
              typeof(Staff).GetProperty("WorkEmail") is null && typeof(Staff).GetProperty("Biography") is null &&
              typeof(Staff).GetProperty("WorkingHoursStart") is null && typeof(Staff).GetProperty("WorkingHoursEnd") is null,
            "Stage 3 Staff fields and migration are removed; the original database model remains intact");
    }

    private static async Task CheckPageAsync(Action<bool, string> check)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var service = new PageProjectsService
        {
            Projects = Enumerable.Range(1, 7).Select(id => new StaffProfileProject(id, $"Assigned project {id}", "Platform Team", id <= 6,
                today.AddMonths(-1), today.AddMonths(1), today.AddDays(-5), id == 7 ? today.AddDays(-1) : null)).ToArray()
        };
        await using var services = new ServiceCollection().AddLogging().AddSingleton<Radzen.NotificationService>().AddSingleton<IStaffProfileProjectsService>(service)
            .AddSingleton<IStaffProfileWorkSummaryService, ProfileWorkChecks.PageWorkService>()
            .AddSingleton<IStaffProfileService, PageProfileService>()
            .AddSingleton<IStaffProfilePhotoService, ProfilePhotoChecks.PagePhotoService>()
            .AddSingleton<IJSRuntime, HolidayTestJS>().BuildServiceProvider();
        await using var htmlRenderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        async Task<string> Render() => await htmlRenderer.Dispatcher.InvokeAsync(async () =>
            (await htmlRenderer.RenderComponentAsync<MyProfile>()).ToHtmlString());
        var html = await Render();
        check(html.Contains("My Projects") && html.Contains("7 assigned") && html.Contains("Assigned project 1") &&
              html.Contains("Platform Team") && html.Contains("Planned dates") && html.Contains("Your assignment") && html.Contains("Ongoing") &&
              html.Contains("href=\"/projects/1\"") && html.Contains("Page 1 of 2") && !html.Contains("Assigned project 6"),
            "Profile shows real assigned project fields and project links, with five cards per page");
        check(!html.Contains("About &amp; availability") && !html.Contains("Work email") && !html.Contains("Working hours") && !html.Contains("Edit details"),
            "The deferred Stage 3 card is no longer rendered");

        await using var renderer = new ProjectsRenderer(services);
        var component = await renderer.Dispatcher.InvokeAsync(renderer.RenderProjectsAsync);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        T Field<T>(string name) => (T)typeof(ProfileProjects).GetField(name, flags)!.GetValue(component)!;
        T Property<T>(string name) => (T)typeof(ProfileProjects).GetProperty(name, flags)!.GetValue(component)!;
        async Task Call(string name, params object?[] args) => await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = typeof(ProfileProjects).GetMethod(name, flags)!.Invoke(component, args);
            if (result is Task task) await task;
            typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(component, null);
        });
        var calls = service.Calls;
        await Call("PreviousPage");
        await Call("NextPage");
        await Call("NextPage");
        check(Field<int>("pageIndex") == 1 && Property<IEnumerable<StaffProfileProject>>("VisibleProjects").Select(p => p.ProjectId).SequenceEqual([6, 7]),
            "Pagination stays within bounds and reveals remaining assigned projects");
        var filterType = typeof(ProfileProjects).GetNestedType("ProjectFilter", BindingFlags.NonPublic)!;
        await Call("SelectFilter", Enum.Parse(filterType, "Inactive"));
        check(Field<int>("pageIndex") == 0 && Property<IEnumerable<StaffProfileProject>>("VisibleProjects").Single().ProjectId == 7,
            "Switching status filter resets pagination and retains inactive project history");
        await Call("SelectFilter", Enum.Parse(filterType, "Active"));
        check(Property<List<StaffProfileProject>>("FilteredProjects").Count == 6 && service.Calls == calls,
            "Filtering and paging use the loaded personal project list without new data reads");

        service.Projects = [];
        html = await Render();
        check(html.Contains("No projects assigned yet") && !html.Contains("href=\"/projects/"),
            "Staff without assignments see a helpful empty state");
        service.Error = new InvalidOperationException("Sensitive database diagnostic");
        html = await Render();
        check(html.Contains("Could not load your projects") && html.Contains("Try again") && html.Contains("Min Thant") &&
              html.Contains("Workspace details") && html.Contains("Edit photo") && !html.Contains("Sensitive database diagnostic"),
            "A project failure leaves staff details and photo editing usable without exposing diagnostics");
        var failed = await renderer.Dispatcher.InvokeAsync(renderer.RenderProjectsAsync);
        service.Error = null;
        service.Projects = [new(10, "<script>unsafe</script>", null, false, default, default, default, null)];
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            await (Task)typeof(ProfileProjects).GetMethod("LoadProjectsAsync", flags)!.Invoke(failed, null)!;
            typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(failed, null);
        });
        check(!(bool)typeof(ProfileProjects).GetField("hasError", flags)!.GetValue(failed)!, "Retry recovers the projects section from a load failure");
        html = await Render();
        check(html.Contains("Team not recorded") && html.Contains("Not recorded") && html.Contains("Dates not recorded") &&
              !html.Contains("0001") && !html.Contains("<script>"), "Missing dates and teams have fallbacks and project names are escaped");

        service.Projects = [new(1, "Customer Portal", "Platform Team", true, today.AddDays(-30), today.AddDays(60), today.AddDays(-10), null),
            new(2, "Operations Dashboard", "Product Team", true, today.AddDays(10), today.AddDays(90), today.AddDays(10), null),
            new(3, "Reporting Upgrade", "Platform Team", false, today.AddDays(-90), today.AddDays(-10), today.AddDays(-90), today.AddDays(-10))];
        html = await Render();
        var directory = Path.GetFullPath("artifacts/profile-stage4");
        Directory.CreateDirectory(directory);
        var css = await File.ReadAllTextAsync("ProjectLens/Components/Features/Profile/Pages/MyProfile.razor.css") +
                  await File.ReadAllTextAsync("ProjectLens/Components/Features/Profile/Components/ProfileProjects.razor.css");
        await File.WriteAllTextAsync(Path.Combine(directory, "profile-preview.html"),
            "<!doctype html><html lang='en'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>" +
            "<title>Stage 4 | ProjectLens Profile</title><link href='https://fonts.googleapis.com/css2?family=Inter:wght@400;500;600;700&family=Material+Icons&display=swap' rel='stylesheet'>" +
            "<style>body{margin:0;padding:24px;background:#f6f8fc}*{box-sizing:border-box}@media(max-width:640px){body{padding:16px}}" + css +
            "</style></head><body>" + html + "</body></html>");
    }

    public sealed class PageProjectsService : IStaffProfileProjectsService
    {
        public IReadOnlyList<StaffProfileProject> Projects = [];
        public Exception? Error;
        public int Calls;
        public Task<IReadOnlyList<StaffProfileProject>> GetCurrentAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Error is null ? Task.FromResult(Projects) : Task.FromException<IReadOnlyList<StaffProfileProject>>(Error);
        }
    }
    private sealed class ProjectsRepository : IStaffProfileProjectsRepository
    {
        public IReadOnlyList<StaffProfileProjectAssignment> Assignments = [];
        public int Calls, LastStaffId;
        public CancellationToken LastToken;
        public Task<IReadOnlyList<StaffProfileProjectAssignment>> GetAssignedAsync(int staffId, CancellationToken cancellationToken = default)
        { Calls++; LastStaffId = staffId; LastToken = cancellationToken; return Task.FromResult(Assignments); }
    }
    private sealed class ProjectsAuthentication(string? identity, string? id) : AuthenticationStateProvider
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
    private sealed class ProjectsRenderer(IServiceProvider services) : Renderer(services, services.GetRequiredService<ILoggerFactory>())
    {
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
        protected override Task UpdateDisplayAsync(in RenderBatch batch) => Task.CompletedTask;
        protected override void HandleException(Exception exception) => throw new InvalidOperationException("Project section rendering failed", exception);
        public async Task<ProfileProjects> RenderProjectsAsync()
        {
            var component = (ProfileProjects)InstantiateComponent(typeof(ProfileProjects));
            await RenderRootComponentAsync(AssignRootComponentId(component), ParameterView.Empty);
            return component;
        }
    }
#pragma warning restore BL0006
}
