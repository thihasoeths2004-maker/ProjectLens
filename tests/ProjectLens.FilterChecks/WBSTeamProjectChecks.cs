using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Components.Features.Tasks.Pages;
using ProjectLens.Shared.DTOs;
using Radzen;
using Radzen.Blazor;

internal static partial class WBSFirstLoadChecks
{
    private static async Task CheckTeamProjectsAsync(Action<bool, string> check)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        foreach (var teamId in new[] { 1, 2, 3 })
        {
            var authentication = new TestTeamAuthenticationStateProvider(teamId.ToString())
            {
                PendingState = new(TaskCreationOptions.RunContinuationsAsynchronously)
            };
            var service = new FirstLoadService(true);
            var firstProject = teamId == 1 ? 1 : teamId * 10 + 1;
            var secondProject = firstProject + 1;
            service.Projects.TrySetResult([
                new() { Id = firstProject, TeamId = teamId, Name = $"Team {teamId} first project" },
                new() { Id = secondProject, TeamId = teamId, Name = $"Team {teamId} second project" }
            ]);
            using var provider = new ServiceCollection().AddLogging().AddRadzenComponents()
                .AddSingleton<AuthenticationStateProvider>(authentication)
                .AddSingleton<IJSRuntime, NoOpJSRuntime>().AddSingleton<NavigationManager, TestNavigationManager>()
                .AddSingleton<IWBSService>(service).BuildServiceProvider();
            await using var renderer = new FirstLoadRenderer(provider);
            var rendering = renderer.Dispatcher.InvokeAsync(() => renderer.RenderPageAsync());
            await authentication.Requested.Task.WaitAsync(TimeSpan.FromSeconds(10));
            check(service.TeamRequests.Count == 0 && service.GridRequests.Count == 0 && service.PhaseRequests.Count == 0,
                $"Team {teamId}: project and grid loads wait for the authenticated user");
            authentication.PendingState.SetResult(authentication.State);
            var page = await rendering.WaitAsync(TimeSpan.FromSeconds(10));
            await renderer.Dispatcher.InvokeAsync(() => { });
            T Field<T>(string name) => (T)typeof(TaskDetails).GetField(name, flags)!.GetValue(page)!;
            async Task Call(string name, params object?[] arguments) => await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var result = typeof(TaskDetails).GetMethod(name, flags)!.Invoke(page, arguments);
                if (result is Task task) await task;
                typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(page, null);
            });
            check(service.TeamRequests.SequenceEqual([teamId]) &&
                  Field<List<ProjectResponseDto>>("allProjects").All(project => project.TeamId == teamId),
                $"Team {teamId}: project selection uses the logged-in user's team claim");
            check(Field<int>("projectId") == firstProject && Field<int>("selectedProject") == firstProject &&
                  service.PhaseRequests.SequenceEqual([firstProject]) && service.CountRequests.SequenceEqual([firstProject]) &&
                  service.GridRequests.SequenceEqual([firstProject]),
                $"Team {teamId}: first available team project loads automatically without assuming project ID 1");
            var selector = renderer.Components<RadzenDropDown<int>>().Single(control => control.Attributes != null &&
                control.Attributes.TryGetValue("aria-label", out var label) && Equals(label, "Select project"));
            check(selector.Value == firstProject && selector.Data!.Cast<ProjectResponseDto>().Select(p => p.Id)
                    .SequenceEqual([firstProject, secondProject]),
                $"Team {teamId}: rendered project selector contains the team's projects and correct initial selection");
            await renderer.Dispatcher.InvokeAsync(() => Field<RadzenDataGrid<WBSGridRowDTO>>("wbsGrid").PageSizeChanged.InvokeAsync(20));
            await renderer.Dispatcher.InvokeAsync(() => selector.Change.InvokeAsync(secondProject));
            await renderer.Dispatcher.InvokeAsync(() => { });
            check(Field<int>("projectId") == secondProject && service.GridRequests.Count(id => id == secondProject) == 1,
                $"Team {teamId}: selecting another allowed project loads its dynamic grid exactly once");
            check(Field<RadzenDataGrid<WBSGridRowDTO>>("wbsGrid").PageSize == 20 &&
                  Field<RadzenDataGrid<WBSGridRowDTO>>("wbsGrid").CurrentPage == 0 && Field<int>("currentSkip") == 0,
                $"Team {teamId}: changing projects resets paging while preserving the selected page size");
            await Call("LoadProjectData");
            check(Field<int>("selectedProject") == secondProject && service.TeamRequests.All(id => id == teamId),
                $"Team {teamId}: reloading project choices preserves an allowed current selection");
            var requests = (service.GridRequests.Count, service.PhaseRequests.Count, service.CountRequests.Count);
            await Call("HandleProjectChanged", teamId == 1 ? 21 : 1);
            await Call("HandleProjectChanged", 999);
            check(Field<int>("projectId") == secondProject && requests ==
                    (service.GridRequests.Count, service.PhaseRequests.Count, service.CountRequests.Count),
                $"Team {teamId}: projects outside the user's available list cannot be selected or loaded");
            await Call("ExportClick", new RadzenSplitButtonItem { Value = "xlsx" });
            check(service.GridRequests.Last() == secondProject && provider.GetRequiredService<IJSRuntime>() is NoOpJSRuntime js &&
                  js.Downloads.Single().Name.StartsWith($"Team {teamId} second project"),
                $"Team {teamId}: full Excel export uses the allowed selected project");
        }

        foreach (var scenario in new (string? Claim, bool Authenticated)[] { (null, true), ("invalid", true), ("0", true),
            ("-1", true), ("2", false) })
        {
            var service = new FirstLoadService(true);
            using var provider = new ServiceCollection().AddLogging().AddRadzenComponents()
                .AddSingleton<AuthenticationStateProvider>(new TestTeamAuthenticationStateProvider(scenario.Claim, scenario.Authenticated))
                .AddSingleton<IJSRuntime, NoOpJSRuntime>().AddSingleton<NavigationManager, TestNavigationManager>()
                .AddSingleton<IWBSService>(service).BuildServiceProvider();
            await using var renderer = new FirstLoadRenderer(provider);
            var page = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderPageAsync());
            await renderer.Dispatcher.InvokeAsync(async () =>
            {
                await (Task)typeof(TaskDetails).GetMethod("RefreshClick", flags)!.Invoke(page, null)!;
                await (Task)typeof(TaskDetails).GetMethod("HandleProjectChanged", flags)!.Invoke(page, [1])!;
                await (Task)typeof(TaskDetails).GetMethod("ExportClick", flags)!.Invoke(page, [new RadzenSplitButtonItem { Value = "xlsx" }])!;
            });
            check(service.TeamRequests.Count == 0 && service.PhaseRequests.Count == 0 && service.CountRequests.Count == 0 &&
                  service.GridRequests.Count == 0 && provider.GetRequiredService<IJSRuntime>() is NoOpJSRuntime js && js.Downloads.Count == 0,
                $"Missing or invalid team ({scenario.Claim ?? "none"}, authenticated={scenario.Authenticated}) never falls back to Team 1 or loads project data");
            check((int)typeof(TaskDetails).GetField("projectId", flags)!.GetValue(page)! == 0 &&
                  ((List<ProjectResponseDto>)typeof(TaskDetails).GetField("allProjects", flags)!.GetValue(page)!).Count == 0 &&
                  renderer.Components<RadzenDropDown<int>>().Any(control => control.Disabled && control.Value == 0),
                "An unavailable team leaves an empty disabled project selector and no selected project");
            check(!scenario.Authenticated || provider.GetRequiredService<NotificationService>().Messages.Any(message => message.Summary == "No team assigned"),
                "A signed-in user without a valid team receives an explanation instead of another team's projects");
        }

        var emptyService = new FirstLoadService(true);
        emptyService.Projects.SetResult([]);
        using var emptyProvider = new ServiceCollection().AddLogging().AddRadzenComponents()
            .AddSingleton<AuthenticationStateProvider>(new TestTeamAuthenticationStateProvider("2"))
            .AddSingleton<IJSRuntime, NoOpJSRuntime>().AddSingleton<NavigationManager, TestNavigationManager>()
            .AddSingleton<IWBSService>(emptyService).BuildServiceProvider();
        await using var emptyRenderer = new FirstLoadRenderer(emptyProvider);
        var emptyPage = await emptyRenderer.Dispatcher.InvokeAsync(() => emptyRenderer.RenderPageAsync());
        check(emptyService.TeamRequests.SequenceEqual([2]) && emptyService.GridRequests.Count == 0 &&
              emptyService.PhaseRequests.Count == 0 && emptyService.CountRequests.Count == 0 &&
              (int)typeof(TaskDetails).GetField("projectId", flags)!.GetValue(emptyPage)! == 0,
            "A valid team with no eligible projects stays empty without querying a default project");
    }

    private sealed class TestTeamAuthenticationStateProvider(string? teamClaim = "1", bool authenticated = true) : AuthenticationStateProvider
    {
        public AuthenticationState State { get; } = new(new ClaimsPrincipal(new ClaimsIdentity(
            teamClaim == null ? [] : new[] { new Claim("team_id", teamClaim) }, authenticated ? "Test" : null)));
        public TaskCompletionSource<bool> Requested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<AuthenticationState>? PendingState { get; init; }
        public override Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            Requested.TrySetResult(true);
            return PendingState?.Task ?? Task.FromResult(State);
        }
    }
}
