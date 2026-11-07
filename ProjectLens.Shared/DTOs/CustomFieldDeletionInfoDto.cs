namespace ProjectLens.Shared.DTOs;

public sealed record CustomFieldTaskUsageDto(int TaskId, string TaskName);

public sealed record CustomFieldDeletionInfoDto(int FieldId, string FieldName, int ProjectId,
    string PhaseName, int TaskCount, int Offset, bool CanViewTasks,
    IReadOnlyList<CustomFieldTaskUsageDto> Tasks);
