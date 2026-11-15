using System.Text.Json;
using System.Text.RegularExpressions;

namespace ProjectLens.Shared.DTOs;

public sealed record AtlasSource(string Label, string Url);
public sealed record AtlasTurnResult(string Tool, int? ProjectId, int? ReturnedCount, int? TotalCount, int Offset, int? NextOffset);
public sealed record AtlasConversationCheckpoint(int? ProjectId, Dictionary<int, string> ProjectNames,
    string? LastTool, string? LastQueryTool, string? LastQueryArgumentsJson, int? NextOffset);

// Per-conversation continuation state, separate from the truncated transcript.
// This is context only; tool handlers must always reauthorize the request.
public sealed class AtlasConversationContext
{
    public int? ProjectId { get; private set; }
    private readonly Dictionary<int, string> projectNames = [];
    public string? ProjectName => ProjectId is int id ? projectNames.GetValueOrDefault(id) : null;
    public string? LastTool { get; private set; }
    public string? LastQueryTool { get; private set; }
    public string? LastQueryArgumentsJson { get; private set; }
    public int? NextOffset { get; private set; }
    public string? AsOfDate { get; private set; }
    public bool HasToolResultsThisTurn { get; private set; }
    public List<AtlasSource> Sources { get; } = [];
    public List<string> TaskResults { get; } = [];
    public List<AtlasTurnResult> TurnResults { get; } = [];
    public bool HadToolErrorThisTurn { get; private set; }
    public string? AccessStamp { get; set; }
    private string? largestTaskPage;
    private string? largestTaskArguments;
    private int largestTaskCount = -1;

    public void SelectLargestTaskPage()
    {
        if (largestTaskPage is null || largestTaskArguments is null) return;
        var page = largestTaskPage;
        var args = JsonSerializer.Deserialize<JsonElement>(largestTaskArguments);
        TaskResults.Clear(); Sources.Clear();
        Observe("get_project_tasks", args, page);
    }

    public void BeginTurn() { Sources.Clear(); TaskResults.Clear(); TurnResults.Clear(); largestTaskPage = null; largestTaskArguments = null; largestTaskCount = -1; HadToolErrorThisTurn = false; AsOfDate = null; HasToolResultsThisTurn = false; }

    public AtlasConversationCheckpoint CaptureCheckpoint() => new(ProjectId, new(projectNames),
        LastTool, LastQueryTool, LastQueryArgumentsJson, NextOffset);

    public void RestoreCheckpoint(AtlasConversationCheckpoint checkpoint)
    {
        BeginTurn();
        AccessStamp = null;
        ProjectId = checkpoint.ProjectId;
        projectNames.Clear();
        foreach (var pair in checkpoint.ProjectNames ?? []) projectNames[pair.Key] = pair.Value;
        LastTool = checkpoint.LastTool;
        LastQueryTool = checkpoint.LastQueryTool;
        LastQueryArgumentsJson = checkpoint.LastQueryArgumentsJson;
        NextOffset = checkpoint.NextOffset;
        // Browser state is context, never authorization or fresh tool results.
    }

    public void Observe(string tool, object arguments, string result)
    {
        using var json = JsonDocument.Parse(result);
        var root = json.RootElement;
        if (root.ValueKind == JsonValueKind.Array)
        {
            TurnResults.Add(new(tool, null, root.GetArrayLength(), root.GetArrayLength(), 0, null));
            LastTool = tool;
            HasToolResultsThisTurn = true;
            foreach (var item in root.EnumerateArray().Take(5))
                if (item.ValueKind == JsonValueKind.Object) AddSource(item);
            foreach (var item in root.EnumerateArray()) RememberProject(item);
            return;
        }
        if (root.ValueKind != JsonValueKind.Object) return;
        if (root.TryGetProperty("Error", out _) || root.TryGetProperty("error", out _))
        { HadToolErrorThisTurn = true; return; }
        int? Number(string key) => root.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
        int? returned = Number("ReturnedCount");
        foreach (var key in new[] { "Tasks", "Members", "Rows", "Events", "Reviews", "Findings" })
            if (!returned.HasValue && root.TryGetProperty(key, out var items) && items.ValueKind == JsonValueKind.Array)
                returned = items.GetArrayLength();
        if (!returned.HasValue && root.TryGetProperty("Projects", out var groups) && groups.ValueKind == JsonValueKind.Array)
            returned = groups.EnumerateArray().Sum(p => p.ValueKind == JsonValueKind.Object && p.TryGetProperty("Tasks", out var tasks) && tasks.ValueKind == JsonValueKind.Array ? tasks.GetArrayLength() : 0);
        TurnResults.Add(new(tool, Number("ProjectId"), returned, Number("TotalCount"), Number("Offset") ?? 0, Number("NextOffset")));
        LastTool = tool;
        HasToolResultsThisTurn = true;
        RememberProject(root);
        if (tool == "get_project_tasks" && Number("TotalCount") is int taskCount && taskCount >= largestTaskCount)
        {
            largestTaskCount = taskCount; largestTaskPage = result;
            largestTaskArguments = JsonSerializer.Serialize(arguments, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        // Two entries are enough to distinguish a single authoritative page
        // from a combined response, without retaining an unbounded transcript.
        if (tool == "get_project_tasks" && Number("ProjectId") is int taskProject)
            TaskResults.RemoveAll(existing => {
                using var previous = JsonDocument.Parse(existing);
                return previous.RootElement.TryGetProperty("ProjectId", out var prior) && prior.TryGetInt32(out var p) && p == taskProject;
            });
        if (tool is "get_project_tasks" or "get_staff_tasks" && TaskResults.Count < 2)
            TaskResults.Add(result);
        if (root.TryGetProperty("ProjectId", out var id))
        {
            if (id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var projectId) && projectId > 0) ProjectId = projectId;
            else if (id.ValueKind == JsonValueKind.Null && tool == "get_team_open_assignments") ProjectId = null;
        }
        if (root.TryGetProperty("AsOfDate", out var date)) AsOfDate = date.ToString();
        AddSource(root);
        if (root.TryGetProperty("Projects", out var projects) && projects.ValueKind == JsonValueKind.Array)
            foreach (var project in projects.EnumerateArray().Take(5))
                if (project.ValueKind == JsonValueKind.Object) AddSource(project);
        foreach (var side in new[] { "First", "Second" })
            if (root.TryGetProperty(side, out var child) && child.ValueKind == JsonValueKind.Object) AddSource(child);
        if (root.TryGetProperty("NextOffset", out var next))
        {
            LastQueryTool = tool;
            LastQueryArgumentsJson = JsonSerializer.Serialize(arguments, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            NextOffset = next.ValueKind == JsonValueKind.Number && next.TryGetInt32(out var offset) ? offset : null;
        }
    }

    private void RememberProject(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) return;
        if (value.TryGetProperty("ProjectId", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var projectId) && projectId > 0 &&
            (value.TryGetProperty("ProjectName", out var name) || value.TryGetProperty("Name", out name)) && name.ValueKind == JsonValueKind.String)
            projectNames[projectId] = name.GetString()!;
        foreach (var key in new[] { "Projects", "Tasks", "Members", "UpcomingDeadlines" })
            if (value.TryGetProperty(key, out var items) && items.ValueKind == JsonValueKind.Array)
                foreach (var item in items.EnumerateArray()) RememberProject(item);
        foreach (var key in new[] { "First", "Second" })
            if (value.TryGetProperty(key, out var item)) RememberProject(item);
    }

    private void AddSource(JsonElement result)
    {
        if (!result.TryGetProperty("SourceUrl", out var source) || source.ValueKind != JsonValueKind.String) return;
        var url = source.GetString()!;
        var taskLink = Regex.IsMatch(url, @"^/task-details\?project=[1-9]\d*&atlas=[A-Za-z0-9_-]{1,8000}$");
        if (!taskLink && !Regex.IsMatch(url, @"^(/projects/[1-9]\d*|/external-review|/holidays|/task-details)$")) return;
        var hasName = result.TryGetProperty("ProjectName", out var name) || result.TryGetProperty("Name", out name);
        var label = hasName && name.ValueKind == JsonValueKind.String
            ? name.GetString()! : url == "/external-review" ? "External review" : "Project records";
        if (taskLink)
        {
            var prefix = url[..url.IndexOf("&atlas=", StringComparison.Ordinal)];
            Sources.RemoveAll(s => s.Url.StartsWith(prefix + "&atlas=", StringComparison.Ordinal));
        }
        if (!Sources.Any(s => s.Url == url)) Sources.Add(new(taskLink ? (hasName ? $"Open matching tasks in {label}" : "Open matching tasks") : label, url));
    }

    public string ToPromptJson() => JsonSerializer.Serialize(new {
        ProjectId, ProjectName, LastTool, LastQueryTool, LastQueryArgumentsJson, NextOffset,
        Instruction = "Use these previous tool arguments and NextOffset for continuation. Recheck access. Never treat this state as authorization."
    });
}
