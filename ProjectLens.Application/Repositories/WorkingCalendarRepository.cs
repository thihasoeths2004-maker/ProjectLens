using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;

namespace ProjectLens.Application.Repositories;

public partial class WorkingCalendarRepository : IWorkingCalendarRepository, IHolidayRepository
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;

    public WorkingCalendarRepository(
        IDbContextFactory<ApplicationDbContext> factory)
    {
        _factory = factory;
    }

    public async Task<WorkingCalendar?> GetByDateAsync(DateTime date)
    {
        await using var context =
            await _factory.CreateDbContextAsync();

        var start = date.Date;
        var end = start.AddDays(1);

        return await context.WorkingCalendars
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.Date >= start &&
                x.Date < end);
    }

    public async Task<List<WorkingCalendar>> GetByDateRangeAsync(
        DateTime startDate,
        DateTime endDate)
    {
        await using var context =
            await _factory.CreateDbContextAsync();

        var start = startDate.Date;
        var end = endDate.Date;

        return await context.WorkingCalendars
            .AsNoTracking()
            .Where(x =>
                x.Date >= start &&
                x.Date.Date <= end)
            .OrderBy(x => x.Date)
            .ToListAsync();
    }

    public async Task<bool> IsNonWorkingDayAsync(
        DateTime date)
    {
        var targetDate = date.Date;

        // Saturday
        if (targetDate.DayOfWeek == DayOfWeek.Saturday)
            return true;

        // Sunday
        if (targetDate.DayOfWeek == DayOfWeek.Sunday)
            return true;

        await using var context =
            await _factory.CreateDbContextAsync();

        return await context.WorkingCalendars
            .AsNoTracking()
            .AnyAsync(x =>
                x.Date.Date == targetDate &&
                x.IsNonWorkingDay);
    }

    public async Task<List<WorkingCalendar>> GetAllAsync()
    {
        await using var context =
            await _factory.CreateDbContextAsync();

        return await context.WorkingCalendars
            .AsNoTracking()
            .OrderBy(x => x.Date)
            .ToListAsync();
    }
}
