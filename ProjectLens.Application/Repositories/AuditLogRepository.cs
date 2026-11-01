using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.Constants;
using System.Text.Json;

namespace ProjectLens.Infrastructure.Repositories;

public class AuditLogRepository : IAuditLogRepository
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;

    public AuditLogRepository(IDbContextFactory<ApplicationDbContext> factory)
    {
        _factory = factory;
    }

    public async Task<List<AuditLog>> GetProjectHistoryAsync(
        int projectId,
        int skip,
        int take,
        AuditHistoryCategory category = AuditHistoryCategory.All,
        AuditHistoryAction action = AuditHistoryAction.All)
    {
        skip = Math.Max(0, skip);
        take = Math.Clamp(take, 1, 100);

        var entities = AuditHistoryFilters.GetEntities(category);
        var fields = AuditHistoryFilters.GetFields(category);
        var actionName = AuditHistoryFilters.GetAction(action);
        await using var context = await _factory.CreateDbContextAsync();
        IQueryable<AuditLog> query = context.AuditLogs;
        if (fields.Length > 0)
        {
            var fieldsJson = JsonSerializer.Serialize(fields);
            // Match JSON properties rather than text values, before pagination.
            query = context.AuditLogs.FromSqlInterpolated($"""
                SELECT [audit].* FROM [AuditLogs] AS [audit]
                WHERE EXISTS (
                    SELECT 1
                    FROM OPENJSON(CASE WHEN ISJSON([audit].[ChangesJson]) = 1
                        THEN [audit].[ChangesJson] ELSE N'[]' END) AS [change]
                    INNER JOIN OPENJSON({fieldsJson}) AS [field]
                        ON [change].[key] = [field].[value] COLLATE Latin1_General_100_BIN2
                    WHERE [change].[type] = 5
                )
                """);
        }
        query = query.AsNoTracking().Where(x => x.ProjectId == projectId && entities.Contains(x.EntityName));
        if (actionName is not null) query = query.Where(x => x.Action == actionName);

        return await query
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

        await using var context = await _factory.CreateDbContextAsync();
        return await context.AuditLogs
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

        await using var context = await _factory.CreateDbContextAsync();
        return await context.Set<Staff>()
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

        await using var context = await _factory.CreateDbContextAsync();
        return await context.Set<PhaseMaster>()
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

        await using var context = await _factory.CreateDbContextAsync();
        return await context.MemberAssignedProjects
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
