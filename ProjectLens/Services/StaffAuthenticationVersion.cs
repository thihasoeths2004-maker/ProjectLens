using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;

namespace ProjectLens.Services;

public sealed class StaffAuthenticationVersion(
    IDbContextFactory<ApplicationDbContext> factory,
    ILogger<StaffAuthenticationVersion> logger)
{
    public const string ClaimName = "authentication_version";

    public async Task<bool> IsCurrentAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        if (user.Identity?.IsAuthenticated != true || !int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier),
                NumberStyles.None, CultureInfo.InvariantCulture, out var staffId) || staffId <= 0) return false;
        // Existing cookies without the new claim are valid only until the account's first password change.
        var text = user.FindFirstValue(ClaimName);
        var version = 0;
        if (text is not null && (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version) || version < 0)) return false;
await using var db = await factory.CreateDbContextAsync(cancellationToken);

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            
            var current = await db.Staffs
                .AsNoTracking()
                .Where(x => x.Id == staffId)
                .Select(x => (int?)x.AuthenticationVersion)
                .SingleOrDefaultAsync(cancellationToken);

            stopwatch.Stop();

            Console.WriteLine(
                $"Auth version query completed in {stopwatch.ElapsedMilliseconds} ms. " +
                $"StaffId={staffId}, Found={!(!current.HasValue)}");

            return current == version;
        }
        catch (SqlException ex) when (ex.Number == -2)
        {
            stopwatch.Stop();
            logger.LogWarning(
                ex,
                "Authentication version query timed out after {ElapsedMilliseconds} ms for StaffId={StaffId}. Keeping the current circuit authenticated while the database recovers.",
                stopwatch.ElapsedMilliseconds,
                staffId);

            // A transient SQL timeout should not destroy an otherwise valid
            // Blazor circuit. Database-backed operations still fail closed at
            // their own authorization/data boundaries.
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return true;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            logger.LogError(
                ex,
                "Authentication version query failed after {ElapsedMilliseconds} ms for StaffId={StaffId}.",
                stopwatch.ElapsedMilliseconds,
                staffId);
            return false;
        }


    }
}

public sealed class StaffCookieAuthenticationEvents(StaffAuthenticationVersion versions) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        if (context.Principal is null || !await versions.IsCurrentAsync(context.Principal, context.HttpContext.RequestAborted))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }
}

public sealed class StaffRevalidatingAuthenticationStateProvider : RevalidatingServerAuthenticationStateProvider
{
    private readonly IServiceScopeFactory scopes;

    public StaffRevalidatingAuthenticationStateProvider(ILoggerFactory loggerFactory, IServiceScopeFactory scopes)
        : base(loggerFactory)
    {
        this.scopes = scopes;
        AuthenticationStateChanged += _ => IsAuthenticationStateInitialized = true;
    }

    public bool IsAuthenticationStateInitialized { get; private set; }

    protected override TimeSpan RevalidationInterval => TimeSpan.FromSeconds(30);

    protected override async Task<bool> ValidateAuthenticationStateAsync(AuthenticationState state, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<StaffAuthenticationVersion>()
            .IsCurrentAsync(state.User, cancellationToken);
    }
}
