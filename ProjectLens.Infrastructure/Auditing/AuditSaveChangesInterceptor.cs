using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.Services;

namespace ProjectLens.Infrastructure.Auditing
{
    public class AuditSaveChangesInterceptor : SaveChangesInterceptor
    {
        private readonly ICurrentUserService _currentUserService;

        public AuditSaveChangesInterceptor(
            ICurrentUserService currentUserService)
        {
            _currentUserService = currentUserService;
        }

        public override async ValueTask<InterceptionResult<int>>
            SavingChangesAsync(
                DbContextEventData eventData,
                InterceptionResult<int> result,
                CancellationToken cancellationToken = default)
        {
            if (eventData.Context is ApplicationDbContext context)
            {
                await AddAuditLogsAsync(context, cancellationToken);
            }

            return await base.SavingChangesAsync(
                eventData,
                result,
                cancellationToken);
        }

        private async Task AddAuditLogsAsync(
            ApplicationDbContext context,
            CancellationToken cancellationToken)
        {
            var entries = context.ChangeTracker
                .Entries()
                .Where(e =>
                    e.Entity is not AuditLog &&
                    (e.State == EntityState.Added ||
                     e.State == EntityState.Modified ||
                     e.State == EntityState.Deleted))
                .ToList();

            if (entries.Count == 0)
                return;

            // This is the database Staff.Id, not the employee-code claim.
            var staffId = await _currentUserService.GetUserIdAsync();

            foreach (var entry in entries)
            {
                var auditLog = await CreateAuditLogAsync(
                    context,
                    entry,
                    staffId,
                    cancellationToken);

                if (auditLog != null)
                {
                    context.AuditLogs.Add(auditLog);
                }
            }
        }

        private async Task<AuditLog?> CreateAuditLogAsync(
            ApplicationDbContext context,
            EntityEntry entry,
            int? staffId,
            CancellationToken cancellationToken)
        {
            if (entry.Entity is AuditLog)
                return null;

            var action = entry.State switch
            {
                EntityState.Added => "Create",
                EntityState.Modified => "Update",
                EntityState.Deleted => "Delete",
                _ => null
            };

            if (action == null)
                return null;

            var changes = new Dictionary<string, object?>();

            PropertyValues? databaseValues = null;

            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                databaseValues =
                    await entry.GetDatabaseValuesAsync(cancellationToken);

                if (databaseValues == null)
                    return null;
            }

            SetExternalReviewAuditFields(entry, databaseValues, staffId);

            foreach (var property in entry.Properties)
            {
                var propertyName = property.Metadata.Name;

                // Skip temporary database-generated primary keys on creation.
                if (entry.State == EntityState.Added &&
                    entry.Metadata.FindPrimaryKey()?.Properties
                        .Contains(property.Metadata) == true &&
                    property.Metadata.ValueGenerated !=
                        Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never)
                {
                    continue;
                }

                // CREATE: record the new value.
                if (entry.State == EntityState.Added)
                {
                    if (property.CurrentValue == null)
                        continue;

                    changes[propertyName] = new
                    {
                        old = (object?)null,
                        @new = property.CurrentValue
                    };

                    continue;
                }

                var oldValue = databaseValues![propertyName];

                // DELETE: record the values that existed before deletion.
                if (entry.State == EntityState.Deleted)
                {
                    changes[propertyName] = new
                    {
                        old = oldValue,
                        @new = (object?)null
                    };

                    continue;
                }

                // UPDATE: record only values that actually changed.
                var newValue = entry.CurrentValues[propertyName];

                if (Equals(oldValue, newValue))
                    continue;

                changes[propertyName] = new
                {
                    old = oldValue,
                    @new = newValue
                };
            }

            if (changes.Count == 0)
                return null;

            var entityId = GetIntPropertyValue(entry, "Id");

            // A newly added database-generated entity may not have an ID yet.
            if (entityId is <= 0)
                entityId = null;

            var projectId = await ResolveProjectIdAsync(
                context,
                entry,
                cancellationToken);

            return new AuditLog
            {
                EntityName = entry.Metadata.ClrType.Name,
                EntityId = entityId,
                ProjectId = projectId,
                Action = action,
                ChangedByStaffId = staffId,
                ChangedAt = DateTime.UtcNow,
                ChangesJson = JsonSerializer.Serialize(changes),
                Source = "Application"
            };
        }

        private static void SetExternalReviewAuditFields(
            EntityEntry entry,
            PropertyValues? databaseValues,
            int? staffId)
        {
            if (entry.Entity is not (ExternalReviewPhase or ExternalReviewPhaseCategory or ExternalReviewPhaseMapping or ExternalReview) ||
                entry.State == EntityState.Deleted)
                return;

            // Only initial system-created mother definitions may have no actor.
            if (staffId is null && !(entry.State == EntityState.Added && entry.Entity is ExternalReviewPhase))
                throw new InvalidOperationException("A signed-in staff member is required to save external review data.");

            if (entry.State == EntityState.Added)
            {
                entry.Property(nameof(ExternalReview.CreatedAt)).CurrentValue = DateTime.UtcNow;
                entry.Property(nameof(ExternalReview.CreatedById)).CurrentValue = staffId;
                entry.Property(nameof(ExternalReview.UpdatedAt)).CurrentValue = null;
                entry.Property(nameof(ExternalReview.UpdatedById)).CurrentValue = null;
                return;
            }

            // Creation metadata is immutable even when a detached entity carries altered values.
            foreach (var name in new[] { nameof(ExternalReview.CreatedAt), nameof(ExternalReview.CreatedById) })
            {
                entry.Property(name).OriginalValue = databaseValues![name];
                entry.Property(name).CurrentValue = databaseValues![name];
                entry.Property(name).IsModified = false;
            }
            entry.Property(nameof(ExternalReview.UpdatedAt)).CurrentValue = DateTime.UtcNow;
            entry.Property(nameof(ExternalReview.UpdatedById)).CurrentValue = staffId;
        }

        private static int? GetIntPropertyValue(
            EntityEntry entry,
            string propertyName)
        {
            var property = entry.Properties.FirstOrDefault(p =>
                p.Metadata.Name.Equals(
                    propertyName,
                    StringComparison.OrdinalIgnoreCase));

            if (property == null)
                return null;

            var value = entry.State == EntityState.Deleted
                ? property.OriginalValue
                : property.CurrentValue;

            return value is int id ? id : null;
        }

        private async Task<int?> ResolveProjectIdAsync(
            ApplicationDbContext context,
            EntityEntry entry,
            CancellationToken cancellationToken)
        {
            var entityName = entry.Metadata.ClrType.Name;

            // A Project's own ID is its ProjectId.
            if (entityName == nameof(Project))
            {
                var id = GetIntPropertyValue(entry, "Id");
                return id is > 0 ? id : null;
            }

            // ProjectPhase and MemberAssignedProject have ProjectId directly.
            // This also supports other entities with a ProjectId property.
            var directProjectId =
                GetIntPropertyValue(entry, "ProjectId");

            if (directProjectId is > 0)
                return directProjectId;

            // ProjectPhaseCustomField belongs to a ProjectPhase.
            // Tasks that expose ProjectPhaseId can also be associated this way.
            var projectPhaseId =
                GetIntPropertyValue(entry, "ProjectPhaseId");

            if (projectPhaseId is not > 0)
                return null;

            // First check tracked phases, including phases not yet saved.
            var trackedPhase = context.ChangeTracker
                .Entries()
                .FirstOrDefault(e =>
                    e.Metadata.ClrType.Name == nameof(ProjectPhase) &&
                    GetIntPropertyValue(e, "Id") == projectPhaseId);

            if (trackedPhase != null)
            {
                var trackedProjectId =
                    GetIntPropertyValue(trackedPhase, "ProjectId");

                if (trackedProjectId is > 0)
                    return trackedProjectId;
            }

            // Otherwise, retrieve the owning project from the database.
            return await context.Set<ProjectPhase>()
                .AsNoTracking()
                .Where(p => p.Id == projectPhaseId.Value)
                .Select(p => (int?)p.ProjectId)
                .FirstOrDefaultAsync(cancellationToken);
        }
    }
}
