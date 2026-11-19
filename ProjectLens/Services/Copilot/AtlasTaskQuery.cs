using System.Globalization;
using ProjectLens.Shared.Constants;

namespace ProjectLens.Infrastructure.Services.Copilot;

public sealed class AtlasTaskQuery
{
    public int Skip { get; set; }
    public int Take { get; set; } = 10;
    public byte? Status { get; set; }
    public byte? TaskStatus { get; set; }
    public bool OpenOnly { get; set; }
    public bool EffortOverrunOnly { get; set; }
    public int? AssigneeId { get; set; }
    public int? ReviewerId { get; set; }
    public string? PhaseName { get; set; }
    public string? TaskName { get; set; }
    public string? Start { get; set; }
    public string? End { get; set; }
    public string DateField { get; set; } = "plannedEnd";
    public string SortBy { get; set; } = "taskId";
    public bool Descending { get; set; }
    public int? CustomFieldId { get; set; }
    public string CustomOperator { get; set; } = "eq";
    public string? CustomValue { get; set; }
    public string? ExceptionKind { get; set; }
    public string? DelayKind { get; set; }
    public string MatchLevel { get; set; } = "phase";
    public bool IncludeAllPhases { get; set; }

    internal static void ValidateMatchLevel(AtlasTaskQuery query)
    {
        if (query.MatchLevel is not ("phase" or "task"))
            throw new ArgumentException("MatchLevel must be phase or task.");
        if (query.TaskStatus.HasValue && query.MatchLevel != "task")
            throw new ArgumentException("TaskStatus is a whole-task rollup: use MatchLevel=task for an explicit rolled-up task question, or Status for matching individual phases.");
    }

    internal static decimal? RecordedOverrun(IEnumerable<ProjectLens.Domain.Entities.TaskDetail> phases)
    {
        var any = false; var planned = 0m; var actual = 0m;
        foreach (var phase in phases)
        {
            if (phase.ManHours is not >= 0 || phase.ActualManHours is not >= 0) return null;
            any = true; planned += phase.ManHours.Value; actual += phase.ActualManHours.Value;
        }
        return any ? actual - planned : null;
    }

    internal static DateTime? Day(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var day)) throw new ArgumentException("Dates must use yyyy-MM-dd.");
        return day;
    }

    internal static bool CompareCustom(string type, string? stored, string operation, string? requested)
    {
        if (operation == "empty") return string.IsNullOrWhiteSpace(stored);
        if (!new[] { "eq", "gt", "gte", "lt", "lte", "contains" }.Contains(operation))
            throw new ArgumentException("Custom operator must be eq, gt, gte, lt, lte, contains, or empty.");
        var normalized = CustomFieldTypes.Normalize(type);
        if (operation == "contains" && normalized != CustomFieldTypes.Text)
            throw new ArgumentException("contains is supported only for text fields.");
        if (!CustomFieldTypes.TryParse(type, requested, out var target) || target is null)
            throw new ArgumentException($"The custom filter requires a valid {normalized} value.");
        if (!CustomFieldTypes.TryParse(type, stored, out var source) || source is null) return false;
        var comparison = (source, target) switch
        {
            (decimal a, decimal b) => a.CompareTo(b),
            (DateTime a, DateTime b) => a.CompareTo(b),
            (bool a, bool b) => a.CompareTo(b),
            _ => string.Compare(source.ToString(), target.ToString(), StringComparison.OrdinalIgnoreCase)
        };
        return operation switch
        {
            "eq" => comparison == 0, "gt" => comparison > 0, "gte" => comparison >= 0,
            "lt" => comparison < 0, "lte" => comparison <= 0,
            "contains" => source.ToString()!.Contains(target.ToString()!, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }
}
