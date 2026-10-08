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

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context is ApplicationDbContext context)
            {
                await AddAuditLogsAsync(context);
            }

            return await base.SavingChangesAsync(
                eventData,
                result,
                cancellationToken);
        }

        private async Task AddAuditLogsAsync(
            ApplicationDbContext context)
        {
            var entries = context.ChangeTracker
                .Entries()
                .Where(e =>
                    e.Entity is not AuditLog &&
                    e.State is EntityState.Added
                        or EntityState.Modified
                        or EntityState.Deleted)
                .ToList();

            if (!entries.Any())
                return;

            // Current logged-in staff ID
            var staffId = await _currentUserService.GetUserIdAsync();

            foreach (var entry in entries)
            {
                var auditLog =
                    await CreateAuditLogAsync(
                        entry,
                        staffId);

                if (auditLog != null)
                {
                    context.AuditLogs.Add(auditLog);
                }
            }
        }

        private async Task<AuditLog?> CreateAuditLogAsync(
            EntityEntry entry,
            int? staffId)
        {
            var entityType = entry.Metadata.ClrType;

            // Never audit the AuditLog itself
            if (entityType == typeof(AuditLog))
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

            var changes =
                new Dictionary<string, object?>();

            PropertyValues? databaseValues = null;

            // For Update/Delete, get the real values
            // currently stored in the database.
            if (entry.State is
                EntityState.Modified or EntityState.Deleted)
            {
                databaseValues =
                    await entry.GetDatabaseValuesAsync();

                if (databaseValues == null)
                    return null;
            }

            foreach (var property in entry.Properties)
            {
                var propertyName =
                    property.Metadata.Name;

                // CREATE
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

                // UPDATE / DELETE
                var oldValue =
                    databaseValues![propertyName];

                var newValue =
                    entry.CurrentValues[propertyName];

                // Don't store properties that didn't actually change.
                if (Equals(oldValue, newValue))
                    continue;

                changes[propertyName] = new
                {
                    old = oldValue,
                    @new = newValue
                };
            }

            // Nothing actually changed.
            if (changes.Count == 0)
                return null;

            int? entityId = null;

            var idProperty = entry.Properties
                .FirstOrDefault(p =>
                    p.Metadata.Name.Equals(
                        "Id",
                        StringComparison.OrdinalIgnoreCase));

            if (idProperty?.CurrentValue is int id)
            {
                entityId = id;
            }

            return new AuditLog
            {
                EntityName = entityType.Name,
                EntityId = entityId,
                Action = action,
                ChangedByStaffId = staffId,
                ChangedAt = DateTime.UtcNow,
                ChangesJson =
                    JsonSerializer.Serialize(changes),
                Source = "Application"
            };
        }
    }
}