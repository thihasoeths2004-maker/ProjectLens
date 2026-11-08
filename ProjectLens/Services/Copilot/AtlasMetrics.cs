using ProjectLens.Domain.Entities;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Infrastructure.Services.Copilot;

internal static class AtlasMetrics
{
    internal static DateTime? SavedPlannedDelivery(WBSProgressTaskDTO task)
    {
        var delivery = task.Phases.Where(p => p.Status != WBSDefaults.TASK_STATUS_CANCELLED).ToArray();
        return delivery.Length > 0 && delivery.All(p => p.PlanEndDate.HasValue && p.PlanEndDate.Value != default)
            ? delivery.Max(p => p.PlanEndDate!.Value.Date) : null;
    }

    internal static bool MatchesException(WBSProgressTaskDTO task, string kind, DateTime today) => kind.ToLowerInvariant() switch
    {
        "overdue" => task.Status is 0 or 1 or 3 && task.IsDeadlineOverdue == true,
        "deliveredlate" => task.Status == 2 && task.IsDeadlineOverdue == true,
        "overrun" => task.HasManHourOverrun,
        "upcoming" => task.Status is 0 or 1 or 3 && SavedPlannedDelivery(task) >= today && SavedPlannedDelivery(task) <= today.AddDays(7),
        "unassessed" => task.IsDeadlineOverdue is null && task.Status != WBSDefaults.TASK_STATUS_CANCELLED,
        _ => throw new ArgumentException("Exception kind must be overdue, deliveredLate, overrun, upcoming, or unassessed.")
    };

    internal static WBSProgressSummaryDTO Calculate(IReadOnlyList<TaskDetail> details, DateTime today,
        IReadOnlyDictionary<int, string>? assigneeNames = null)
    {
        var grid = new WBSGridDataDTO
        {
            Phases = details.GroupBy(d => d.ProjectPhaseId).Select(g => new WBSPhaseDTO {
                ProjectPhaseId = g.Key, Name = g.First().ProjectPhase?.PhaseMaster?.Name ?? "Unknown phase" }).ToList(),
            Rows = details.GroupBy(d => d.TaskId).Select(g => new WBSGridRowDTO
            {
                TaskId = g.Key,
                Phases = g.Select(d => new WBSTaskDetailDTO {
                    TaskDetialId = d.Id, TaskId = d.TaskId, TaskName = d.Task?.Name,
                    ProjectPhaseId = d.ProjectPhaseId, TaskStatus = d.TaskStatus,
                    PlanStartDate = d.PlanStartDate, PlanEndDate = d.PlanEndDate,
                    ActualStartDate = d.ActualStartDate, ActualEndDate = d.ActualEndDate,
                    PlanManHour = d.ManHours, ActualManHour = d.ActualManHours,
                    AssigneeId = d.StaffId, AssigneeName = d.StaffId.HasValue
                        ? assigneeNames?.GetValueOrDefault(d.StaffId.Value) ?? d.Staff?.Name : null
                }).ToList()
            }).ToList()
        };
        return WBSProgressCalculator.Calculate(grid, today);
    }

    internal static object Hours(IEnumerable<TaskDetail> source)
    {
        var rows = source.ToList();
        return new {
            PlannedHours = rows.Any(d => d.ManHours.HasValue) ? rows.Sum(d => d.ManHours) : null,
            ActualHours = rows.Any(d => d.ActualManHours.HasValue) ? rows.Sum(d => d.ActualManHours) : null,
            PlannedHoursRecorded = rows.Count(d => d.ManHours.HasValue),
            ActualHoursRecorded = rows.Count(d => d.ActualManHours.HasValue), PhaseRecords = rows.Count,
            OverrunHours = rows.Where(d => d.ManHours >= 0 && d.ActualManHours > d.ManHours)
                .Sum(d => d.ActualManHours!.Value - d.ManHours!.Value)
        };
    }
}
