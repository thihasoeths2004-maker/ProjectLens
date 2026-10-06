using System.Data;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Repositories;

public partial class WorkingCalendarRepository
{
    private static readonly Expression<Func<WorkingCalendar, HolidayEntry>> HolidayProjection =
        entry => new(entry.Id, entry.Date, entry.Name, entry.IsNonWorkingDay, entry.Description);
    private static HolidayEntry Snapshot(WorkingCalendar entry) =>
        new(entry.Id, entry.Date, entry.Name, entry.IsNonWorkingDay, entry.Description);
    private static void Assign(WorkingCalendar entry, HolidayValues values)
    {
        entry.Date = values.Date!.Value.Date;
        entry.Name = values.Name!;
        entry.IsNonWorkingDay = values.IsNonWorkingDay!.Value;
        entry.Description = values.Description;
    }

    public async Task<List<HolidayEntry>> GetHolidaysAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.WorkingCalendars.AsNoTracking().OrderBy(r => r.Date).ThenBy(r => r.Id)
            .Select(HolidayProjection).ToListAsync();
    }

    public async Task<List<HolidayEntry>> GetHolidaysForDatesAsync(IEnumerable<DateTime> dates)
    {
        var requested = dates.Select(d => d.Date).ToHashSet();
        if (requested.Count == 0) return [];
        var first = requested.Min(); var last = requested.Max();
        await using var db = await _factory.CreateDbContextAsync();
        var entries = await db.WorkingCalendars.AsNoTracking().Where(r => r.Date >= first && r.Date.Date <= last)
            .Select(HolidayProjection).ToListAsync();
        return entries.Where(r => requested.Contains(r.Date.Date)).ToList();
    }

    public async Task<HolidayEntry> SaveHolidayAsync(HolidayValues values, HolidayEntry? original)
    {
        values = HolidayRules.Normalize(values);
        var errors = HolidayRules.Validate(values);
        if (errors.Count > 0) throw new InvalidOperationException(string.Join(" ", errors));
        var date = values.Date!.Value;
        HolidayEntry? attempted = null;
        await using var strategyDb = await _factory.CreateDbContextAsync();
        return await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await _factory.CreateDbContextAsync();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var records = await db.WorkingCalendars.Where(r => r.Date.Date == date ||
                (original != null && r.Id == original.Id) || (attempted != null && r.Id == attempted.Id)).ToListAsync();
            // A retry after an ambiguous commit accepts only this invocation's exact saved identity and values.
            if (attempted != null && records.Any(r => Snapshot(r) == attempted))
            { await transaction.CommitAsync(); return attempted; }
            var entity = original == null ? new WorkingCalendar() : records.SingleOrDefault(r => r.Id == original.Id);
            if (original != null && (entity == null || Snapshot(entity) != original))
                throw new InvalidOperationException("This holiday changed or was removed. Refresh the list before editing again.");
            if (records.Any(r => r.Date.Date == date && r.Id != entity!.Id))
                throw new InvalidOperationException("A calendar entry already exists for this date.");
            Assign(entity!, values);
            if (original == null) db.WorkingCalendars.Add(entity!);
            await db.SaveChangesAsync();
            attempted = Snapshot(entity!);
            await transaction.CommitAsync();
            return attempted;
        });
    }

    public async Task DeleteHolidayAsync(HolidayEntry original)
    {
        var attempted = false;
        await using var strategyDb = await _factory.CreateDbContextAsync();
        await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await _factory.CreateDbContextAsync();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var entry = await db.WorkingCalendars.SingleOrDefaultAsync(r => r.Id == original.Id);
            if (attempted && entry == null) { await transaction.CommitAsync(); return; }
            if (entry == null || Snapshot(entry) != original)
                throw new InvalidOperationException("This holiday changed or was removed. Refresh the list before deleting again.");
            db.WorkingCalendars.Remove(entry);
            await db.SaveChangesAsync();
            attempted = true;
            await transaction.CommitAsync();
        });
    }

    public async Task<HolidayImportResult> ImportHolidaysAsync(HolidayImportPreview preview)
    {
        // Preflight also protects the bounded query below from malformed/empty requests.
        HolidayRules.EnsurePreviewUnchanged(preview,
            HolidayRules.Preview(preview.Rows.Select(r => r.Source).ToArray(),
                preview.Rows.Where(r => r.Original != null).Select(r => r.Original!).ToArray(), preview.UpdateExisting));
        var dates = preview.Rows.Select(r => r.Source.Values.Date!.Value.Date).ToHashSet();
        var first = dates.Min(); var last = dates.Max();
        var attempted = new Dictionary<DateTime, HolidayEntry>();
        var result = new HolidayImportResult(preview.Created, preview.Updated, preview.Skipped);
        await using var strategyDb = await _factory.CreateDbContextAsync();
        return await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await _factory.CreateDbContextAsync();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var records = (await db.WorkingCalendars.Where(r => r.Date >= first && r.Date.Date <= last).ToListAsync())
                .Where(r => dates.Contains(r.Date.Date)).ToList();
            if (attempted.Count > 0 && preview.Rows.All(row =>
                row.Action == HolidayImportAction.Skipped
                    ? records.Count(r => r.Date.Date == row.Source.Values.Date) == 1 && records.Any(r => Snapshot(r) == row.Original)
                    : attempted.TryGetValue(row.Source.Values.Date!.Value, out var saved) &&
                        records.Count(r => r.Date.Date == row.Source.Values.Date) == 1 && records.Any(r => Snapshot(r) == saved)))
            { await transaction.CommitAsync(); return result; }
            var current = HolidayRules.Preview(preview.Rows.Select(r => r.Source).ToArray(),
                records.Select(Snapshot).ToArray(), preview.UpdateExisting);
            HolidayRules.EnsurePreviewUnchanged(preview, current);
            var changed = new List<WorkingCalendar>();
            foreach (var row in current.Rows.Where(r => r.Action is HolidayImportAction.New or HolidayImportAction.Update))
            {
                var entity = row.Original == null ? new WorkingCalendar() : records.Single(r => r.Id == row.Original.Id);
                Assign(entity, row.Source.Values);
                if (row.Action == HolidayImportAction.New) db.WorkingCalendars.Add(entity);
                changed.Add(entity);
            }
            await db.SaveChangesAsync();
            attempted = changed.ToDictionary(r => r.Date.Date, Snapshot);
            await transaction.CommitAsync();
            return result;
        });
    }
}
