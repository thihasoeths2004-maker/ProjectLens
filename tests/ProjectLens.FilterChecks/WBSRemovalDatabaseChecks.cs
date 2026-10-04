using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using ProjectLens.Application.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;

// Uses connection-local SQL Server temporary tables only. Project tables and
// project records are never written by these integration checks.
internal static class WBSRemovalDatabaseChecks
{
    public static async Task RunAsync()
    {
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Development";
        var config = new ConfigurationBuilder().SetBasePath(Path.Combine(Directory.GetCurrentDirectory(), "ProjectLens"))
            .AddJsonFile("appsettings.json").AddJsonFile($"appsettings.{environment}.json", optional: true)
            .AddEnvironmentVariables().Build();
        var connectionString = new SqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection")) { ConnectTimeout = 5 };
        await using var connection = new SqlConnection(connectionString.ConnectionString);
        await connection.OpenAsync();
        var failure = new DeleteFailureInterceptor();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(connection, sql => sql.EnableRetryOnFailure()).AddInterceptors(failure).Options;
        var repository = new WBSRepository(new TemporaryFactory(options));
        var passed = 0;
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("FAIL: " + message);
            passed++;
            Console.WriteLine("PASS: " + message);
        }
        async Task Execute(string sql)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
        async Task<int> Count(string table, string predicate = "1=1")
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM [{table}] WHERE {predicate}";
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }
        await Execute("""
            CREATE TABLE #RemovalTasks (Id int PRIMARY KEY);
            CREATE TABLE #RemovalPhases (Id int PRIMARY KEY, ProjectId int NOT NULL);
            CREATE TABLE #RemovalFields (Id int PRIMARY KEY, ProjectPhaseId int NOT NULL);
            CREATE TABLE #RemovalDetails (Id int PRIMARY KEY, TaskId int NOT NULL, ProjectPhaseId int NOT NULL);
            CREATE INDEX IX_RemovalDetails_TaskId ON #RemovalDetails(TaskId);
            CREATE TABLE #RemovalValues (Id int PRIMARY KEY, TaskId int NOT NULL, CustomFieldId int NOT NULL, Value nvarchar(100) NOT NULL);
            CREATE INDEX IX_RemovalValues_TaskId ON #RemovalValues(TaskId);
            INSERT #RemovalPhases VALUES (1001,1),(1002,1),(1003,1),(2001,2);
            INSERT #RemovalFields VALUES (301,1001),(302,1002),(303,1003),(401,2001);
            INSERT #RemovalTasks VALUES (1700000101),(1700000102),(1700000103),(1700000104);
            INSERT #RemovalDetails VALUES (1,1700000101,1001),(2,1700000101,1002),
                (3,1700000102,1001),(4,1700000102,2001),(5,1700000103,2001),(6,1700000104,1001);
            INSERT #RemovalValues VALUES (1,1700000101,301,N'Visible'),(2,1700000101,302,N'Hidden'),
                (3,1700000101,303,N'Empty phase'),(4,1700000102,301,N'Project one'),
                (5,1700000102,401,N'Project two'),(6,1700000103,401,N'Outside project'),
                (7,1700000104,301,N'Remove'),(8,1700000104,401,N'Keep without detail');
            """);

        // Fail after the custom-value DELETE, and after both child DELETEs.
        foreach (var failingTable in new[] { "#RemovalDetails", "#RemovalTasks" })
        {
            failure.Table = failingTable;
            var failed = false;
            try { await repository.RemoveWBSRowAsync(1, 1700000101); }
            catch (InvalidOperationException ex) when (ex.Message == "Injected deletion failure") { failed = true; }
            failure.Table = null;
            Check(failed && await Count("#RemovalTasks", "Id=1700000101") == 1 &&
                await Count("#RemovalDetails", "TaskId=1700000101") == 2 &&
                await Count("#RemovalValues", "TaskId=1700000101") == 3,
                $"Failure deleting {failingTable} rolls back every previously deleted row");
            // A fresh removal later succeeds, proving failed transactions release their lock.
        }
        Check(await repository.RemoveWBSRowAsync(1, 1700000101) &&
            await Count("#RemovalTasks", "Id=1700000101") == 0 &&
            await Count("#RemovalDetails", "TaskId=1700000101") == 0 &&
            await Count("#RemovalValues", "TaskId=1700000101") == 0,
            "Removing a project-only task deletes all phases, hidden values, empty-phase values, and its parent");
        Check(!await repository.RemoveWBSRowAsync(1, 1700000101), "Repeated removal is an idempotent no-op");
        Check(await repository.RemoveWBSRowAsync(1, 1700000102) &&
            await Count("#RemovalTasks", "Id=1700000102") == 1 &&
            await Count("#RemovalDetails", "TaskId=1700000102 AND ProjectPhaseId=2001") == 1 &&
            await Count("#RemovalDetails", "TaskId=1700000102 AND ProjectPhaseId=1001") == 0 &&
            await Count("#RemovalValues", "TaskId=1700000102 AND CustomFieldId=401") == 1 &&
            await Count("#RemovalValues", "TaskId=1700000102 AND CustomFieldId=301") == 0,
            "Removing a shared task preserves the other project's phase, value, and parent task");
        Check(!await repository.RemoveWBSRowAsync(1, 1700000103) &&
            await Count("#RemovalTasks", "Id=1700000103") == 1 &&
            await Count("#RemovalDetails", "TaskId=1700000103") == 1 &&
            await Count("#RemovalValues", "TaskId=1700000103") == 1,
            "A task outside the selected project cannot be removed");
        Check(await repository.RemoveWBSRowAsync(1, 1700000104) &&
            await Count("#RemovalTasks", "Id=1700000104") == 1 &&
            await Count("#RemovalDetails", "TaskId=1700000104") == 0 &&
            await Count("#RemovalValues", "TaskId=1700000104 AND CustomFieldId=401") == 1,
            "Other-project custom values retain their parent even without a phase detail");
        Check(await Count("#RemovalPhases") == 4 && await Count("#RemovalFields") == 4,
            "Task removal preserves every project phase and custom-field definition");
        foreach (var ids in new[] { (0, 1700000103), (1, 0), (-1, 1700000103) })
        {
            var rejected = false;
            try { await repository.RemoveWBSRowAsync(ids.Item1, ids.Item2); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, "Invalid task/project identifiers are rejected before issuing deletion queries");
        }
        Console.WriteLine($"All {passed} SQL Server removal checks passed using temporary tables only.");
    }

    private sealed class TemporaryFactory(DbContextOptions<ApplicationDbContext> options) : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() => new TemporaryContext(options);
    }
    private sealed class TemporaryContext(DbContextOptions<ApplicationDbContext> options) : ApplicationDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Tasks>().ToTable("#RemovalTasks");
            modelBuilder.Entity<TaskDetail>().ToTable("#RemovalDetails");
            modelBuilder.Entity<TaskCustomValue>().ToTable("#RemovalValues");
            modelBuilder.Entity<ProjectPhase>().ToTable("#RemovalPhases");
            modelBuilder.Entity<ProjectPhaseCustomField>().ToTable("#RemovalFields");
        }
    }
    private sealed class DeleteFailureInterceptor : DbCommandInterceptor
    {
        public string? Table { get; set; }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Table != null && command.CommandText.Contains("DELETE", StringComparison.Ordinal) && command.CommandText.Contains(Table, StringComparison.Ordinal))
                throw new InvalidOperationException("Injected deletion failure");
            return ValueTask.FromResult(result);
        }
    }
}
