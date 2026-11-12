namespace ProjectLens.Shared.DTOs;

// Presentation hints only. Writes always resolve persisted ownership again.
public sealed record WBSRowAccessDTO(bool CanAddPhase, bool CanDeleteTask,
    IReadOnlySet<int> EditablePhaseIds, IReadOnlySet<int> RemovablePhaseIds, bool CanRenameTask = false)
{
    public static WBSRowAccessDTO None { get; } = new(false, false, new HashSet<int>(), new HashSet<int>());
}
