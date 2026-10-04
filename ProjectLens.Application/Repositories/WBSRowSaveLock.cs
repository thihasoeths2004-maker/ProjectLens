using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;

namespace ProjectLens.Application.Repositories;

public static class WBSRowSaveLock
{
    // All WBS saves cooperate on a transaction-owned task lock without changing the schema.
    public static async Task AcquireAsync(ApplicationDbContext context, int taskId)
    {
        var resource = $"WBS:Task:{taskId}";
        await context.Database.ExecuteSqlInterpolatedAsync($@"
            DECLARE @lockResult int;
            EXEC @lockResult = sys.sp_getapplock @Resource = {resource},
                @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 15000;
            IF @lockResult < 0 THROW 51000, 'This task is being saved by another user. Please try again.', 1;");
    }
}
