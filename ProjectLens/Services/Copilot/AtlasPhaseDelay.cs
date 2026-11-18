using System.Text.RegularExpressions;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Infrastructure.Services.Copilot;

internal sealed record AtlasPhaseDelayAssessment(bool EffortOverrun, int? ScheduleVarianceDays,
    bool ScheduleVarianceUsesToday, decimal? EffortVarianceHours, string Reason)
{
    internal bool ScheduleDelay => ScheduleVarianceDays > 0;
}

internal static class AtlasPhaseDelay
{
    internal static string? Normalize(string? kind) => string.IsNullOrWhiteSpace(kind) ? null : kind.Trim().ToLowerInvariant() switch
    {
        "any" => "any", "effort" => "effort", "schedule" => "schedule",
        "deliveredlate" => "deliveredlate", "overdue" => "overdue",
        _ => throw new ArgumentException("Delay kind must be any, effort, schedule, deliveredLate, or overdue.")
    };

    internal static AtlasPhaseDelayAssessment Assess(TaskDetail phase, DateTime today)
    {
        static bool Saved(DateTime? value) => value.HasValue && value.Value.Date != DateTime.MinValue.Date;
        if (phase.TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED)
            return new(false, null, false, null, "Cancelled");
        decimal? hours = phase.ManHours is >= 0 && phase.ActualManHours is >= 0
            ? phase.ActualManHours.Value - phase.ManHours.Value : null;
        var effort = hours > 0;
        var facts = WBSProgressTaskFacts.FromPhases([new WBSTaskDetailDTO
        {
            TaskStatus = phase.TaskStatus, PlanEndDate = phase.PlanEndDate, ActualEndDate = phase.ActualEndDate
        }]);
        var assessment = WBSProgressTaskRules.Assess(facts, today);
        var usesToday = !Saved(phase.ActualEndDate) && assessment.UsesToday;
        int? days = !Saved(phase.PlanEndDate) ? null : Saved(phase.ActualEndDate)
            ? (phase.ActualEndDate!.Value.Date - phase.PlanEndDate!.Value.Date).Days
            : usesToday ? (today.Date - phase.PlanEndDate!.Value.Date).Days : null;
        var scheduleReason = usesToday ? "Currently overdue" : "Schedule delay";
        var reason = effort && days > 0 ? $"Effort overrun + {scheduleReason.ToLowerInvariant()}"
            : effort ? "Effort overrun" : days > 0 ? scheduleReason : "No recorded delay";
        return new(effort, days, usesToday, hours, reason);
    }

    internal static bool Matches(TaskDetail phase, string? kind, DateTime today)
    {
        var normalized = Normalize(kind);
        if (normalized is null) return true;
        if (phase.TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED) return false;
        var delay = Assess(phase, today);
        return normalized switch
        {
            "any" => delay.EffortOverrun || delay.ScheduleDelay,
            "effort" => delay.EffortOverrun,
            "schedule" => delay.ScheduleDelay,
            "deliveredlate" => delay.ScheduleDelay && !delay.ScheduleVarianceUsesToday,
            "overdue" => delay.ScheduleDelay && delay.ScheduleVarianceUsesToday,
            _ => false
        };
    }

    internal static bool MatchesException(TaskDetail phase, string kind, DateTime today)
    {
        if (phase.TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED) return false;
        var facts = WBSProgressTaskFacts.FromPhases([new WBSTaskDetailDTO
        {
            TaskStatus = phase.TaskStatus, PlanEndDate = phase.PlanEndDate, ActualEndDate = phase.ActualEndDate
        }]);
        var assessment = WBSProgressTaskRules.Assess(facts, today);
        return kind.Trim().ToLowerInvariant() switch
        {
            "overrun" => Assess(phase, today).EffortOverrun,
            "overdue" => phase.TaskStatus is 0 or 1 or 3 && assessment.IsDeadlineOverdue == true,
            "deliveredlate" => phase.TaskStatus == 2 && assessment.IsDeadlineOverdue == true,
            "upcoming" => phase.TaskStatus is 0 or 1 or 3 && facts.PlannedEnd >= today.Date && facts.PlannedEnd <= today.Date.AddDays(7),
            "unassessed" => assessment.IsDeadlineOverdue is null,
            _ => throw new ArgumentException("Unknown phase exception kind.")
        };
    }

}
