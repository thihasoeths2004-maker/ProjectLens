using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using ProjectLens.Application.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;

// Explicitly opt in with --database-checks. No entity writes or DDL are issued.
internal static class WBSDatabaseChecks
{
    public static async Task RunAsync()
    {
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Development";
        var config = new ConfigurationBuilder().SetBasePath(Path.Combine(Directory.GetCurrentDirectory(), "ProjectLens"))
            .AddJsonFile("appsettings.json").AddJsonFile($"appsettings.{environment}.json", optional: true)
            .AddEnvironmentVariables().Build();
        var connection = new SqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection")) { ConnectTimeout = 5 };
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection.ConnectionString).Options;
        await using var context = new ApplicationDbContext(options);
        await context.Database.OpenConnectionAsync();

        foreach (var type in new[] { typeof(TaskDetail), typeof(TaskCustomValue), typeof(ProjectPhase), typeof(ProjectPhaseCustomField), typeof(Tasks), typeof(Staff) })
        {
            var entity = context.Model.FindEntityType(type)!;
            var table = entity.GetTableName()!;
            var schema = entity.GetSchema() ?? "dbo";
            var store = StoreObjectIdentifier.Table(table, entity.GetSchema());
            var expected = entity.GetProperties().ToDictionary(p => p.GetColumnName(store)!, p => p);
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = """
                SELECT c.name, c.is_nullable, c.is_identity, c.default_object_id, c.is_computed,
                       c.generated_always_type, c.system_type_id
                FROM sys.columns c
                INNER JOIN sys.tables t ON t.object_id = c.object_id
                INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
                WHERE t.name = @table AND s.name = @schema
                """;
            command.Parameters.Add(new SqlParameter("@table", table));
            command.Parameters.Add(new SqlParameter("@schema", schema));
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var name = reader.GetString(0);
                found.Add(name);
                var nullable = reader.GetBoolean(1);
                if (expected.TryGetValue(name, out var property))
                {
                    if (property.IsNullable && !nullable)
                        throw new InvalidOperationException($"Database column {table}.{name} requires a value, but the current entity allows null.");
                }
                else if (!nullable && !reader.GetBoolean(2) && reader.GetInt32(3) == 0 && !reader.GetBoolean(4) &&
                         reader.GetByte(5) == 0 && reader.GetByte(6) != 189)
                    throw new InvalidOperationException($"Database column {table}.{name} requires an insert value absent from the current entity.");
            }
            var missing = expected.Keys.Where(name => !found.Contains(name)).ToArray();
            if (missing.Length > 0)
                throw new InvalidOperationException($"Database table {table} is missing current entity columns: {string.Join(", ", missing)}.");
            Console.WriteLine($"PASS: {table} has the current entity columns and no unsupported required insert columns");
        }

        // Synthetic resource only: these transactions acquire locks, never alter task data.
        var taskId = -Random.Shared.Next(1, int.MaxValue);
        await using var first = new ApplicationDbContext(options);
        await using var second = new ApplicationDbContext(options);
        await using var firstTransaction = await first.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await using var secondTransaction = await second.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await WBSRowSaveLock.AcquireAsync(first, taskId);
        var waiting = WBSRowSaveLock.AcquireAsync(second, taskId);
        if (await Task.WhenAny(waiting, Task.Delay(250)) == waiting)
        {
            await waiting;
            throw new InvalidOperationException("The second transaction acquired a task lock while the first still owned it.");
        }
        Console.WriteLine("PASS: SQL Server blocks a second transaction saving the same task");
        await firstTransaction.RollbackAsync();
        await waiting.WaitAsync(TimeSpan.FromSeconds(5));
        await secondTransaction.RollbackAsync();
        Console.WriteLine("PASS: Rolling back releases the task lock and lets the waiting transaction continue");
        Console.WriteLine("Database checks passed without inserting records or modifying the schema.");
    }
}
