using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Exceptions;

namespace ProjectLens.Application.Services;

public sealed partial class ExternalReviewService
{
    public async Task<IReadOnlyList<ExternalReviewCategoryOption>> SaveCategoryOrderAsync(int projectId, int reviewPhaseId,
        IReadOnlyList<ExternalReviewCategoryOrderSave> order, CancellationToken cancellationToken = default)
    {
        await using var strategyDb = await factory.CreateDbContextAsync(cancellationToken);
        var actor = await AuthorizeAsync(strategyDb, projectId, ExternalReviewRules.Setup, cancellationToken);
        if (!await permissions.IsAdministratorAsync(actor, cancellationToken)) throw Denied();
        var requests = order.Select(item => item with { RowVersion = item.RowVersion?.ToArray() ?? [] }).ToArray();
        if (requests.Select(item => item.Id).Distinct().Count() != requests.Length)
            throw new InvalidOperationException("Each review category must appear exactly once in the order.");

        return await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
            actor = await AuthorizeAsync(db, projectId, ExternalReviewRules.Setup, cancellationToken);
            if (!await permissions.IsAdministratorAsync(actor, cancellationToken)) throw Denied();
            if (!await db.ExternalReviewPhases.AnyAsync(p => p.Id == reviewPhaseId, cancellationToken)) throw new InvalidOperationException("Choose an existing standard review phase.");
            var categories = await db.ExternalReviewPhaseCategories.Where(p => p.ReviewPhaseId == reviewPhaseId).OrderBy(p => p.Id).ToListAsync(cancellationToken);
            var byId = categories.ToDictionary(p => p.Id);
            if (requests.Length != categories.Count || requests.Any(item => !byId.ContainsKey(item.Id)))
                throw new InvalidOperationException("Review categories changed. Close and reopen setup before saving the order. Your draft was retained.");
            // Validate the complete snapshot before modifying anything, including inactive categories.
            foreach (var item in requests) CheckVersion(byId[item.Id].RowVersion, item.RowVersion);
            for (var index = 0; index < requests.Length; index++)
                byId[requests[index].Id].SortOrder = checked((index + 1) * 10);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException ex) { throw Changed(ex); }
            // Return the committed versions without another read that could erase a retained editor draft.
            return (IReadOnlyList<ExternalReviewCategoryOption>)categories.OrderBy(p => p.SortOrder).ThenBy(p => p.Id)
                .Select(p => new ExternalReviewCategoryOption(p.Id, p.ReviewPhaseId, p.Code, p.NameJa,
                    p.NameEn, p.SortOrder, p.IsActive, p.RowVersion)).ToArray();
        });
    }
    public async Task<IReadOnlyList<ExternalReviewPhaseOption>> SavePhaseOrderAsync(int projectId,
        IReadOnlyList<ExternalReviewPhaseOrderSave> order, CancellationToken cancellationToken = default)
    {
        await using var strategyDb = await factory.CreateDbContextAsync(cancellationToken);
        var actor = await AuthorizeAsync(strategyDb, projectId, ExternalReviewRules.Setup, cancellationToken);
        if (!await permissions.IsAdministratorAsync(actor, cancellationToken)) throw Denied();
        var requests = order.Select(item => item with { RowVersion = item.RowVersion?.ToArray() ?? [] }).ToArray();
        if (requests.Select(item => item.Id).Distinct().Count() != requests.Length)
            throw new InvalidOperationException("Each standard review phase must appear exactly once in the order.");

        return await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
            actor = await AuthorizeAsync(db, projectId, ExternalReviewRules.Setup, cancellationToken);
            if (!await permissions.IsAdministratorAsync(actor, cancellationToken)) throw Denied();
            var phases = await db.ExternalReviewPhases.OrderBy(p => p.Id).ToListAsync(cancellationToken);
            var byId = phases.ToDictionary(p => p.Id);
            if (requests.Length != phases.Count || requests.Any(item => !byId.ContainsKey(item.Id)))
                throw new InvalidOperationException("Standard review phases changed. Close and reopen setup before saving the order. Your draft was retained.");
            // Validate the complete snapshot before modifying anything, including inactive phases.
            foreach (var item in requests) CheckVersion(byId[item.Id].RowVersion, item.RowVersion);
            for (var index = 0; index < requests.Length; index++)
                byId[requests[index].Id].SortOrder = checked((index + 1) * 10);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException ex) { throw Changed(ex); }
            // Return the committed versions without another read that could erase a retained editor draft.
            return (IReadOnlyList<ExternalReviewPhaseOption>)phases.OrderBy(p => p.SortOrder).ThenBy(p => p.Id)
                .Select(p => new ExternalReviewPhaseOption(p.Id, p.Name, p.SortOrder, p.IsActive, p.Code,
                    p.ReportLabel, p.Color, p.AutomaticColor, p.RowVersion)).ToArray();
        });
    }

    // Standard review phases are shared masters, just like categories. Recheck administrator access at the write boundary.
    public async Task SavePhaseAsync(int projectId, ExternalReviewPhaseSave request, CancellationToken cancellationToken = default)
    {
        await using var strategyDb = await factory.CreateDbContextAsync(cancellationToken);
        var actor = await AuthorizeAsync(strategyDb, projectId, ExternalReviewRules.Setup, cancellationToken);
        if (!await permissions.IsAdministratorAsync(actor, cancellationToken))
            throw new UnauthorizedAccessException("Only administrators can manage External Review standard review phases.");
        var code = Required(request.Code, 50, "Standard review phase code");
        if (code.Any(c => c > 127)) throw new InvalidOperationException("Use an ASCII standard review phase code; Japanese belongs in the display name.");
        var name = Required(request.Name, 200, "Standard review phase name");
        var label = Optional(request.ReportLabel, 50, "Report label");
        if (request.SortOrder < 0) throw new InvalidOperationException("Sort order must be zero or greater.");
        var custom = string.IsNullOrWhiteSpace(request.Color) ? null : request.Color.Trim().ToUpperInvariant();
        if (custom != null && !ExternalReviewPhaseColors.IsHex(custom))
            throw new ExternalReviewPhaseValidationException(nameof(request.Color), "Choose a color in #RRGGBB format.");
        await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            actor = await AuthorizeAsync(db, projectId, ExternalReviewRules.Setup, cancellationToken);
            if (!await permissions.IsAdministratorAsync(actor, cancellationToken)) throw Denied();
            // Serialize color allocation so simultaneous creates cannot receive the same automatic color.
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
            var phases = await db.ExternalReviewPhases.OrderBy(p => p.Id).ToListAsync(cancellationToken);
            var existing = request.Id.HasValue ? phases.SingleOrDefault(p => p.Id == request.Id) : null;
            if (request.Id.HasValue && existing is null) throw Changed();
            if (existing != null) CheckVersion(existing.RowVersion, request.RowVersion);
            if (phases.Any(p => p.Id != request.Id && string.Equals(p.Code, code, StringComparison.OrdinalIgnoreCase)))
                throw new ExternalReviewPhaseValidationException(nameof(request.Code), "This standard review phase code already exists.");
            var used = phases.Where(p => p.Id != request.Id)
                .Select(p => ExternalReviewPhaseColors.Resolve(p.Id, p.Color, p.AutomaticColor)).ToArray();
            if (custom != null && used.Contains(custom, StringComparer.OrdinalIgnoreCase))
                throw new ExternalReviewPhaseValidationException(nameof(request.Color), "This color is already used by another standard review phase. Choose a different color.");
            var entity = existing ?? new ExternalReviewPhase { CreatedById = actor };
            var automatic = existing == null ? ExternalReviewPhaseColors.NextAvailable(used) :
                ExternalReviewPhaseColors.Resolve(entity.Id, null, entity.AutomaticColor);
            if (custom == null && used.Contains(automatic, StringComparer.OrdinalIgnoreCase))
                automatic = ExternalReviewPhaseColors.NextAvailable(used);
            entity.Code = code; entity.Name = name; entity.ReportLabel = label;
            entity.Color = custom; entity.AutomaticColor = automatic;
            entity.SortOrder = request.SortOrder; entity.IsActive = request.IsActive;
            if (existing == null) db.Add(entity);
            try { await db.SaveChangesAsync(cancellationToken); await transaction.CommitAsync(cancellationToken); }
            catch (DbUpdateConcurrencyException ex) { throw Changed(ex); }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
            { throw new ExternalReviewPhaseValidationException(nameof(request.Code), "This standard review phase code already exists."); }
        });
    }

    // Keep existing callers on the same validation and transaction path as the draft editor.
    public async Task SaveMappingAsync(int projectId, int projectPhaseId, int? reviewPhaseId, byte[] rowVersion,
        CancellationToken cancellationToken = default)
    {
        await SaveMappingsAsync(projectId, [new(projectPhaseId, reviewPhaseId, rowVersion)], cancellationToken);
    }

    // Validate the whole draft before replacing alternate keys; both save stages share one transaction.
    public async Task<IReadOnlyList<ExternalReviewChildOption>> SaveMappingsAsync(int projectId,
        IReadOnlyList<ExternalReviewMappingSave> changes, CancellationToken cancellationToken = default)
    {
        await using var strategyDb = await factory.CreateDbContextAsync(cancellationToken);
        await AuthorizeAsync(strategyDb, projectId, ExternalReviewRules.Setup, cancellationToken);
        if (projectId <= 0) throw new InvalidOperationException("Choose a project before saving phase mappings.");
        var requests = changes.Select(c => c with { RowVersion = c.RowVersion?.ToArray() ?? [] }).ToArray();
        var childIds = requests.Select(c => c.ProjectPhaseId).ToArray();
        if (childIds.Distinct().Count() != childIds.Length)
            throw new InvalidOperationException("Submit each project phase only once.");
        return await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken);
            var actor = await AuthorizeAsync(db, projectId, ExternalReviewRules.Setup, cancellationToken);
            await RequireWritableProjectAsync(db, projectId, cancellationToken);
            if (!await db.Projects.AnyAsync(p => p.Id == projectId, cancellationToken) ||
                await db.ProjectPhases.CountAsync(p => p.ProjectId == projectId && childIds.Contains(p.Id), cancellationToken) != requests.Length)
                throw new InvalidOperationException("Choose project phases belonging to this project.");
            var mappings = await db.ExternalReviewPhaseMappings.Where(m => childIds.Contains(m.ProjectPhaseId))
                .ToDictionaryAsync(m => m.ProjectPhaseId, cancellationToken);
            var changed = new List<ExternalReviewMappingSave>();
            foreach (var request in requests)
            {
                if (mappings.TryGetValue(request.ProjectPhaseId, out var mapping))
                    CheckVersion(mapping.RowVersion, request.RowVersion);
                else if (request.RowVersion.Length > 0) throw Changed();
                if (mapping?.ReviewPhaseId != request.ReviewPhaseId) changed.Add(request);
            }
            var changedIds = changed.Select(c => c.ProjectPhaseId).ToArray();
            if (await db.ExternalReviews.AnyAsync(r => changedIds.Contains(r.ProjectPhaseId), cancellationToken))
                throw new InvalidOperationException("A changed mapping has reviews and cannot be reassigned or removed. Discard changes to reload the latest mappings.");
            var motherIds = changed.Where(c => c.ReviewPhaseId.HasValue).Select(c => c.ReviewPhaseId!.Value).Distinct().ToArray();
            if (await db.ExternalReviewPhases.CountAsync(p => motherIds.Contains(p.Id) && p.IsActive, cancellationToken) != motherIds.Length)
                throw new InvalidOperationException("Choose active standard review phases.");
            try
            {
                var replaced = changed.Where(c => mappings.ContainsKey(c.ProjectPhaseId)).Select(c => mappings[c.ProjectPhaseId]).ToArray();
                if (replaced.Length > 0) { db.RemoveRange(replaced); await db.SaveChangesAsync(cancellationToken); }
                var added = changed.Where(c => c.ReviewPhaseId.HasValue).Select(c => new ExternalReviewPhaseMapping
                {
                    ProjectPhaseId = c.ProjectPhaseId, ReviewPhaseId = c.ReviewPhaseId!.Value, CreatedById = actor
                }).ToArray();
                if (added.Length > 0) { db.AddRange(added); await db.SaveChangesAsync(cancellationToken); }
                var saved = await ReadChildrenAsync(db, projectId, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return saved;
            }
            catch (DbUpdateConcurrencyException ex) { throw Changed(ex); }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 547 or 2601 or 2627 })
            { throw new InvalidOperationException("A phase mapping changed or gained reviews. No mappings were saved. Discard changes to reload the latest mappings.", ex); }
        });
    }

    // Shared category masters require the existing database-backed administrator check on every save.
    public async Task SaveCategoryAsync(int projectId, ExternalReviewCategorySave request, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var actor = await AuthorizeAsync(db, projectId, ExternalReviewRules.Setup, cancellationToken);
        if (!await permissions.IsAdministratorAsync(actor, cancellationToken))
            throw new UnauthorizedAccessException("Only administrators can manage External Review categories.");
        // Apply the form's lower bound to both category creation and edits.
        if (request.SortOrder < 0) throw new ExternalReviewCategoryValidationException(ExternalReviewCategoryField.SortOrder, "Sort order must be zero or greater.");
        var category = request.Id.HasValue ? await db.ExternalReviewPhaseCategories.SingleOrDefaultAsync(c => c.Id == request.Id, cancellationToken) : null;
        if (request.Id.HasValue && category is null) throw Changed();
        if (category != null)
        {
            CheckVersion(category.RowVersion, request.RowVersion);
            if (category.ReviewPhaseId != request.ReviewPhaseId) throw new InvalidOperationException("A category cannot move to another standard review phase.");
        }
        else if (!await db.ExternalReviewPhases.AnyAsync(p => p.Id == request.ReviewPhaseId && p.IsActive, cancellationToken))
            throw new InvalidOperationException("Choose an active standard review phase.");
        var entity = category ?? new ExternalReviewPhaseCategory { ReviewPhaseId = request.ReviewPhaseId, CreatedById = actor };
        entity.Code = CategoryInput(ExternalReviewCategoryField.Code, () => Required(request.Code, 50, "Category code"));
        entity.NameJa = CategoryInput(ExternalReviewCategoryField.PrimaryName, () => Required(request.PrimaryName, 200, "Primary category name"));
        if (entity.Code.Any(c => c > 127)) throw new ExternalReviewCategoryValidationException(ExternalReviewCategoryField.Code, "Use only ASCII characters in the category code.");
        entity.NameEn = CategoryInput(ExternalReviewCategoryField.SecondaryName, () => Optional(request.SecondaryName, 300, "Secondary category name"));
        entity.SortOrder = request.SortOrder; entity.IsActive = request.IsActive;
        await ValidateCategoryUniquenessAsync(db, entity, cancellationToken);
        if (category is null) db.Add(entity);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException ex) { throw Changed(ex); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // A concurrent insert may win after preflight. Identify the conflicting field using saved data.
            await ValidateCategoryUniquenessAsync(db, entity, cancellationToken);
            throw new InvalidOperationException("This category code or primary name already exists under the standard review phase.", ex);
        }
    }

    private static T CategoryInput<T>(ExternalReviewCategoryField field, Func<T> read)
    {
        try { return read(); }
        catch (InvalidOperationException ex) { throw new ExternalReviewCategoryValidationException(field, ex.Message); }
    }

    private static async Task ValidateCategoryUniquenessAsync(ApplicationDbContext db, ExternalReviewPhaseCategory category, CancellationToken cancellationToken)
    {
        // SQL uses the same case-insensitive collation as the unique indexes; inactive categories still reserve their references.
        var others = db.ExternalReviewPhaseCategories.Where(c => c.ReviewPhaseId == category.ReviewPhaseId && c.Id != category.Id);
        if (await others.AnyAsync(c => c.Code == category.Code, cancellationToken))
            throw new ExternalReviewCategoryValidationException(ExternalReviewCategoryField.Code, "This category code already exists under the standard review phase.");
        if (await others.AnyAsync(c => c.NameJa == category.NameJa, cancellationToken))
            throw new ExternalReviewCategoryValidationException(ExternalReviewCategoryField.PrimaryName, "This primary name already exists under the standard review phase.");
    }
}
