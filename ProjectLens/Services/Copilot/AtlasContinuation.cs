using System.Text.Json;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Infrastructure.Services.Copilot;

internal static class AtlasContinuation
{
    // Browser checkpoints can predate the consolidated registry. Translate their
    // query shape; the new service still reauthorizes every reference and filter.
    internal static void Upgrade(AtlasConversationContext? context)
    {
        if (context?.LastQueryTool is not ("get_project_tasks" or "get_staff_tasks" or
            "get_my_effort_overruns" or "get_task_exceptions" or "get_team_open_assignments")) return;
        var checkpoint = context.CaptureCheckpoint();
        var stamp = context.AccessStamp;
        try
        {
            using var json = JsonDocument.Parse(checkpoint.LastQueryArgumentsJson ?? "{}");
            var root = json.RootElement;
            int Number(string key, int fallback = 0) => root.TryGetProperty(key, out var value) &&
                value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : fallback;
            var filter = root.TryGetProperty("query", out var query)
                ? JsonSerializer.Deserialize<AtlasTaskQuery>(query.GetRawText(), new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? new()
                : new AtlasTaskQuery { Skip = Number("skip"), Take = Number("take", 10) };
            var project = Number("projectId");
            AtlasWorkRequest request = new() { Scope = "accessible", ProjectIds = project > 0 ? [project] : [], Filter = filter };
            var tool = "query_tasks";
            switch (checkpoint.LastQueryTool)
            {
                case "get_staff_tasks":
                    if (Number("staffId") <= 0) throw new JsonException();
                    filter.AssigneeId = Number("staffId"); break;
                case "get_task_exceptions":
                    filter.ExceptionKind = root.TryGetProperty("kind", out var kind) ? kind.GetString() : null; break;
                case "get_my_effort_overruns":
                    request = new AtlasWorkAnalysis { Scope = "me", ProjectIds = request.ProjectIds, Filter = filter, GroupBy = "task", Metric = "overrunHours" };
                    tool = "analyze_work"; break;
                case "get_team_open_assignments":
                    request = new AtlasWorkAnalysis { Scope = "team", ProjectIds = request.ProjectIds, Filter = filter, GroupBy = "member", Metric = "openTaskCount" };
                    tool = "analyze_work"; break;
            }
            // Serialize the runtime type so analysis grouping/metric are retained.
            var args = "{\"query\":" + JsonSerializer.Serialize(request, request.GetType(), new JsonSerializerOptions(JsonSerializerDefaults.Web)) + "}";
            context.RestoreCheckpoint(checkpoint with { LastTool = tool, LastQueryTool = tool, LastQueryArgumentsJson = args });
        }
        catch (JsonException)
        {
            context.RestoreCheckpoint(checkpoint with { LastTool = null, LastQueryTool = null, LastQueryArgumentsJson = null, NextOffset = null });
        }
        context.AccessStamp = stamp;
    }
}
