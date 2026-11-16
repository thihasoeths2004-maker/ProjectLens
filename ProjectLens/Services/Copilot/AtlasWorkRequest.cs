namespace ProjectLens.Infrastructure.Services.Copilot;

// Controlled business query options; no SQL, arbitrary field paths or code.
public class AtlasWorkRequest
{
    public string Scope { get; set; } = "me";
    public int[] ProjectIds { get; set; } = [];
    public AtlasTaskQuery Filter { get; set; } = new();
}

public sealed class AtlasWorkAnalysis : AtlasWorkRequest
{
    public string GroupBy { get; set; } = "project";
    public string Metric { get; set; } = "taskCount";
    public bool Descending { get; set; } = true;
}
