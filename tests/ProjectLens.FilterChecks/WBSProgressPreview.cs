using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using ProjectLens.Components.Features.Tasks.Components;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using Radzen;
using Radzen.Blazor;

internal static class WBSProgressPreview
{
    public static async Task WriteAsync()
    {
        var today = new DateTime(2026, 10, 7);
        var data = new WBSGridDataDTO
        {
            Phases =
            [new() { PhaseId = 1, ProjectPhaseId = 101, Name = "Development" },
             new() { PhaseId = 2, ProjectPhaseId = 202, Name = "Testing" },
             new() { PhaseId = 3, ProjectPhaseId = 303, Name = "Additional review" }]
        };
        data.Rows = Enumerable.Range(0, 5).Select(index => new WBSGridRowDTO
        {
            TaskId = index + 1,
            Phases = data.Phases.Select((phase, phaseIndex) => new WBSTaskDetailDTO
            {
                TaskDetialId = phaseIndex < 2 ? 100 + index * 10 + phaseIndex : null,
                ProjectPhaseId = phase.ProjectPhaseId, TaskStatus = (byte)index,
                PlanStartDate = today.AddDays(-2), PlanEndDate = today.AddDays(-1),
                PlanManHour = 8, ActualManHour = 10,
                ActualStartDate = index is 1 or 2 ? today.AddDays(-2) : null,
                ActualEndDate = index == 2 ? today : null
            }).ToList()
        }).ToList();
        using var provider = new ServiceCollection().AddLogging().AddRadzenComponents()
            .AddSingleton<IJSRuntime, PreviewJSRuntime>().AddSingleton<NavigationManager, PreviewNavigation>()
            .BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        foreach (var byPhase in new[] { false, true })
        {
            var html = await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var component = await renderer.RenderComponentAsync<ProgressPreviewComponent>(ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(WBSProgressSummary.Summary)] = WBSProgressCalculator.Calculate(data, today),
                    [nameof(WBSProgressSummary.HasProject)] = true,
                    [nameof(ProgressPreviewComponent.ByPhase)] = byPhase
                }));
                return component.ToHtmlString();
            });
            var destination = Path.Combine(AppContext.BaseDirectory, byPhase ? "progress-phase-preview.html" : "progress-overall-preview.html");
            await File.WriteAllTextAsync(destination, html);
            Console.WriteLine(destination);
        }

        var statusHtml = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var badges = new List<string>();
            for (var status = 0; status <= 5; status++)
            {
                var badge = await renderer.RenderComponentAsync<StatusBadge>(ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(StatusBadge.Status)] = status
                }));
                badges.Add(badge.ToHtmlString());
            }
            foreach (var phase in new[] { true, false })
            {
                var button = await renderer.RenderComponentAsync<RadzenButton>(ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(RadzenButton.Icon)] = phase ? "layers_clear" : "delete_outline",
                    [nameof(RadzenButton.Size)] = ButtonSize.Small,
                    [nameof(RadzenButton.ButtonStyle)] = phase ? ButtonStyle.Warning : ButtonStyle.Danger,
                    [nameof(RadzenButton.Variant)] = Variant.Flat,
                    [nameof(RadzenButton.Attributes)] = new Dictionary<string, object>
                    {
                        ["class"] = phase ? "wbs-phase-remove" : "",
                        ["aria-label"] = phase ? "Remove phase" : "Remove task"
                    }
                }));
                badges.Add(button.ToHtmlString());
            }
            return string.Join(" ", badges);
        });
        await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, "progress-status-preview.html"), statusHtml);
        foreach (var category in new[] { "completed", "overdue" })
        {
            var helpHtml = await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var root = await renderer.RenderComponentAsync<StatusHelpPreview>(ParameterView.FromDictionary(
                    new Dictionary<string, object?> { [nameof(StatusHelpPreview.Category)] = category }));
                await (Task)typeof(WBSProgressStatusInfo).GetMethod("ToggleInfo", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(StatusHelpPreview.Info, null)!;
                return root.ToHtmlString();
            });
            await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, $"progress-help-{category}-preview.html"), helpHtml);
        }
    }

    public sealed class ProgressPreviewComponent : WBSProgressSummary
    {
        [Parameter] public bool ByPhase { get; set; }
        protected override void OnInitialized()
        {
            base.OnInitialized();
            typeof(WBSProgressSummary).GetField("selectedTab", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(this, ByPhase ? 1 : 0);
        }
    }
    public sealed class StatusHelpPreview : ComponentBase
    {
        [Parameter] public string Category { get; set; } = "completed";
        public static WBSProgressStatusInfo? Info { get; private set; }
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<WBSProgressStatusInfo>(0);
            builder.AddAttribute(1, "Category", $"is-{Category}");
            builder.AddAttribute(2, "Label", Category == "overdue" ? "Overdue" : "Completed");
            builder.AddAttribute(3, "Icon", Category == "overdue" ? "warning_amber" : "check_circle");
            builder.AddComponentReferenceCapture(4, component => Info = (WBSProgressStatusInfo)component);
            builder.CloseComponent();
        }
    }
    private sealed class PreviewJSRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult(default(TValue)!);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
    }
    private sealed class PreviewNavigation : NavigationManager
    {
        public PreviewNavigation() => Initialize("http://localhost/", "http://localhost/task-details");
        protected override void NavigateToCore(string uri, bool forceLoad) => throw new NotSupportedException();
    }
}
