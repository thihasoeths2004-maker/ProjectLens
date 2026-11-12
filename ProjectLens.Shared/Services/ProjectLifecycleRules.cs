using System.Linq.Expressions;
using ProjectLens.Domain.Entities;
using ProjectLens.Domain.Enums;

namespace ProjectLens.Shared.Services;

public enum ProjectLifecycleView { Active, OnHold, Completed, Cancelled, Archived }

public static class ProjectLifecycleRules
{
    public static Expression<Func<Project, bool>> Predicate(ProjectLifecycleView view) => view switch
    {
        ProjectLifecycleView.Active => p => p.ArchivedAtUtc == null && p.Status == ProjectStatus.Active && p.IsActive,
        ProjectLifecycleView.OnHold => p => p.ArchivedAtUtc == null && p.Status == ProjectStatus.OnHold,
        ProjectLifecycleView.Completed => p => p.ArchivedAtUtc == null && p.Status == ProjectStatus.Completed,
        ProjectLifecycleView.Cancelled => p => p.ArchivedAtUtc == null && p.Status == ProjectStatus.Cancelled,
        ProjectLifecycleView.Archived => p => p.ArchivedAtUtc != null,
        _ => throw new ArgumentOutOfRangeException(nameof(view))
    };
    public static ProjectStatus Normalize(ProjectStatus status, bool active) =>
        status == ProjectStatus.Active && !active ? ProjectStatus.Inactive : status;
    public static bool Includes(ProjectLifecycleView view, ProjectStatus status, bool archived) => view switch
    {
        ProjectLifecycleView.Active => !archived && status == ProjectStatus.Active,
        ProjectLifecycleView.OnHold => !archived && status == ProjectStatus.OnHold,
        ProjectLifecycleView.Completed => !archived && status == ProjectStatus.Completed,
        ProjectLifecycleView.Cancelled => !archived && status == ProjectStatus.Cancelled,
        ProjectLifecycleView.Archived => archived,
        _ => throw new ArgumentOutOfRangeException(nameof(view))
    };
    public static ProjectLifecycleView Parse(string? value) => value == null ? ProjectLifecycleView.Active :
        Enum.GetNames<ProjectLifecycleView>().Any(name => string.Equals(name, value, StringComparison.OrdinalIgnoreCase))
            ? Enum.Parse<ProjectLifecycleView>(value, true)
            : throw new ArgumentException("Choose a valid project lifecycle view.");
}
