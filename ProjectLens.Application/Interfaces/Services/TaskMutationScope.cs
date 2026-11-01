using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Interfaces.Services;

// Created by server authorization, never accepted from an update DTO.
public sealed record TaskMutationScope(int StaffId, bool ManageAllTasks, bool Create, bool Edit, bool Delete)
{
    public bool Owns(int? assignee) => ManageAllTasks || assignee == StaffId;

    public WBSRowAccessDTO ForRow(IEnumerable<(int PhaseId, int? Assignee)> phases, bool hasUnassignedCustomValues = false)
    {
        var saved = phases.ToArray();
        return new(Edit && ManageAllTasks && saved.Length > 0,
            Delete && saved.Length > 0 && saved.All(p => Owns(p.Assignee)) && (ManageAllTasks || !hasUnassignedCustomValues),
            saved.Where(p => Edit && Owns(p.Assignee)).Select(p => p.PhaseId).ToHashSet(),
            saved.Where(p => Delete && Owns(p.Assignee)).Select(p => p.PhaseId).ToHashSet());
    }
}
