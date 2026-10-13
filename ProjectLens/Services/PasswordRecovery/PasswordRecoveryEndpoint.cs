using System.Threading.RateLimiting;
using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http.Features;
using ProjectLens.Infrastructure.Email;

namespace ProjectLens.Services.PasswordRecovery;

public static class PasswordRecoveryEndpoint
{
    public const string BasePath = "/auth/recovery";
    public const string FlowCookie = "ProjectLens.RecoveryFlow";
    public const string GrantCookie = "ProjectLens.RecoveryGrant";
    public const string RateLimitPolicy = "password-recovery";

    public static IServiceCollection AddPasswordRecovery(this IServiceCollection services, IConfiguration configuration,
        IHostEnvironment? environment = null)
    {
        services.AddOptions<PasswordRecoveryOptions>().Bind(configuration.GetSection(PasswordRecoveryOptions.SectionName))
            .Validate(options => options.IsValid(),
                "Enabled password recovery requires a 32-byte base64 digest key from a secret store. " +
                RecoveryConfigurationDiagnostics.Describe(configuration, environment))
            .Validate(options => !options.Enabled || configuration.GetValue<bool>(GmailEmailOptions.SectionName + ":Enabled"),
                "Enable and configure Gmail email delivery before enabling password recovery.").ValidateOnStart();
        services.AddSingleton<PasswordRecoverySecrets>();
        services.AddSingleton<PasswordRecoveryDispatch>();
        services.AddScoped<PasswordRecoveryStore>();
        services.AddScoped<PasswordRecoveryService>();
        services.AddHostedService<PasswordRecoveryDeliveryWorker>();
        services.AddHostedService<PasswordRecoveryCleanupWorker>();
        services.AddRateLimiter(options => options.AddPolicy(RateLimitPolicy, context => RateLimitPartition.GetSlidingWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = 30, Window = TimeSpan.FromMinutes(15), SegmentsPerWindow = 3,
                QueueLimit = 0, AutoReplenishment = true
            })));
        return services;
    }

    public static void MapPasswordRecovery(this IEndpointRouteBuilder routes)
    {
        routes.MapGet(BasePath + "/state", async (HttpContext context, PasswordRecoveryService service, IHostEnvironment environment) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            if (!environment.IsDevelopment() && !context.Request.IsHttps)
                return Results.Json(new { code = "unavailable" }, statusCode: 400);
            try
            {
                var state = await service.GetPageStateAsync(context.Request.Cookies[FlowCookie],
                    context.Request.Cookies[GrantCookie], context.RequestAborted);
                return Results.Json(state, statusCode: state.Code == "unavailable" ? 503 : 200);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { throw; }
            catch (Exception) { return Results.Json(new { code = "unavailable" }, statusCode: 503); }
        }).AllowAnonymous().RequireRateLimiting(RateLimitPolicy);
        foreach (var action in new[] { "start", "resend", "verify", "reset" })
            routes.MapPost(BasePath + "/" + action, (HttpContext context, PasswordRecoveryService service,
                IAntiforgery antiforgery, ILogger<PasswordRecoveryService> logger, IHostEnvironment environment) =>
                    HandleAsync(action, context, service, antiforgery, logger, environment))
                .AllowAnonymous().RequireRateLimiting(RateLimitPolicy);
    }

    public static async Task<IResult> HandleAsync(string action, HttpContext context, PasswordRecoveryService service,
        IAntiforgery antiforgery, ILogger<PasswordRecoveryService> logger, IHostEnvironment environment)
    {
        var started = Stopwatch.GetTimestamp();
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.Pragma = "no-cache";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        if (!environment.IsDevelopment() && !context.Request.IsHttps)
            return Results.Json(new { code = "https-required" }, statusCode: 400);
        if (context.Request.ContentLength > 8192)
            return Results.Json(new { code = "invalid-form" }, statusCode: 400);
        var size = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (size is { IsReadOnly: false }) size.MaxRequestBodySize = 8192;
        if (context.Request.ContentType?.Split(';')[0].Trim() != "application/x-www-form-urlencoded")
            return Results.Json(new { code = "invalid-form" }, statusCode: 400);
        try
        {
            await antiforgery.ValidateRequestAsync(context);
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            if (form.Count > 8 || form.Any(x => x.Value.Count != 1 || x.Value.ToString().Length > 2048))
                return Results.Json(new { code = "invalid-form" }, statusCode: 400);
            string? Field(string name) => form.TryGetValue(name, out var value) ? value.ToString() : null;
            var flow = context.Request.Cookies[FlowCookie];
            var grant = context.Request.Cookies[GrantCookie];
            var result = action switch
            {
                "start" => await service.StartAsync(Field("email") ?? "", context.RequestAborted),
                "resend" => await service.ResendAsync(flow, context.RequestAborted),
                "verify" => await service.VerifyAsync(flow, Field("otp"), context.RequestAborted),
                "reset" => await service.ResetAsync(flow, grant, Field("newPassword"), Field("confirmPassword"), context.RequestAborted),
                _ => new RecoveryResult(RecoveryStatus.InvalidSession)
            };
            if (result.Status == RecoveryStatus.Requested)
            {
                // Keep normal request timing stable; provider latency stays out of the request.
                var remaining = TimeSpan.FromMilliseconds(300 + RandomNumberGenerator.GetInt32(25)) - Stopwatch.GetElapsedTime(started);
                if (remaining > TimeSpan.Zero) await Task.Delay(remaining, context.RequestAborted);
            }
            var cookie = new CookieOptions
            {
                HttpOnly = true, Secure = context.Request.IsHttps || !environment.IsDevelopment(),
                SameSite = SameSiteMode.Strict, Path = BasePath, IsEssential = true, Expires = result.ExpiresAtUtc
            };
            if (result.FlowToken is not null)
            {
                context.Response.Cookies.Append(FlowCookie, result.FlowToken, cookie);
                context.Response.Cookies.Delete(GrantCookie, cookie);
            }
            if (result.GrantToken is not null) context.Response.Cookies.Append(GrantCookie, result.GrantToken, cookie);
            if (result.Status is RecoveryStatus.Reset or RecoveryStatus.InvalidSession or RecoveryStatus.EmailNotRegistered)
            {
                context.Response.Cookies.Delete(FlowCookie, cookie);
                context.Response.Cookies.Delete(GrantCookie, cookie);
            }
            if (result.Status == RecoveryStatus.Reset)
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return result.Status switch
            {
                RecoveryStatus.Requested => Results.Json(new { code = "requested", message = "A recovery code has been requested for this registered email. Delivery is subject to sending limits.", expiresAtUtc = result.ExpiresAtUtc }),
                RecoveryStatus.Verified => Results.Json(new { code = "verified", expiresAtUtc = result.ExpiresAtUtc }),
                RecoveryStatus.Reset => Results.Json(new { code = "reset", message = "Your password has been reset. Sign in with your new password." }),
                RecoveryStatus.Unavailable => Results.Json(new { code = "unavailable" }, statusCode: 503),
                RecoveryStatus.InvalidEmail => Results.Json(new { code = "company-email-required" }, statusCode: 400),
                RecoveryStatus.EmailNotRegistered => Results.Json(new { code = "email-not-registered", message = "This email address is not registered. Check the address or contact your administrator." }, statusCode: 400),
                RecoveryStatus.InvalidCode => Results.Json(new { code = "invalid-or-expired-code" }, statusCode: 400),
                RecoveryStatus.InvalidPassword => Results.Json(new { code = "password-rules" }, statusCode: 400),
                RecoveryStatus.ConfirmationMismatch => Results.Json(new { code = "confirmation" }, statusCode: 400),
                _ => Results.Json(new { code = "invalid-or-expired-session" }, statusCode: 400)
            };
        }
        catch (AntiforgeryValidationException) { return Results.Json(new { code = "form-expired" }, statusCode: 400); }
        catch (BadHttpRequestException) { return Results.Json(new { code = "invalid-form" }, statusCode: 400); }
        catch (InvalidDataException) { return Results.Json(new { code = "invalid-form" }, statusCode: 400); }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            logger.LogWarning("A password recovery operation could not be completed: {Action}", action);
            return Results.Json(new { code = "unavailable" }, statusCode: 503);
        }
    }
}
