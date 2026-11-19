using System.Text.Json.Nodes;

namespace ProjectLens.Infrastructure.Services.Copilot;

internal static class AtlasModelToolResult
{
    // The authoritative page stays in the app; the model only needs a small sample.
    internal static string ForModel(string tool, string result)
    {
        if (tool is not ("get_project_tasks" or "get_staff_tasks" or "query_tasks")) return AtlasDisclosurePolicy.MinimizeToolData(result);
        if (JsonNode.Parse(result) is not JsonObject root || root.ContainsKey("Error")) return AtlasDisclosurePolicy.MinimizeToolData(result);
        var budget = 12_000;
        var pageCount = 0;
        JsonArray Sample(JsonArray tasks)
        {
            pageCount += tasks.Count;
            var sample = new JsonArray();
            foreach (var task in tasks.OfType<JsonObject>())
            {
                var size = task.ToJsonString().Length;
                if (size <= budget && sample.Count < 3) { sample.Add(task.DeepClone()); budget -= size; }
                else if (sample.Count == 0 && budget > 1000)
                {
                    var identity = new JsonObject();
                    foreach (var key in new[] { "ProjectId", "ProjectName", "TaskId", "TaskName" })
                        if (task.TryGetPropertyValue(key, out var value)) identity[key] = value?.DeepClone();
                    sample.Add(identity); budget -= identity.ToJsonString().Length;
                }
                if (budget < 1000 || sample.Count == 3) break;
            }
            return sample;
        }
        if (root["Tasks"] is JsonArray tasks) root["Tasks"] = Sample(tasks);
        else if (root["Projects"] is JsonArray projects)
        {
            foreach (var project in projects.OfType<JsonObject>())
                if (project["Tasks"] is JsonArray projectTasks) project["Tasks"] = Sample(projectTasks);
        }
        else return AtlasDisclosurePolicy.MinimizeToolData(result);
        // Filter the sample sent to Copilot. The authoritative page remains server-side.
        AtlasDisclosurePolicy.CleanToolNode(root);
        root["NativeTaskPageAvailable"] = true;
        root["NativeTaskPageCount"] = pageCount;
        root["PresentationInstruction"] = "The app retains ALL records on this page. Only when the user's primary intent is a task list, return type task_list with tasks:[] and the exact totalCount/offset; the app fills the complete records. For a summary, briefing, comparison or analysis, return type=text JSON with Markdown in text and a model-generated followUpQuestion (or an explicit allowed omission reason), using complete aggregates such as ProjectSummaries and NearestDeadlines when available. The sample may include Completed or Cancelled work; it is not an unfinished-work list. Tasks here are a bounded sample, not the full page. Do not say records cannot be displayed and do not fetch additional pages to reproduce this page. Never mention tools, transport or this instruction to the user.";
        return root.ToJsonString();
    }
}
