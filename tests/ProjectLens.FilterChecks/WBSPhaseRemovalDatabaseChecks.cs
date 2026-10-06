using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using ProjectLens.Application.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.DTOs;

// Explicit opt-in integration checks. All writes use connection-local temporary
// tables, never the application's project records or permanent schema.
internal static class WBSPhaseRemovalDatabaseChecks
{
    private const int TaskId = 1700100101;
    private const int SinglePhaseTaskId = 1700100102;
    private static readonly DateTime Start = new(2026, 10, 1);
    private static readonly DateTime End = new(2026, 10, 2);

    public static async Task RunAsync()
    {
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Development";
        var config = new ConfigurationBuilder().SetBasePath(Path.Combine(Directory.GetCurrentDirectory(), "ProjectLens"))
            .AddJsonFile("appsettings.json").AddJsonFile($"appsettings.{environment}.json", optional: true)
            .AddEnvironmentVariables().Build();
        var connectionString = new SqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection")) { ConnectTimeout = 5 };
        await using var connection = new SqlConnection(connectionString.ConnectionString);
        await connection.OpenAsync();
        var commands = new FailureInterceptor();
        var commits = new CommitFailureInterceptor();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(connection, sql =>
            {
                // Separate commands let failure injection occur after an actual
                // child DELETE has completed, rather than before a mixed batch.
                sql.MaxBatchSize(1);
                sql.ExecutionStrategy(dependencies => new InjectedRetryStrategy(dependencies));
            })
            .AddInterceptors(commands, commits).Options;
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
        async Task<string> State()
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT (SELECT * FROM #PhaseRemovalTasks ORDER BY Id FOR JSON PATH),
                       (SELECT * FROM #PhaseRemovalDetails ORDER BY Id FOR JSON PATH),
                       (SELECT * FROM #PhaseRemovalValues ORDER BY Id FOR JSON PATH);
                """;
            await using var reader = await command.ExecuteReaderAsync();
            await reader.ReadAsync();
            return string.Join("\n", Enumerable.Range(0, 3).Select(reader.GetString));
        }
        async Task Reset()
        {
            commands.Failure = null;
            commits.FailBeforeCommit = false;
            commits.FailAfterCommitOnce = false;
            commits.AfterCommit = null;
            await Execute($"""
                DELETE FROM #PhaseRemovalValues;
                DELETE FROM #PhaseRemovalDetails;
                DELETE FROM #PhaseRemovalTasks;
                INSERT #PhaseRemovalTasks VALUES ({TaskId},N'Mixed task'),({SinglePhaseTaskId},N'Single phase task');
                SET IDENTITY_INSERT #PhaseRemovalDetails ON;
                INSERT #PhaseRemovalDetails (Id,TaskId,ProjectPhaseId,PlanStartDate,PlanEndDate,StaffId,InternalReviewerId,ManHours,TaskStatus,Remark)
                SELECT Id,TaskId,PhaseId,'20261001','20261002',501,502,8,0,N'Original'
                FROM (VALUES (11,{TaskId},1001),(12,{TaskId},1002),(13,{TaskId},2001),(21,{SinglePhaseTaskId},1001)) AS seed(Id,TaskId,PhaseId);
                SET IDENTITY_INSERT #PhaseRemovalDetails OFF;
                SET IDENTITY_INSERT #PhaseRemovalValues ON;
                INSERT #PhaseRemovalValues (Id,TaskId,CustomFieldId,Value) VALUES
                    (1,{TaskId},301,N'Visible'),(2,{TaskId},302,N'Hidden'),
                    (3,{TaskId},303,N'Keep'),(4,{TaskId},401,N'Other project'),
                    (5,{SinglePhaseTaskId},301,N'Visible'),(6,{SinglePhaseTaskId},302,N'Hidden');
                SET IDENTITY_INSERT #PhaseRemovalValues OFF;
                """);
        }
        await Execute("""
            CREATE TABLE #PhaseRemovalTasks (Id int PRIMARY KEY, Name nvarchar(200) NOT NULL);
            CREATE TABLE #PhaseRemovalPhases (Id int PRIMARY KEY, ProjectId int NOT NULL, PhaseMasterId int NOT NULL);
            CREATE TABLE #PhaseRemovalFields (Id int PRIMARY KEY, ProjectPhaseId int NOT NULL,
                FieldName nvarchar(200) NOT NULL, DataType nvarchar(50) NOT NULL,
                IsRequired bit NOT NULL, ShowInGrid bit NOT NULL, DisplayOrder int NOT NULL,
                Placeholder nvarchar(100) NULL, Unit nvarchar(100) NULL);
            CREATE TABLE #PhaseRemovalDetails (Id int IDENTITY PRIMARY KEY, TaskId int NOT NULL, ProjectPhaseId int NOT NULL,
                PlanStartDate datetime2 NOT NULL, PlanEndDate datetime2 NOT NULL, ActualStartDate datetime2 NULL,
                ActualEndDate datetime2 NULL, StaffId int NOT NULL, InternalReviewerId int NOT NULL,
                ManHours decimal(18,2) NULL, ActualManHours decimal(18,2) NULL, TaskStatus tinyint NOT NULL, Remark nvarchar(max) NULL,
                MemberAssignedProjectId int NULL);
            CREATE INDEX IX_PhaseRemovalDetails_TaskId ON #PhaseRemovalDetails(TaskId);
            CREATE TABLE #PhaseRemovalValues (Id int IDENTITY PRIMARY KEY, TaskId int NOT NULL,
                CustomFieldId int NOT NULL, Value nvarchar(max) NOT NULL);
            CREATE INDEX IX_PhaseRemovalValues_TaskId ON #PhaseRemovalValues(TaskId);
            CREATE TABLE #PhaseRemovalStaff (Id int PRIMARY KEY, StaffId nvarchar(100) NOT NULL, Name nvarchar(100) NOT NULL, PhotoUrl nvarchar(max) NULL);
            CREATE TABLE #PhaseRemovalRoles (Id int PRIMARY KEY, Name nvarchar(100) NOT NULL);
            CREATE TABLE #PhaseRemovalMembers (Id int PRIMARY KEY, StaffId int NOT NULL, RoleId int NOT NULL, IsCurrent bit NOT NULL);
            INSERT #PhaseRemovalStaff VALUES (501,N'EMP501',N'Assignee',NULL),(502,N'EMP502',N'Reviewer',NULL);
            INSERT #PhaseRemovalPhases VALUES (1001,1,1),(1002,1,2),(1003,1,3),(2001,2,1);
            INSERT #PhaseRemovalFields (Id,ProjectPhaseId,FieldName,DataType,IsRequired,ShowInGrid,DisplayOrder) VALUES
                (301,1001,N'Same field name',N'text',1,1,1),(302,1001,N'Hidden field',N'text',1,0,2),
                (303,1002,N'Same field name',N'text',0,1,1),(304,1003,N'New field',N'text',0,1,1),
                (401,2001,N'Same field name',N'text',0,1,1);
            """);

        // Three failure positions exercise the transaction across child deletion,
        // subsequent tracked SaveChanges, and the final commit boundary.
        foreach (var position in new[] { "detail-delete", "save-after-delete", "commit" })
        {
            await Reset();
            var original = await State();
            commands.Failure = position == "commit" ? null : position;
            commits.FailBeforeCommit = position == "commit";
            var failed = false;
            try { await repository.UpdateWBSRowAsync(MixedRequest()); }
            catch (Exception ex) when (ex.GetBaseException() is InjectedFailureException) { failed = true; }
            commands.Failure = null;
            commits.FailBeforeCommit = false;
            Check(failed && await State() == original, $"Failure at {position} rolls back removal, edits, additions, and custom values together");
        }

        await Reset();
        var result = await repository.UpdateWBSRowAsync(MixedRequest());
        Check(result.RemovedPhaseIds.SetEquals([1001]) && !result.TaskDetailIds.ContainsKey(1001) &&
            result.TaskDetailIds.GetValueOrDefault(1003) > 0,
            "Mixed Save reports the removed phase and generated replacement detail identity");
        Check(await Count("#PhaseRemovalDetails", $"TaskId={TaskId} AND ProjectPhaseId=1001") == 0 &&
            await Count("#PhaseRemovalValues", $"TaskId={TaskId} AND CustomFieldId IN (301,302)") == 0,
            "Phase removal deletes visible and hidden values belonging to only that task phase");
        Check(await Count("#PhaseRemovalDetails", $"TaskId={TaskId} AND ProjectPhaseId=1002 AND Remark=N'Edited'") == 1 &&
            await Count("#PhaseRemovalValues", $"TaskId={TaskId} AND CustomFieldId=303 AND Value=N'Changed'") == 1 &&
            await Count("#PhaseRemovalDetails", $"TaskId={TaskId} AND ProjectPhaseId=1003") == 1 &&
            await Count("#PhaseRemovalValues", $"TaskId={TaskId} AND CustomFieldId=304 AND Value=N'New'") == 1,
            "The same transaction commits the retained phase edit and new phase with custom values");
        Check(await Count("#PhaseRemovalDetails", $"TaskId={TaskId} AND ProjectPhaseId=2001") == 1 &&
            await Count("#PhaseRemovalValues", $"TaskId={TaskId} AND CustomFieldId=401 AND Value=N'Other project'") == 1 &&
            await Count("#PhaseRemovalDetails", $"TaskId={SinglePhaseTaskId} AND ProjectPhaseId=1001") == 1 &&
            await Count("#PhaseRemovalValues", $"TaskId={SinglePhaseTaskId} AND CustomFieldId IN (301,302)") == 2 &&
            await Count("#PhaseRemovalTasks") == 2,
            "Shared-project records, another task's identical phase, and task parents are preserved");

        await Reset();
        var beforeLastPhase = await State();
        var lastPhaseRejected = await Rejected(repository, SinglePhaseRemoval());
        Check(lastPhaseRejected && await State() == beforeLastPhase,
            "Server rejects removal of the last selected-project phase without changing any records");
        var replacementRequest = SinglePhaseRemoval();
        replacementRequest.Phases.Add(NewPhase());
        var replacementResult = await repository.UpdateWBSRowAsync(replacementRequest);
        Check(replacementResult.RemovedPhaseIds.SetEquals([1001]) &&
            replacementResult.TaskDetailIds.GetValueOrDefault(1003) > 0 &&
            await Count("#PhaseRemovalDetails", $"TaskId={SinglePhaseTaskId} AND ProjectPhaseId=1001") == 0 &&
            await Count("#PhaseRemovalDetails", $"TaskId={SinglePhaseTaskId} AND ProjectPhaseId=1003") == 1,
            "Adding a replacement allows the last old phase to be removed in the same Save");

        foreach (var change in new[] { "hidden-value", "detail-identity", "outside-project", "field-definition" })
        {
            await Reset();
            var request = MixedRequest();
            switch (change)
            {
                case "hidden-value": await Execute($"UPDATE #PhaseRemovalValues SET Value=N'Concurrent hidden edit' WHERE TaskId={TaskId} AND CustomFieldId=302"); break;
                case "detail-identity": await Execute($"DELETE FROM #PhaseRemovalDetails WHERE Id=11; INSERT #PhaseRemovalDetails (TaskId,ProjectPhaseId,PlanStartDate,PlanEndDate,StaffId,InternalReviewerId,ManHours,TaskStatus,Remark) VALUES ({TaskId},1001,'20261001','20261002',501,502,8,0,N'Original')"); break;
                case "outside-project": request.ProjectId = 2; break;
                case "field-definition": request.Phases[0].Original.CustomValues.Remove(302); break;
            }
            var original = await State();
            Check(await Rejected(repository, request) && await State() == original,
                $"Stale or invalid removal ({change}) rejects the complete mixed Save without partial writes");
        }

        // Required fields and selected staff are irrelevant when deleting their
        // phase; only the exact loaded original snapshot should be compared.
        await Reset();
        await Execute($"UPDATE #PhaseRemovalValues SET Value=N'' WHERE TaskId={TaskId} AND CustomFieldId IN (301,302); UPDATE #PhaseRemovalDetails SET StaffId=999 WHERE Id=11");
        var missingRequired = MixedRequest();
        missingRequired.Phases[0].Original.AssigneeId = 999;
        missingRequired.Phases[0].Original.CustomValues[301] = "";
        missingRequired.Phases[0].Original.CustomValues[302] = "";
        missingRequired.Phases[0].Values = new();
        await repository.UpdateWBSRowAsync(missingRequired);
        Check(await Count("#PhaseRemovalDetails", "Id=11") == 0,
            "Removed phases do not require valid editor values, required-field completion, or existing staff");

        await Reset();
        commits.FailAfterCommitOnce = true;
        var replayResult = await repository.UpdateWBSRowAsync(MixedRequest());
        Check(commits.InjectedAfterCommit == 1 && replayResult.RemovedPhaseIds.SetEquals([1001]) &&
            await Count("#PhaseRemovalDetails", $"TaskId={TaskId} AND ProjectPhaseId=1001") == 0 &&
            await Count("#PhaseRemovalDetails", $"TaskId={TaskId} AND ProjectPhaseId=1003") == 1 &&
            await Count("#PhaseRemovalValues", $"TaskId={TaskId} AND CustomFieldId=304") == 1,
            "An ambiguous committed Save safely replays removal and addition without duplicating records");

        await Reset();
        commits.FailAfterCommitOnce = true;
        commits.AfterCommit = () => Execute($"INSERT #PhaseRemovalDetails (TaskId,ProjectPhaseId,PlanStartDate,PlanEndDate,StaffId,InternalReviewerId,ManHours,TaskStatus,Remark) VALUES ({TaskId},1001,'20261001','20261002',501,502,8,0,N'Recreated after commit')");
        Check(await Rejected(repository, MixedRequest()) &&
            await Count("#PhaseRemovalDetails", $"TaskId={TaskId} AND ProjectPhaseId=1001 AND Remark=N'Recreated after commit'") == 1 &&
            await Count("#PhaseRemovalDetails", $"TaskId={TaskId} AND ProjectPhaseId=1003") == 1,
            "Ambiguous retry refuses to delete a phase recreated with a different detail identity");
        Check(await Count("#PhaseRemovalPhases") == 4 && await Count("#PhaseRemovalFields") == 5,
            "Every phase and custom-field definition is unchanged by removal and retries");
        Console.WriteLine($"All {passed} SQL Server phase-removal checks passed using temporary tables only.");
    }

    private static WBSRowUpdateRequestDTO MixedRequest()
    {
        var edited = Values(new() { [303] = "Changed" });
        edited.Remark = "Edited";
        return new()
        {
            ProjectId = 1, TaskId = TaskId,
            Phases = [Removal(11), new() { TaskDetailId = 12, ProjectPhaseId = 1002,
                Original = Values(new() { [303] = "Keep" }), Values = edited }, NewPhase()]
        };
    }
    private static WBSRowUpdateRequestDTO SinglePhaseRemoval() => new()
    {
        ProjectId = 1, TaskId = SinglePhaseTaskId, Phases = [Removal(21)]
    };
    private static WBSPhaseUpdateDTO Removal(int detailId) => new()
    {
        TaskDetailId = detailId, ProjectPhaseId = 1001, IsRemoved = true,
        Original = Values(new() { [301] = "Visible", [302] = "Hidden" }), Values = new()
    };
    private static WBSPhaseUpdateDTO NewPhase() => new()
    {
        ProjectPhaseId = 1003, IsNew = true,
        Original = new() { CustomValues = new() { [304] = "" } }, Values = Values(new() { [304] = "New" })
    };
    private static WBSPhaseValuesDTO Values(Dictionary<int, string?> customValues) => new()
    {
        AssigneeId = 501, InternalReviewerId = 502, PlanStartDate = Start, PlanEndDate = End,
        PlanManHour = 8, TaskStatus = 0, Remark = "Original", CustomValues = customValues
    };
    private static async Task<bool> Rejected(WBSRepository repository, WBSRowUpdateRequestDTO request)
    {
        try { await repository.UpdateWBSRowAsync(request); return false; }
        catch (InvalidOperationException) { return true; }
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
            modelBuilder.Entity<Tasks>().ToTable("#PhaseRemovalTasks");
            modelBuilder.Entity<TaskDetail>().ToTable("#PhaseRemovalDetails");
            modelBuilder.Entity<TaskCustomValue>().ToTable("#PhaseRemovalValues");
            modelBuilder.Entity<ProjectPhase>().ToTable("#PhaseRemovalPhases");
            modelBuilder.Entity<ProjectPhaseCustomField>().ToTable("#PhaseRemovalFields");
            modelBuilder.Entity<Staff>().ToTable("#PhaseRemovalStaff");
            modelBuilder.Entity<Role>().ToTable("#PhaseRemovalRoles");
            modelBuilder.Entity<TeamMember>().ToTable("#PhaseRemovalMembers");
        }
    }
    private sealed class InjectedFailureException : Exception { }
    private sealed class InjectedTransientException : Exception { }
    private sealed class InjectedRetryStrategy(ExecutionStrategyDependencies dependencies)
        : ExecutionStrategy(dependencies, 2, TimeSpan.Zero)
    {
        protected override bool ShouldRetryOn(Exception exception) => exception is InjectedTransientException;
    }
    private sealed class FailureInterceptor : DbCommandInterceptor
    {
        private string? failure;
        public string? Failure
        {
            get => failure;
            set { failure = value; hasDeleted = false; }
        }
        private bool hasDeleted;
        private void Inspect(DbCommand command)
        {
            // Refuse a command referencing any production table involved in this
            // path if a future repository change escapes the temporary mappings.
            foreach (var table in new[] { "Tasks", "TaskDetails", "TaskCustomValues", "ProjectPhases", "ProjectPhaseCustomFields", "Staffs", "Roles", "TeamMembers" })
                if (command.CommandText.Contains($"[{table}]", StringComparison.Ordinal))
                    throw new InvalidOperationException("Phase-removal checks must only access temporary tables: " + table);
            var deleting = command.CommandText.Contains("DELETE", StringComparison.Ordinal);
            if (deleting && command.CommandText.Contains("#PhaseRemovalValues", StringComparison.Ordinal)) hasDeleted = true;
            if (Failure == "detail-delete" && deleting && command.CommandText.Contains("#PhaseRemovalDetails", StringComparison.Ordinal))
                throw new InjectedFailureException();
            if (Failure == "save-after-delete" && hasDeleted &&
                (command.CommandText.Contains("UPDATE", StringComparison.Ordinal) || command.CommandText.Contains("INSERT", StringComparison.Ordinal)))
                throw new InjectedFailureException();
        }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Inspect(command);
            return ValueTask.FromResult(result);
        }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Inspect(command);
            return ValueTask.FromResult(result);
        }
    }
    private sealed class CommitFailureInterceptor : DbTransactionInterceptor
    {
        public bool FailBeforeCommit { get; set; }
        public bool FailAfterCommitOnce { get; set; }
        public int InjectedAfterCommit { get; private set; }
        public Func<Task>? AfterCommit { get; set; }
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (FailBeforeCommit) throw new InjectedFailureException();
            return ValueTask.FromResult(result);
        }
        public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (!FailAfterCommitOnce) return;
            FailAfterCommitOnce = false;
            InjectedAfterCommit++;
            if (AfterCommit != null) await AfterCommit();
            throw new InjectedTransientException();
        }
    }
}
