using Microsoft.EntityFrameworkCore;
using ProjectLens.Domain.Entities;
using ProjectLens.Domain.Enums;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Services;
using System.Linq.Expressions;

namespace ProjectLens.Application.Repositories;

public partial class WBSRepository
{
    private static readonly Expression<Func<Project, ProjectResponseDto>> LifecycleProjection = p => new()
    {
        Id = p.Id, Name = p.Name, TeamId = p.TeamId, TeamName = p.Team.Name,
        PlanStartDate = p.PlanStartDate, PlanEndDate = p.PlanEndDate,
        ActualStartDate = p.ActualStartDate, ActualEndDate = p.ActualEndDate,
        IsActive = p.IsActive, Status = p.Status == ProjectStatus.Active && !p.IsActive ? ProjectStatus.Inactive : p.Status,
        ArchivedAtUtc = p.ArchivedAtUtc,
        MemberCount = p.Members.Where(m => m.IsCurrent && m.EndDate == null).Select(m => m.StaffId).Distinct().Count(),
        PhaseCount = p.Phases.Count
    };

    public async Task<List<ProjectResponseDto>> GetProjectsAsync(TaskProjectLifecycleView view, int? teamId)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        return await db.Projects.AsNoTracking().Where(TaskProjectLifecycleRules.Predicate(view))
            .Where(p => !teamId.HasValue || p.TeamId == teamId.Value).OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Select(LifecycleProjection).ToListAsync();
    }

    public async Task<ProjectResponseDto?> GetProjectAsync(int id)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        return await db.Projects.AsNoTracking().Where(p => p.Id == id).Select(LifecycleProjection).SingleOrDefaultAsync();
    }
}
