namespace ProjectLens.Shared.Constants;

public enum AuditHistoryCategory { All, Timeline, Status, Name, Members, Phases, Lifecycle }
public enum AuditHistoryAction { All, Create, Update, Delete }

public static class AuditHistoryFilters
{
    public static string[] GetEntities(AuditHistoryCategory category) => category switch
    {
        AuditHistoryCategory.All => ["Project", "ProjectPhase", "ProjectPhaseCustomField", "MemberAssignedProject"],
        AuditHistoryCategory.Timeline or AuditHistoryCategory.Status or AuditHistoryCategory.Name or AuditHistoryCategory.Lifecycle => ["Project"],
        AuditHistoryCategory.Members => ["MemberAssignedProject"],
        AuditHistoryCategory.Phases => ["ProjectPhase", "ProjectPhaseCustomField"],
        _ => throw new ArgumentOutOfRangeException(nameof(category))
    };

    public static string[] GetFields(AuditHistoryCategory category) => category switch
    {
        AuditHistoryCategory.Timeline => ["PlanStartDate", "PlanEndDate", "ActualStartDate", "ActualEndDate"],
        AuditHistoryCategory.Status => ["Status", "IsActive", "ArchivedAtUtc"],
        AuditHistoryCategory.Lifecycle => ["ArchivedAtUtc"],
        AuditHistoryCategory.Name => ["Name"],
        AuditHistoryCategory.All or AuditHistoryCategory.Members or AuditHistoryCategory.Phases => [],
        _ => throw new ArgumentOutOfRangeException(nameof(category))
    };

    public static string? GetAction(AuditHistoryAction action) => action switch
    {
        AuditHistoryAction.All => null,
        AuditHistoryAction.Create => "Create",
        AuditHistoryAction.Update => "Update",
        AuditHistoryAction.Delete => "Delete",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };
}
