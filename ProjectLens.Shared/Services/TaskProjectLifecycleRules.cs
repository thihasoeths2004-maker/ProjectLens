using System.Linq.Expressions;
using ProjectLens.Domain.Entities;
using ProjectLens.Domain.Enums;

namespace ProjectLens.Shared.Services;

// TaskDetails adds Preparation without expanding other features' lifecycle views.
public enum TaskProjectLifecycleView { Active, OnHold, Completed, Cancelled, Archived, Inactive }

public static class TaskProjectLifecycleRules
{
    public static Expression<Func<Project, bool>> Predicate(TaskProjectLifecycleView view) => view == TaskProjectLifecycleView.Inactive
        ? p => p.ArchivedAtUtc == null && (p.Status == ProjectStatus.Inactive || p.Status == ProjectStatus.Active && !p.IsActive)
        : ProjectLifecycleRules.Predicate((ProjectLifecycleView)view);

    public static ProjectStatus Normalize(ProjectStatus status, bool active) => ProjectLifecycleRules.Normalize(status, active);
    public static bool Includes(TaskProjectLifecycleView view, ProjectStatus status, bool archived) => view == TaskProjectLifecycleView.Inactive
        ? !archived && status == ProjectStatus.Inactive
        : ProjectLifecycleRules.Includes((ProjectLifecycleView)view, status, archived);

    public static TaskProjectLifecycleView Parse(string? value) => value == null ? TaskProjectLifecycleView.Active :
        Enum.GetNames<TaskProjectLifecycleView>().Any(name => string.Equals(name, value, StringComparison.OrdinalIgnoreCase))
            ? Enum.Parse<TaskProjectLifecycleView>(value, true)
            : throw new ArgumentException("Choose a valid project lifecycle view.");

    public static bool CanMutate(ProjectStatus status, bool active, bool archived) =>
        !archived && Normalize(status, active) is ProjectStatus.Active or ProjectStatus.Inactive;
    public static bool IsPreparation(ProjectStatus status, bool active) => Normalize(status, active) == ProjectStatus.Inactive;
}
