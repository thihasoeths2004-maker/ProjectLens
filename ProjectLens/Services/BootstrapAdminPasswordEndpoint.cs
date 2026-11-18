using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.RateLimiting;

namespace ProjectLens.Services;

public static class BootstrapAdminPasswordEndpoint
{
    public const string PagePath = "/setup/change-admin-password";
    public const string FormPath = "/auth/change-bootstrap-password";
    private const string RateLimitPolicy = "bootstrap-admin-password";

    public static void AddBootstrapAdminPasswordChange(this IServiceCollection services) =>
        services.AddRateLimiter(options => options.AddPolicy<string, BootstrapPasswordRateLimiter>(RateLimitPolicy));

    public static void MapBootstrapAdminPasswordChange(this IEndpointRouteBuilder routes) =>
        routes.MapPost(FormPath, HandleAsync).AllowAnonymous().RequireRateLimiting(RateLimitPolicy);

    private static async Task<IResult> HandleAsync(HttpContext context, IAntiforgery antiforgery,
        IStaffProfilePasswordService passwords, StaffProfilePasswordFeedback feedback)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!context.Request.HasFormContentType) return Failure("form-expired");

        try { await antiforgery.ValidateRequestAsync(context); }
        catch (AntiforgeryValidationException) { return Failure("form-expired"); }

        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        if (form["currentPassword"].Count != 1 || form["newPassword"].Count != 1 || form["confirmPassword"].Count != 1)
            return Failure("form-expired");

        var result = await passwords.ChangeBootstrapAsync(new ProfilePasswordInput(
            form["currentPassword"].ToString(), form["newPassword"].ToString(), form["confirmPassword"].ToString()),
            context.RequestAborted);

        return result switch
        {
            ProfilePasswordResult.Success => Results.LocalRedirect(
                $"/login?passwordChanged={Uri.EscapeDataString(feedback.CreateSuccessToken())}"),
            ProfilePasswordResult.InvalidNewPassword => Failure("password-rules"),
            ProfilePasswordResult.ConfirmationMismatch => Failure("confirmation"),
            ProfilePasswordResult.Unchanged => Failure("unchanged"),
            ProfilePasswordResult.Conflict => Failure("conflict"),
            _ => Failure("incorrect-current")
        };
    }

    private static IResult Failure(string code) => Results.LocalRedirect($"{PagePath}?status={code}");

    private sealed class BootstrapPasswordRateLimiter : IRateLimiterPolicy<string>
    {
        public Func<OnRejectedContext, CancellationToken, ValueTask> OnRejected => (context, _) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            context.HttpContext.Response.Redirect($"{PagePath}?status=rate-limit");
            return ValueTask.CompletedTask;
        };

        public RateLimitPartition<string> GetPartition(HttpContext context) => RateLimitPartition.GetSlidingWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = 8,
                Window = TimeSpan.FromMinutes(5),
                SegmentsPerWindow = 5,
                QueueLimit = 0,
                AutoReplenishment = true
            });
    }
}
