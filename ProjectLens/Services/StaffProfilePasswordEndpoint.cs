using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace ProjectLens.Services;

public static class StaffProfilePasswordEndpoint
{
    public const string Path = "/auth/change-password";
    public const string RateLimitPolicy = "profile-password";
    public const int RateLimitWindowMinutes = 5;

    public static IServiceCollection AddProfilePasswordSecurity(this IServiceCollection services)
    {
        services.AddDataProtection();
        services.AddSingleton<StaffProfilePasswordFeedback>();
        services.AddScoped<IStaffProfilePasswordRepository, StaffProfilePasswordRepository>();
        services.AddScoped<IStaffProfilePasswordService, StaffProfilePasswordService>();
        services.AddRateLimiter(options =>
        {
            options.AddPolicy(RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 5, Window = TimeSpan.FromMinutes(RateLimitWindowMinutes), QueueLimit = 0, AutoReplenishment = true
                }));
            options.OnRejected = (context, cancellationToken) =>
            {
                context.HttpContext.Response.Headers.CacheControl = "no-store";
                if (context.HttpContext.Request.Path.StartsWithSegments(PasswordRecovery.PasswordRecoveryEndpoint.BasePath))
                {
                    context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    context.HttpContext.Response.Headers.RetryAfter = "900";
                    return new ValueTask(context.HttpContext.Response.WriteAsJsonAsync(new { code = "rate-limit" }, cancellationToken));
                }
                context.HttpContext.Response.Redirect("/profile?security=rate-limit#profile-security");
                return ValueTask.CompletedTask;
            };
        });
        return services;
    }

    public static RouteHandlerBuilder MapProfilePasswordChange(this IEndpointRouteBuilder routes) =>
        routes.MapPost(Path, HandleAsync).RequireAuthorization().RequireRateLimiting(RateLimitPolicy);

    public static async Task<IResult> HandleAsync(HttpContext context, IStaffProfilePasswordService service,
        IAntiforgery antiforgery, StaffProfilePasswordFeedback feedback, ILogger<StaffProfilePasswordService> logger)
    {
        context.Response.Headers.CacheControl = "no-store";
        try { await antiforgery.ValidateRequestAsync(context); }
        catch (AntiforgeryValidationException) { return Results.LocalRedirect("/profile?security=form-expired#profile-security"); }
        if (!context.Request.HasFormContentType) return Results.BadRequest("Submit the password form from your profile.");

        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        if (form["currentPassword"].Count != 1 || form["newPassword"].Count != 1 || form["confirmPassword"].Count != 1)
            return Results.LocalRedirect("/profile?security=invalid-form#profile-security");
        try
        {
            var result = await service.ChangeCurrentAsync(context.User,
                new(form["currentPassword"].ToString(), form["newPassword"].ToString(), form["confirmPassword"].ToString()), context.RequestAborted);
            if (result is ProfilePasswordResult.Success or ProfilePasswordResult.Unauthorized)
            {
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return Results.LocalRedirect(result == ProfilePasswordResult.Success
                    ? $"/login?passwordChanged={Uri.EscapeDataString(feedback.CreateSuccessToken())}&returnUrl=%2Fprofile" : "/login?returnUrl=%2Fprofile");
            }
            var code = result switch
            {
                ProfilePasswordResult.InvalidCurrentInput => "current-required",
                ProfilePasswordResult.InvalidNewPassword => "password-rules",
                ProfilePasswordResult.ConfirmationMismatch => "confirmation",
                ProfilePasswordResult.Unchanged => "unchanged",
                ProfilePasswordResult.IncorrectCurrentPassword => "incorrect-current",
                _ => "conflict"
            };
            return Results.LocalRedirect($"/profile?security={code}#profile-security");
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not change the current staff password");
            return Results.LocalRedirect("/profile?security=save-failed#profile-security");
        }
    }
}
