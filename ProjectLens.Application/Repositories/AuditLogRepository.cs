using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;

namespace ProjectLens.Infrastructure.Repositories;

public class AuditLogRepository : IAuditLogRepository
{
    private readonly ApplicationDbContext _context;

    private static readonly string[] ProjectHistoryEntities =
    {
        nameof(Project),
        nameof(ProjectPhase),
        nameof(ProjectPhaseCustomField),
        nameof(MemberAssignedProject)
    };

    public AuditLogRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<List<AuditLog>> GetProjectHistoryAsync(
        int projectId,
        int skip,
        int take)
    {
        skip = Math.Max(0, skip);
        take = Math.Clamp(take, 1, 100);

        return await _context.AuditLogs
            .AsNoTracking()
            .Where(x =>
                x.ProjectId == projectId &&
                ProjectHistoryEntities.Contains(x.EntityName))
            .OrderByDescending(x => x.ChangedAt)
            .ThenByDescending(x => x.Id)
            .Skip(skip)
            .Take(take)
            .ToListAsync();
    }

    public async Task<List<AuditLog>> GetEntityHistoryAsync(
        string entityName,
        int entityId,
        int skip,
        int take)
    {
        skip = Math.Max(0, skip);
        take = Math.Clamp(take, 1, 100);

        return await _context.AuditLogs
            .AsNoTracking()
            .Where(x =>
                x.EntityName == entityName &&
                x.EntityId == entityId)
            .OrderByDescending(x => x.ChangedAt)
            .ThenByDescending(x => x.Id)
            .Skip(skip)
            .Take(take)
            .ToListAsync();
    }

    public async Task<Dictionary<int, string>> GetStaffNamesAsync(
     IEnumerable<int> staffIds)
    {
        var ids = staffIds.Distinct().ToArray();

        if (ids.Length == 0)
            return new Dictionary<int, string>();

        return await _context.Set<Staff>()
            .AsNoTracking()
            .Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Name);
    }

    public async Task<Dictionary<int, string>> GetPhaseMasterNamesAsync(
        IEnumerable<int> phaseMasterIds)
    {
        var ids = phaseMasterIds.Distinct().ToArray();

        if (ids.Length == 0)
            return new Dictionary<int, string>();

        return await _context.Set<PhaseMaster>()
            .AsNoTracking()
            .Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Name);
    }

    public async Task<Dictionary<int, string>> GetAssignedMemberNamesAsync(
    IEnumerable<int> assignmentIds)
    {
        var ids = assignmentIds
            .Where(id => id > 0)
            .Distinct()
            .ToArray();

        if (ids.Length == 0)
            return new Dictionary<int, string>();

        return await _context.MemberAssignedProjects
            .AsNoTracking()
            .Where(x => ids.Contains(x.Id))
            .Select(x => new
            {
                AssignmentId = x.Id,
                MemberName = x.Staff.Name
            })
            .ToDictionaryAsync(
                x => x.AssignmentId,
                x => x.MemberName);
    }
}