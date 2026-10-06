using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using ProjectLens.Application.Repositories;
using ProjectLens.Application.Services;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

// Opt-in only. CRUD is confined to a GUID-named test database, never the configured application database.
internal static class HolidayDatabaseChecks
{
    public static async Task RunAsync()
    {
        var config = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("ProjectLens"))
            .AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json", optional: true).AddEnvironmentVariables().Build();
        var connection = new SqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection")) { InitialCatalog = "master", ConnectTimeout = 5 };
        const string prefix = "ProjectLens_HolidayChecks_";
        var name = prefix + Guid.NewGuid().ToString("N");
        await using var master = new SqlConnection(connection.ConnectionString);
        await master.OpenAsync();
        using (var create = master.CreateCommand()) { create.CommandText = $"CREATE DATABASE [{name}]"; await create.ExecuteNonQueryAsync(); }
        try
        {
            connection.InitialCatalog = name;
            var fail = new FailAfterSave();
            var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection.ConnectionString, sql => sql.EnableRetryOnFailure())
                .AddInterceptors(fail).Options;
            var factory = new Factory(options);
            await using (var setup = factory.CreateDbContext())
                await setup.Database.ExecuteSqlRawAsync("""
                    CREATE TABLE dbo.WorkingCalendars (Id int IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    [Date] datetime2 NOT NULL, [Name] nvarchar(max) NOT NULL, IsNonWorkingDay bit NOT NULL, Description nvarchar(max) NULL);
                    CREATE UNIQUE INDEX IX_WorkingCalendars_Date ON dbo.WorkingCalendars([Date]);
                    """);
            var repository = new WorkingCalendarRepository(factory);
            var passed = 0;
            void Check(bool condition, string label) { if (!condition) throw new InvalidOperationException(label); passed++; Console.WriteLine("PASS: " + label); }
            async Task Reject(Func<Task> action, string label)
            { var rejected = false; try { await action(); } catch (InvalidOperationException) { rejected = true; } Check(rejected, label); }
            var date = new DateTime(2026, 1, 1);
            var original = await repository.SaveHolidayAsync(new(date.AddHours(12), "  နှစ်သစ်ကူး  ", true, "  Myanmar public holiday  "), null);
            Check(original.Id > 0 && original.Date == date && original.Name == "နှစ်သစ်ကူး" && original.Description == "Myanmar public holiday", "Holiday SQL create stores identity, whole date and trimmed Unicode values");
            await Reject(async () => await repository.SaveHolidayAsync(new(date, "Duplicate", true, null), null), "Holiday SQL rejects a duplicate create date");
            var second = await repository.SaveHolidayAsync(new(date.AddDays(1), "Second", false, null), null);
            await Reject(async () => await repository.SaveHolidayAsync(new(date, "Conflicting edit", false, null), second), "Holiday SQL rejects an edit onto another date");
            var updated = await repository.SaveHolidayAsync(new(date, "Updated", false, "Updated description"), original);
            Check(updated.Id == original.Id && !updated.IsNonWorkingDay && (await repository.GetHolidaysAsync()).Count == 2, "Holiday SQL update preserves identity and persists flag 0");
            await Reject(async () => await repository.SaveHolidayAsync(new(date, "Stale overwrite", true, null), original), "Holiday SQL rejects a stale editor snapshot");
            await Reject(() => repository.DeleteHolidayAsync(original), "Holiday SQL rejects a stale delete snapshot");
            await using (var legacy = factory.CreateDbContext())
                await legacy.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.WorkingCalendars SET [Date]={second.Date.AddHours(14)} WHERE Id={second.Id}");
            await Reject(async () => await repository.SaveHolidayAsync(new(second.Date, "Same legacy day", true, null), null), "Holiday SQL matches legacy non-midnight dates as duplicates");
            second = (await repository.GetHolidaysAsync()).Single(r => r.Id == second.Id);
            HolidayImportRow Row(int row, DateTime day, string title, bool flag) => new(row, day.ToString("yyyy-MM-dd"), new(day, title, flag, null), []);
            var rows = new[] { Row(2, date, "Imported update", true), Row(4, date.AddDays(4), "New imported holiday", true), Row(7, second.Date.Date, second.Name, false) };
            var preview = HolidayRules.Preview(rows, await repository.GetHolidaysForDatesAsync(rows.Select(r => r.Values.Date!.Value)), true);
            var result = await repository.ImportHolidaysAsync(preview);
            Check(result == new HolidayImportResult(1, 1, 1) && (await repository.GetHolidaysAsync()).Count == 3, "Holiday SQL imports new/update/unchanged rows with accurate counts");
            var raceRows = new[] { Row(2, date, "Racing update", true), Row(3, date.AddDays(10), "Should not insert", true) };
            var racePreview = HolidayRules.Preview(raceRows, await repository.GetHolidaysForDatesAsync(raceRows.Select(r => r.Values.Date!.Value)), true);
            var current = (await repository.GetHolidaysAsync()).Single(r => r.Date == date);
            await repository.SaveHolidayAsync(new(date, "Other editor", true, null), current);
            await Reject(async () => await repository.ImportHolidaysAsync(racePreview), "Holiday SQL rechecks changed records after preview and rejects the entire batch");
            Check(!(await repository.GetHolidaysAsync()).Any(r => r.Name == "Should not insert"), "A stale holiday import inserts no partial records");
            var rollbackRows = new[] { Row(2, date.AddDays(20), "Rollback 1", true), Row(3, date.AddDays(21), "Rollback 2", false) };
            var rollbackPreview = HolidayRules.Preview(rollbackRows, [], false);
            fail.Enabled = true;
            await Reject(async () => await repository.ImportHolidaysAsync(rollbackPreview), "Holiday SQL transaction fails after executed inserts in the rollback test");
            fail.Enabled = false;
            Check(!(await repository.GetHolidaysAsync()).Any(r => r.Name.StartsWith("Rollback")), "Holiday SQL rolls back every row when saving the batch fails");
            var calculator = new WorkingCalendarService(repository, null!); // day-only APIs do not read settings
            Check(!await calculator.IsWorkingDayAsync(date) && await calculator.IsWorkingDayAsync(second.Date.Date) &&
                !await calculator.IsWorkingDayAsync(new DateTime(2026, 1, 3)), "Existing calculations immediately reflect flag 1, flag 0 and weekend rules");
            await repository.DeleteHolidayAsync((await repository.GetHolidaysAsync()).Single(r => r.Date == date));
            Check(await calculator.IsWorkingDayAsync(date), "Deleting a weekday holiday makes it working on the next calculation");
            await repository.DeleteHolidayAsync(second);
            await Reject(() => repository.DeleteHolidayAsync(second), "An already removed holiday returns a useful conflict instead of a silent delete");
            Console.WriteLine($"All {passed} holiday SQL checks passed in the isolated test database.");
        }
        finally
        {
            // Verify the exact disposable name before cleanup; application data is never a target.
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || !Guid.TryParseExact(name[prefix.Length..], "N", out _))
                throw new InvalidOperationException("Unexpected test database name; cleanup refused.");
            SqlConnection.ClearAllPools();
            using var drop = master.CreateCommand();
            drop.CommandText = $"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]";
            await drop.ExecuteNonQueryAsync();
            Console.WriteLine("Isolated Holiday test database removed.");
        }
    }
    private sealed class Factory(DbContextOptions<ApplicationDbContext> options) : IDbContextFactory<ApplicationDbContext>
    { public ApplicationDbContext CreateDbContext() => new(options); }
    private sealed class FailAfterSave : SaveChangesInterceptor
    {
        public bool Enabled;
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken token = default) =>
            Enabled ? throw new InvalidOperationException("Injected failure after SQL inserts, before commit.") : ValueTask.FromResult(result);
    }
}
