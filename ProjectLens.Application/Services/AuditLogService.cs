using System.Text.Json;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Constants;

namespace ProjectLens.Application.Services;

public class AuditLogService : IAuditLogService
{
    private readonly IAuditLogRepository _repository;
    private readonly IProjectAuthorization _authorization;

    public AuditLogService(IAuditLogRepository repository, IProjectAuthorization authorization)
    {
        _repository = repository;
        _authorization = authorization;
    }

    public async Task<List<AuditLogResponseDto>> GetProjectHistoryAsync(
        int projectId,
        int skip = 0,
        int take = 50,
        AuditHistoryCategory category = AuditHistoryCategory.All,
        AuditHistoryAction action = AuditHistoryAction.All)
    {
        await _authorization.EnsureAsync(projectId, ProjectDetailPermissions.History);
        var logs = await _repository.GetProjectHistoryAsync(
            projectId, skip, take, category, action);

        return await MapLogsAsync(logs);
    }

    public async Task<List<AuditLogResponseDto>> GetEntityHistoryAsync(
        string entityName,
        int entityId,
        int skip = 0,
        int take = 50)
    {
        if (string.IsNullOrWhiteSpace(entityName))
            return new();

        var logs = await _repository.GetEntityHistoryAsync(
            entityName, entityId, skip, take);

        foreach (var projectId in logs.Where(x => x.ProjectId.HasValue).Select(x => x.ProjectId!.Value).Distinct())
            await _authorization.EnsureReadAsync(projectId);

        return await MapLogsAsync(logs);
    }

    private async Task<List<AuditLogResponseDto>> MapLogsAsync(
      List<AuditLog> logs)
    {
        var staffIds = logs
            .Where(x => x.ChangedByStaffId.HasValue)
            .Select(x => x.ChangedByStaffId!.Value)
            .ToHashSet();

        staffIds.UnionWith(GetIdsFromChanges(logs, "StaffId"));

        var phaseMasterIds = GetIdsFromChanges(logs, "PhaseMasterId");

        var staffNames = await _repository.GetStaffNamesAsync(staffIds);

        var phaseNames = await _repository.GetPhaseMasterNamesAsync(phaseMasterIds);

        var assignmentIds = logs
            .Where(x =>
                x.EntityName == nameof(MemberAssignedProject) &&
                x.EntityId.HasValue)
            .Select(x => x.EntityId!.Value)
            .Distinct()
            .ToArray();

        var assignedMemberNames =
            await _repository.GetAssignedMemberNamesAsync(assignmentIds);

        return logs.Select(log =>
        {
            var dto = MapToDto(log);

            // Resolve the person who performed the action.
            if (log.ChangedByStaffId is int staffId &&
                staffNames.TryGetValue(staffId, out var staffName))
            {
                dto.ChangedByName = staffName;
            }

            // Resolve foreign-key values for display.
            dto.DisplayChangesJson = BuildDisplayChangesJson(
                log.ChangesJson,
                staffNames,
                phaseNames);

            // Resolve the member associated with this assignment.
            if (log.EntityName == nameof(MemberAssignedProject))
            {
                // CREATE: resolve the assigned member from StaffId in ChangesJson.
                if (log.Action == "Create")
                {
                    var assignedStaffId = GetNewIntValue(
                        log.ChangesJson,
                        "StaffId");

                    if (assignedStaffId.HasValue &&
                        staffNames.TryGetValue(
                            assignedStaffId.Value,
                            out var newMemberName))
                    {
                        dto.RelatedEntityName = newMemberName;
                    }
                }
                // UPDATE/DELETE: resolve the member through the assignment ID.
                else if (log.EntityId is int assignmentId &&
                         assignedMemberNames.TryGetValue(
                             assignmentId,
                             out var memberName))
                {
                    dto.RelatedEntityName = memberName;
                }
            }

            return dto;
        }).ToList();
    }

    private static int? GetNewIntValue(
    string? changesJson,
    string propertyName)
    {
        if (string.IsNullOrWhiteSpace(changesJson))
            return null;

        try
        {
            using var document = JsonDocument.Parse(changesJson);

            if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty(
                    propertyName, out var property) &&
                property.ValueKind == JsonValueKind.Object &&
                property.TryGetProperty("new", out var value) &&
                value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt32(out var id))
            {
                return id;
            }
        }
        catch (JsonException)
        {
            // Ignore malformed historical JSON.
        }

        return null;
    }

    private static AuditLogResponseDto MapToDto(AuditLog log)
    {
        return new AuditLogResponseDto
        {
            Id = log.Id,
            EntityName = log.EntityName,
            EntityId = log.EntityId,
            ProjectId = log.ProjectId,
            Action = log.Action,
            ChangedByStaffId = log.ChangedByStaffId,
            ChangedAt = log.ChangedAt,
            ChangesJson = log.ChangesJson,
            Source = log.Source
        };
    }

    private static HashSet<int> GetIdsFromChanges(
        IEnumerable<AuditLog> logs,
        string fieldName)
    {
        var ids = new HashSet<int>();

        foreach (var log in logs)
        {
            if (string.IsNullOrWhiteSpace(log.ChangesJson))
                continue;

            try
            {
                using var doc = JsonDocument.Parse(log.ChangesJson);

                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty(
                    fieldName, out var field))
                    continue;

                if (field.ValueKind != JsonValueKind.Object)
                    continue;

                foreach (var side in field.EnumerateObject())
                {
                    if (side.Value.ValueKind == JsonValueKind.Number &&
                        side.Value.TryGetInt32(out var id) &&
                        id > 0)
                    {
                        ids.Add(id);
                    }
                }
            }
            catch (JsonException)
            {
                // Ignore malformed historical JSON.
            }
        }

        return ids;
    }

    private static string? BuildDisplayChangesJson(
        string? json,
        Dictionary<int, string> staffNames,
        Dictionary<int, string> phaseNames)
    {
        if (string.IsNullOrWhiteSpace(json))
            return json;

        try
        {
            using var doc = JsonDocument.Parse(json);

            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return json;

            var displayChanges =
                new Dictionary<string, object?>();

            foreach (var property in doc.RootElement.EnumerateObject())
            {
                var originalName = property.Name;

                // Hide technical/internal relationships from the UI.
                if (originalName.Equals("Id", StringComparison.OrdinalIgnoreCase) ||
                    originalName.Equals("ProjectId", StringComparison.OrdinalIgnoreCase) ||
                    originalName.Equals("ProjectPhaseId", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (property.Value.ValueKind != JsonValueKind.Object)
                {
                    displayChanges[originalName] =
                        property.Value.ToString();
                    continue;
                }

                var displayName = originalName switch
                {
                    "PhaseMasterId" => "Phase",
                    "StaffId" => "Assigned Staff",
                    _ => originalName
                };

                object? oldValue = null;
                object? newValue = null;

                if (property.Value.TryGetProperty("old", out var oldElement))
                {
                    oldValue = ResolveValue(
                        oldElement, originalName, staffNames, phaseNames);
                }

                if (property.Value.TryGetProperty("new", out var newElement))
                {
                    newValue = ResolveValue(
                        newElement, originalName, staffNames, phaseNames);
                }

                displayChanges[displayName] = new
                {
                    old = oldValue,
                    @new = newValue
                };
            }

            return JsonSerializer.Serialize(displayChanges);
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static object? ResolveValue(
        JsonElement value,
        string fieldName,
        Dictionary<int, string> staffNames,
        Dictionary<int, string> phaseNames)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;

        if (value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt32(out var id))
        {
            if (fieldName == "PhaseMasterId")
            {
                return phaseNames.TryGetValue(id, out var phaseName)
                    ? phaseName
                    : $"Phase #{id}";
            }

            if (fieldName == "StaffId")
            {
                return staffNames.TryGetValue(id, out var staffName)
                    ? staffName
                    : $"Staff #{id}";
            }
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => value.GetDecimal(),
            _ => value.ToString()
        };
    }
}
