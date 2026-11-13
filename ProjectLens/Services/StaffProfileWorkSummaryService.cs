using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Services;

public sealed record StaffProfileWorkAssignment(int DetailId, int ProjectId, string ProjectName,
    int TaskId, string TaskName, string PhaseName, byte Status, DateTime? PlanStartDate, DateTime? PlanEndDate,
    DateTime? ActualEndDate, decimal? PlannedHours, decimal? ActualHours)
{
    public bool IsOpen => Status is WBSDefaults.TASK_STATUS_NOT_STARTED or
        WBSDefaults.TASK_STATUS_IN_PROGRESS or WBSDefaults.TASK_STATUS_ON_HOLD;

    public bool IsHoursOverdue(DateTime today) => WBSProgressCalculator.IsOverdue(new WBSTaskDetailDTO
    {
        TaskDetialId = DetailId, PlanManHour = PlannedHours, ActualManHour = ActualHours
    }, today);

    public bool HasValidPlanDates => PlanStartDate.HasValue && PlanEndDate.HasValue && PlanStartDate.Value != default && PlanEndDate.Value != default && PlanEndDate >= PlanStartDate;
    public bool IsPastDue(DateTime today) => IsOpen && HasValidPlanDates && PlanEndDate!.Value.Date < today.Date;
}

public sealed record StaffProfileWorkPriority(StaffProfileWorkAssignment Assignment, bool HoursOverdue, bool PastDue);

public sealed record StaffProfileWorkSummary
{
    public DateTime AsOfDate { get; init; }
    public int Assigned { get; init; }
    public int Open { get; init; }
    public int NotStarted { get; init; }
    public int InProgress { get; init; }
    public int OnHold { get; init; }
    public int Completed { get; init; }
    public int Cancelled { get; init; }
    public int Unknown { get; init; }
    public int CompletedThisMonth { get; init; }
    public int HoursOverdue { get; init; }
    public int PastDue { get; init; }
    public decimal? PlannedHours { get; init; }
    public decimal? ActualHours { get; init; }
    public int PlannedHoursRecorded { get; init; }
    public int ActualHoursRecorded { get; init; }
    public int PriorityCount { get; init; }
    public IReadOnlyList<StaffProfileWorkPriority> Priority { get; init; } = [];
}

public interface IStaffProfileWorkRepository
{
    Task<IReadOnlyList<StaffProfileWorkAssignment>> GetAssignedAsync(int staffId, CancellationToken cancellationToken = default);
}

public sealed class StaffProfileWorkRepository(IDbContextFactory<ApplicationDbContext> contextFactory) : IStaffProfileWorkRepository
{
    public async Task<IReadOnlyList<StaffProfileWorkAssignment>> GetAssignedAsync(int staffId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await CreateQuery(db, staffId).ToListAsync(cancellationToken);
    }

    internal static IQueryable<StaffProfileWorkAssignment> CreateQuery(ApplicationDbContext db, int staffId) =>
        db.TaskDetails.AsNoTracking().Where(detail => detail.StaffId == staffId)
            .Select(detail => new StaffProfileWorkAssignment(detail.Id, detail.ProjectPhase.ProjectId,
                detail.ProjectPhase.Project.Name, detail.TaskId, detail.Task.Name, detail.ProjectPhase.PhaseMaster.Name,
                detail.TaskStatus, detail.PlanStartDate, detail.PlanEndDate, detail.ActualEndDate, detail.ManHours, detail.ActualManHours));
}

public interface IStaffProfileWorkSummaryService
{
    Task<StaffProfileWorkSummary> GetCurrentAsync(CancellationToken cancellationToken = default);
}

public sealed class StaffProfileWorkSummaryService(AuthenticationStateProvider authenticationStateProvider,
    IStaffProfileWorkRepository repository) : IStaffProfileWorkSummaryService
{
    public async Task<StaffProfileWorkSummary> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        var today = DateTime.Today;
        var user = (await authenticationStateProvider.GetAuthenticationStateAsync()).User;
        if (user.Identity?.IsAuthenticated != true ||
            !int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None,
                CultureInfo.InvariantCulture, out var staffId) || staffId <= 0)
            return Calculate([], today);

        var assignments = await repository.GetAssignedAsync(staffId, cancellationToken);
        return Calculate(assignments, today);
    }

    internal static StaffProfileWorkSummary Calculate(IEnumerable<StaffProfileWorkAssignment> assignments, DateTime today)
    {
        today = today.Date;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        // A task can have several assigned phases. Count saved detail IDs once, not whole project task rows.
        var work = assignments.DistinctBy(assignment => assignment.DetailId).ToArray();
        var planned = work.Where(assignment => assignment.PlannedHours is >= 0).ToArray();
        var actual = work.Where(assignment => assignment.ActualHours is >= 0).ToArray();
        var priority = work.Where(assignment => assignment.IsOpen)
            .Select(assignment => new StaffProfileWorkPriority(assignment, assignment.IsHoursOverdue(today), assignment.IsPastDue(today)))
            .Where(item => item.HoursOverdue || item.PastDue || item.Assignment.HasValidPlanDates &&
                item.Assignment.PlanEndDate!.Value.Date >= today && item.Assignment.PlanEndDate.Value.Date <= today.AddDays(7))
            .OrderByDescending(item => item.PastDue)
            .ThenByDescending(item => item.HoursOverdue)
            .ThenBy(item => item.Assignment.HasValidPlanDates ? item.Assignment.PlanEndDate : DateTime.MaxValue)
            .ThenBy(item => item.Assignment.ProjectName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Assignment.TaskName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Assignment.DetailId).ToArray();
        return new()
        {
            AsOfDate = today, Assigned = work.Length, Open = work.Count(assignment => assignment.IsOpen),
            NotStarted = work.Count(assignment => assignment.Status == WBSDefaults.TASK_STATUS_NOT_STARTED),
            InProgress = work.Count(assignment => assignment.Status == WBSDefaults.TASK_STATUS_IN_PROGRESS),
            OnHold = work.Count(assignment => assignment.Status == WBSDefaults.TASK_STATUS_ON_HOLD),
            Completed = work.Count(assignment => assignment.Status == WBSDefaults.TASK_STATUS_COMPLETED),
            Cancelled = work.Count(assignment => assignment.Status == WBSDefaults.TASK_STATUS_CANCELLED),
            Unknown = work.Count(assignment => assignment.Status > WBSDefaults.TASK_STATUS_CANCELLED),
            CompletedThisMonth = work.Count(assignment => assignment.Status == WBSDefaults.TASK_STATUS_COMPLETED &&
                assignment.ActualEndDate.HasValue && assignment.ActualEndDate.Value.Date >= monthStart &&
                assignment.ActualEndDate.Value.Date <= today),
            HoursOverdue = work.Count(assignment => assignment.IsHoursOverdue(today)),
            PastDue = work.Count(assignment => assignment.IsPastDue(today)),
            PlannedHours = planned.Length == 0 ? null : planned.Sum(assignment => assignment.PlannedHours!.Value),
            ActualHours = actual.Length == 0 ? null : actual.Sum(assignment => assignment.ActualHours!.Value),
            PlannedHoursRecorded = planned.Length, ActualHoursRecorded = actual.Length,
            PriorityCount = priority.Length, Priority = priority.Take(5).ToArray()
        };
    }
}
