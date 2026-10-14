using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ProjectLens.Infrastructure.Security;
using ProjectLens.Services;

internal static class ProfilePasswordHttpChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        // This host never loads Program, the live configuration, the database, or the staff initializer.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        builder.Services.AddAuthorization();
        builder.Services.AddAntiforgery();
        builder.Services.AddProfilePasswordSecurity();
        TimeSpan? observedRetryDelay = null;
        // Observe the actual limiter lease instead of waiting for a five-minute window to expire.
        builder.Services.Configure<RateLimiterOptions>(options =>
        {
            var reject = options.OnRejected!;
            options.OnRejected = (context, token) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var delay)) observedRetryDelay = delay;
                return reject(context, token);
            };
        });
        var repository = new ProfilePasswordChecks.PasswordRepository();
        foreach (var id in new[] { 43, 44, 45, 46, 47 }) repository.Hashes[id] = StaffPasswordHasher.Hash(ProfilePasswordChecks.OldPassword);
        builder.Services.AddSingleton<IStaffProfilePasswordRepository>(repository);
        await using var app = builder.Build();
        app.UseRouting(); app.UseAuthentication(); app.UseAuthorization(); app.UseRateLimiter(); app.UseAntiforgery();
        app.MapProfilePasswordChange();
        app.MapGet("/test/sign-in/{id:int}", async (int id, HttpContext context) =>
        {
            await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString())], CookieAuthenticationDefaults.AuthenticationScheme)));
            return Results.Ok();
        });
        app.MapGet("/test/token", (HttpContext context, IAntiforgery antiforgery) =>
        {
            var token = antiforgery.GetAndStoreTokens(context);
            return Results.Json(new { token.RequestToken, token.FormFieldName });
        }).RequireAuthorization();
        app.MapGet("/test/protected", () => Results.Ok()).RequireAuthorization();
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            HttpClient Client() => new(new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = new CookieContainer() }) { BaseAddress = new Uri(address) };
            async Task<Dictionary<string, string>> Form(HttpClient client)
            {
                using var response = await client.GetAsync("/test/token");
                response.EnsureSuccessStatusCode();
                using var token = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                return new()
                {
                    [token.RootElement.GetProperty("formFieldName").GetString()!] = token.RootElement.GetProperty("requestToken").GetString()!,
                    ["currentPassword"] = ProfilePasswordChecks.OldPassword,
                    ["newPassword"] = ProfilePasswordChecks.NewPassword,
                    ["confirmPassword"] = ProfilePasswordChecks.NewPassword,
                    ["staffId"] = "7" // A forged client target must be ignored.
                };
            }
            Task<HttpResponseMessage> Post(HttpClient client, Dictionary<string, string> form) =>
                client.PostAsync(StaffProfilePasswordEndpoint.Path, new FormUrlEncodedContent(form));
            static bool LoginRequired(HttpResponseMessage response) => response.StatusCode == HttpStatusCode.Unauthorized ||
                response.StatusCode == HttpStatusCode.Redirect && response.Headers.Location!.OriginalString.Contains("Login", StringComparison.OrdinalIgnoreCase);
            bool SuccessRedirect(HttpResponseMessage response)
            {
                var location = response.Headers.Location?.OriginalString;
                if (location?.StartsWith("/login?") != true) return false;
                var query = QueryHelpers.ParseQuery(location[location.IndexOf('?')..]);
                return query["returnUrl"] == "/profile" && app.Services.GetRequiredService<StaffProfilePasswordFeedback>().IsSuccessToken(query["passwordChanged"]);
            }

            using var anonymous = Client();
            using var denied = await Post(anonymous, new());
            check(LoginRequired(denied) && repository.Reads == 0, "Password endpoint requires cookie authentication before credential access");
            using var client = Client();
            using var otherBrowser = Client();
            await client.GetAsync("/test/sign-in/42");
            await otherBrowser.GetAsync("/test/sign-in/42");
            var form = await Form(client);
            using var csrf = await Post(client, new() { ["currentPassword"] = ProfilePasswordChecks.OldPassword, ["newPassword"] = ProfilePasswordChecks.NewPassword, ["confirmPassword"] = ProfilePasswordChecks.NewPassword });
            check(csrf.Headers.Location?.OriginalString == "/profile?security=form-expired#profile-security" && repository.Reads == 0 && repository.Writes == 0,
                "A password POST without a CSRF token cannot read or change credentials");
            var bad = new Dictionary<string, string>(form) { ["newPassword"] = "abc", ["confirmPassword"] = "abc" };
            using var invalid = await Post(client, bad);
            check(invalid.Headers.Location?.OriginalString == "/profile?security=password-rules#profile-security" && repository.Reads == 0,
                "HTTP password validation returns a safe feedback code without echoing input");
            var wrong = new Dictionary<string, string>(form) { ["currentPassword"] = "incorrect current password" };
            using var incorrect = await Post(client, wrong);
            check(incorrect.Headers.Location?.OriginalString == "/profile?security=incorrect-current#profile-security" && repository.Writes == 0,
                "HTTP current-password rejection leaves the saved credential unchanged");
            using var saved = await Post(client, form);
            check(SuccessRedirect(saved) &&
                  saved.Headers.CacheControl?.NoStore == true && saved.Headers.TryGetValues("Set-Cookie", out var cookies) &&
                  cookies.Any(cookie => cookie.Contains("expires=", StringComparison.OrdinalIgnoreCase)) &&
                  StaffPasswordHasher.Verify(ProfilePasswordChecks.NewPassword, repository.Hashes[42]) && repository.Hashes[7] == repository.OtherHash,
                "Successful HTTP password change ignores a forged staff ID, deletes this browser's sign-in cookie and redirects to login");
            using var nowSignedOut = await client.GetAsync("/test/protected");
            using var stillSignedIn = await otherBrowser.GetAsync("/test/protected");
            check(LoginRequired(nowSignedOut) && stillSignedIn.StatusCode == HttpStatusCode.OK,
                "Only the current browser is signed out; other-device session revocation remains deferred");

            using var validationClient = Client();
            await validationClient.GetAsync("/test/sign-in/46");
            var validationForm = await Form(validationClient);
            var unchangedHash = repository.Hashes[46];
            foreach (var (current, confirmation, code) in new[]
            {
                ("", ProfilePasswordChecks.NewPassword, "current-required"),
                (ProfilePasswordChecks.OldPassword, ProfilePasswordChecks.NewPassword.ToUpperInvariant(), "confirmation"),
                (ProfilePasswordChecks.OldPassword, ProfilePasswordChecks.NewPassword + " ", "confirmation"),
                ("incorrect current password", ProfilePasswordChecks.NewPassword, "incorrect-current")
            })
            {
                var invalidForm = new Dictionary<string, string>(validationForm) { ["currentPassword"] = current, ["confirmPassword"] = confirmation };
                using var invalidResponse = await Post(validationClient, invalidForm);
                using var session = await validationClient.GetAsync("/test/protected");
                check(invalidResponse.Headers.Location?.OriginalString == $"/profile?security={code}#profile-security" &&
                      repository.Hashes[46] == unchangedHash && session.StatusCode == HttpStatusCode.OK,
                    "Invalid current password or unequal confirmation cannot save, report success, or sign out the user");
            }
            using var boundarySuccess = await Post(validationClient, validationForm);
            check(SuccessRedirect(boundarySuccess) &&
                  StaffPasswordHasher.Verify(ProfilePasswordChecks.NewPassword, repository.Hashes[46]) &&
                  !StaffPasswordHasher.Verify(ProfilePasswordChecks.OldPassword, repository.Hashes[46]),
                "Only a correct current password and exactly matching 4-character new password can succeed");

            using var malformedClient = Client();
            await malformedClient.GetAsync("/test/sign-in/47");
            var malformedForm = await Form(malformedClient);
            var malformedParts = repository.Hashes[47].Split('$');
            repository.Hashes[47] = $"{malformedParts[0]}${malformedParts[1]}${malformedParts[2]}$";
            var malformedHash = repository.Hashes[47];
            using var malformedResponse = await Post(malformedClient, malformedForm);
            check(malformedResponse.Headers.Location?.OriginalString == "/profile?security=incorrect-current#profile-security" &&
                  repository.Hashes[47] == malformedHash,
                "An incomplete stored hash cannot produce a successful password-change HTTP response");

            using var limitedClient = Client();
            await limitedClient.GetAsync("/test/sign-in/43");
            var limitedForm = await Form(limitedClient);
            limitedForm["currentPassword"] = "incorrect current password";
            var readsBefore = repository.Reads;
            for (var attempt = 0; attempt < 5; attempt++)
            {
                using var response = await Post(limitedClient, limitedForm);
                check(response.Headers.Location?.OriginalString == "/profile?security=incorrect-current#profile-security",
                    "An allowed password attempt still requires correct credentials");
            }
            using var limited = await Post(limitedClient, limitedForm);
            check(limited.Headers.Location?.OriginalString == "/profile?security=rate-limit#profile-security" && repository.Reads == readsBefore + 5,
                "The sixth attempt within five minutes is blocked before password verification");
            check(observedRetryDelay > TimeSpan.FromMinutes(4) && observedRetryDelay <= TimeSpan.FromMinutes(5),
                "The actual password limiter uses a five-minute window rather than the previous ten-minute window");
            using var conflictClient = Client();
            await conflictClient.GetAsync("/test/sign-in/44");
            repository.Conflict = true;
            using var conflict = await Post(conflictClient, await Form(conflictClient));
            check(conflict.Headers.Location?.OriginalString == "/profile?security=conflict#profile-security" &&
                  StaffPasswordHasher.Verify(ProfilePasswordChecks.OldPassword, repository.Hashes[44]),
                "A concurrent-change failure preserves the account and uses its own staff rate-limit partition");
            repository.Conflict = false;
            using var failedClient = Client();
            await failedClient.GetAsync("/test/sign-in/45");
            var failedForm = await Form(failedClient);
            repository.Fail = true;
            using var failure = await Post(failedClient, failedForm);
            check(failure.Headers.Location?.OriginalString == "/profile?security=save-failed#profile-security" &&
                  !(await failure.Content.ReadAsStringAsync()).Contains("Sensitive database diagnostic"),
                "HTTP database failures expose no password or database diagnostic");
        }
        finally { await app.StopAsync(); }
    }
}

