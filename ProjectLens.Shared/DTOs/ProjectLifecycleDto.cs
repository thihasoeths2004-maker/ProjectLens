namespace ProjectLens.Shared.DTOs;

public enum ProjectLifecycleAction { Archive, Restore, Delete }

public sealed record ProjectLifecycleDto(int Id, string Name, bool IsArchived,
    int TaskCount, int UnfinishedTaskCount, int PhaseCount, int MemberCount, int ReviewCount,
    bool CanManage, bool CanDelete)
{
    public bool HasWork => TaskCount > 0 || ReviewCount > 0;
    public bool CanPermanentlyDelete => CanDelete && IsArchived && !HasWork;
}
