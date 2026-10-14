using System.Data;
using System.Data.Common;
using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ProjectLens.Components.Features.Profile.Components;
using ProjectLens.Infrastructure;
using ProjectLens.Infrastructure.Security;
using ProjectLens.Services;
using Radzen;

internal static class ProfilePasswordChecks
{
    internal const string OldPassword = "old demonstration password";
    internal const string NewPassword = "New4";
    internal static ClaimsPrincipal User(string? id = "42", string? scheme = "Test") => new(new ClaimsIdentity(
        (id is null ? Array.Empty<Claim>() : [new Claim(ClaimTypes.NameIdentifier, id)])
        .Concat([new Claim("staff_id", "OTHER"), new Claim("team_id", "7")]), scheme));

    public static async Task RunAsync(Action<bool, string> check)
    {
        var repository = new PasswordRepository();
        var service = new StaffProfilePasswordService(repository);
        var input = new ProfilePasswordInput(OldPassword, NewPassword, NewPassword);
        foreach (var (id, scheme) in new (string?, string?)[] { ("42", null), (null, "Test"), ("invalid", "Test"), ("0", "Test"), ("-1", "Test") })
            check(await service.ChangeCurrentAsync(User(id, scheme), input) == ProfilePasswordResult.Unauthorized && repository.Reads == 0,
                "Invalid password-change identity cannot read or update credentials");
        foreach (var (invalid, expected) in new (ProfilePasswordInput, ProfilePasswordResult)[]
        {
            (input with { CurrentPassword = "" }, ProfilePasswordResult.InvalidCurrentInput),
            (input with { CurrentPassword = new string('a', 1025) }, ProfilePasswordResult.InvalidCurrentInput),
            (input with { NewPassword = "abc" }, ProfilePasswordResult.InvalidNewPassword),
            (input with { NewPassword = new string('a', 129) }, ProfilePasswordResult.InvalidNewPassword),
            (input with { NewPassword = new string(' ', 4) }, ProfilePasswordResult.InvalidNewPassword),
            (input with { NewPassword = string.Concat(Enumerable.Repeat("🙂", 3)) }, ProfilePasswordResult.InvalidNewPassword),
            (input with { ConfirmPassword = NewPassword.ToUpperInvariant() }, ProfilePasswordResult.ConfirmationMismatch),
            (input with { NewPassword = OldPassword, ConfirmPassword = OldPassword }, ProfilePasswordResult.Unchanged)
        }) check(await service.ChangeCurrentAsync(User(), invalid) == expected && repository.Reads == 0 && repository.Writes == 0,
            "Invalid password input is rejected before credential access");
        var original = repository.Hashes[42];
        var parts = original.Split('$');
        var malformed = $"{parts[0]}${parts[1]}${parts[2]}$";
        check(!StaffPasswordHasher.Verify("incorrect password", malformed),
            "An empty stored hash cannot validate an incorrect current password");
        foreach (var invalidHash in new[] { malformed,
            $"{parts[0]}${parts[1]}${parts[2]}${Convert.ToBase64String(new byte[1])}",
            $"{parts[0]}${parts[1]}$${parts[3]}" })
        {
            repository.Hashes[42] = invalidHash;
            check(await service.ChangeCurrentAsync(User(), input with { CurrentPassword = "incorrect password" }) == ProfilePasswordResult.IncorrectCurrentPassword &&
                  repository.Writes == 0 && repository.Hashes[42] == invalidHash,
                "Malformed stored credentials cannot authorize a password change");
        }
        repository.Hashes[42] = original;
        check(await service.ChangeCurrentAsync(User(), input with { CurrentPassword = "incorrect password" }) == ProfilePasswordResult.IncorrectCurrentPassword &&
              repository.Writes == 0 && repository.Hashes[42] == original, "Wrong current password cannot alter the account");
        using var cancellation = new CancellationTokenSource();
        check(await service.ChangeCurrentAsync(User(), input, cancellation.Token) == ProfilePasswordResult.Success && repository.LastId == 42 &&
              repository.LastToken == cancellation.Token && repository.Hashes[7] == repository.OtherHash && repository.Hashes[42] != NewPassword &&
              StaffPasswordHasher.Verify(NewPassword, repository.Hashes[42]) && !StaffPasswordHasher.Verify(OldPassword, repository.Hashes[42]),
            "Password change updates only the signed-in owner with a salted hash compatible with sign-in");
        repository.Conflict = true;
        check(await service.ChangeCurrentAsync(User(), new(NewPassword, OldPassword, OldPassword)) == ProfilePasswordResult.Conflict &&
              StaffPasswordHasher.Verify(NewPassword, repository.Hashes[42]), "Concurrent password changes cannot be overwritten by a stale hash");
        repository.Conflict = false;
        repository.Hashes[42] = StaffPasswordHasher.Hash("Dir@123");
        var spaced = "  a long new passphrase  ";
        check(await service.ChangeCurrentAsync(User(), new("Dir@123", spaced, spaced)) == ProfilePasswordResult.Success &&
              StaffPasswordHasher.Verify(spaced, repository.Hashes[42]) && !StaffPasswordHasher.Verify(spaced.Trim(), repository.Hashes[42]),
            "Short existing passwords can be changed and spaces in new passwords are preserved exactly");
        repository.Hashes.Remove(42);
        check(await service.ChangeCurrentAsync(User(), input) == ProfilePasswordResult.IncorrectCurrentPassword,
            "Missing staff records use the same credential error and cannot create accounts");

        await CheckRepositoryAsync(check);
        await CheckFormAsync(check);
        await ProfilePasswordHttpChecks.RunAsync(check);
    }

    private static async Task CheckRepositoryAsync(Action<bool, string> check)
    {
        var capture = new PasswordCommands { SavedHash = "original synthetic hash" };
        var repository = new StaffProfilePasswordRepository(new PasswordDatabaseFactory(capture));
        check(await repository.GetHashAsync(42) == capture.SavedHash && capture.ReadSql.Contains("[Password]") &&
              !capture.ReadSql.Contains("[NRC]") && !capture.ReadSql.Contains("[Name]"), "The actual password repository reads only the owner's hash");
        capture.ChangedRows = 1;
        check(await repository.TryUpdateAsync(42, "original synthetic hash", "new synthetic hash") && capture.UpdateSql.Contains("SET [") &&
              capture.UpdateSql.Contains("[Password] =") && capture.UpdateSql.Contains("Latin1_General_100_BIN2") &&
              !capture.UpdateSql.Contains("[PhotoUrl]") && !capture.UpdateSql.Contains("[Name]") && capture.OwnerParameter == 42,
            "Generated password UPDATE changes only Password, matching owner ID and the exact prior hash");
        capture.ChangedRows = 0;
        capture.SavedHash = "new synthetic hash";
        check(await repository.TryUpdateAsync(42, "original synthetic hash", "new synthetic hash"),
            "An already committed retry is recognized by its unique saved hash");
        capture.SavedHash = "a concurrent hash";
        check(!await repository.TryUpdateAsync(42, "original synthetic hash", "new synthetic hash"),
            "A different concurrent hash is reported as a conflict");
    }

    private static async Task CheckFormAsync(Action<bool, string> check)
    {
        var registrations = new ServiceCollection().AddLogging().AddSingleton<Radzen.NotificationService>()
            .AddSingleton<AntiforgeryStateProvider, TestAntiforgeryState>()
            .AddSingleton<AuthenticationStateProvider, SignedOutAuthentication>()
            .AddSingleton<NavigationManager, HolidayTestNavigation>()
            .AddSingleton<Microsoft.JSInterop.IJSRuntime, HolidayTestJS>()
            .AddSingleton<StaffProfilePasswordFeedback>();
        registrations.AddDataProtection().UseEphemeralDataProtectionProvider();
        registrations.AddRadzenComponents();
        await using var services = registrations.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        async Task<string> Render(string? status) => await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<ProfileSecurity>(ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(ProfileSecurity.Status)] = status }))).ToHtmlString());
        var html = await Render("incorrect-current");
        check(html.Contains("method=\"post\"") && html.Contains("action=\"/auth/change-password\"") && html.Contains("__RequestVerificationToken") &&
              html.Contains("autocomplete=\"current-password\"") && html.Contains("autocomplete=\"new-password\"") &&
              html.Contains("type=\"password\"") && !html.Contains(OldPassword) && !html.Contains(NewPassword),
            "Security form uses a CSRF-protected HTTP POST, password autofill and empty masked fields");
        check(html.Contains("Current password is incorrect") && html.Contains("Other signed-in devices remain signed in"),
            "Form shows credential feedback and the scope of its browser sign-out");
        string Field(string markup, string name) => System.Text.RegularExpressions.Regex.Match(markup, $"<input[^>]*id=\"profile-{name}-password\"[^>]*>").Value;
        check(html.Contains("Enter your current password again.") && Field(html, "current").Contains("aria-invalid=\"true\"") &&
              Field(html, "current").Contains("aria-describedby=\"profile-password-feedback\"") && Field(html, "new").Contains("aria-invalid=\"false\""),
            "Incorrect-current feedback explains the result and associates the error with only the current password field");
        check(html.Contains("minlength=\"4\"") && html.Contains("maxlength=\"128\""),
            "Password form uses the configured 4-character minimum and 128-character maximum");
        html = await Render("confirmation");
        check(html.Contains("New passwords do not match") && !html.Contains("password has been changed"),
            "Confirmation failures render an error without a success message");
        check(html.Contains("Enter the same new password in both fields.") && Field(html, "new").Contains("aria-invalid=\"true\"") &&
              Field(html, "confirm").Contains("aria-invalid=\"true\"") && Field(html, "current").Contains("aria-invalid=\"false\""),
            "Confirmation feedback gives a short next step and highlights both new-password fields");
        html = await Render("form-expired");
        check(html.Contains("Form expired") && html.Contains("Reload the page and try again."),
            "Expired-form feedback briefly explains how to recover");
        html = await Render("save-failed");
        check(html.Contains("Password change could not be confirmed") && html.Contains("Try signing in with your new password") &&
              !html.Contains("Your password was not changed"), "An uncertain save explains how to recover without claiming an unverified outcome");
        html = await Render("<script>unsafe</script>");
        check(!html.Contains("<script>") && !html.Contains("unsafe") && !html.Contains("profile-password-form\" method"),
            "Unrecognized feedback codes do not render attacker-controlled text");
        await using var interactive = new SecurityRenderer(services);
        var page = await interactive.Dispatcher.InvokeAsync(() => interactive.RenderSecurityAsync());
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        await interactive.Dispatcher.InvokeAsync(() =>
        {
            typeof(ProfileSecurity).GetMethod("BeginEdit", flags)!.Invoke(page, null);
            typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(page, null);
            typeof(ProfileSecurity).GetField("showPasswords", flags)!.SetValue(page, true);
            typeof(ProfileSecurity).GetMethod("CancelEdit", flags)!.Invoke(page, null);
            typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(page, null);
        });
        check(!(bool)typeof(ProfileSecurity).GetField("isEditing", flags)!.GetValue(page)! &&
              !(bool)typeof(ProfileSecurity).GetField("showPasswords", flags)!.GetValue(page)!,
            "Cancel removes password inputs and restores masking without any credential request");
        var notifications = services.GetRequiredService<Radzen.NotificationService>();
        var feedbackPage = await interactive.Dispatcher.InvokeAsync(() => interactive.RenderSecurityAsync("incorrect-current"));
        check(notifications.Messages.Count == 0,
            "Password errors stay in the card without producing a popup notification");
        await interactive.Dispatcher.InvokeAsync(() => typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(feedbackPage, null));
        check(notifications.Messages.Count == 0, "Unrelated form renders do not create password popup notifications");
        foreach (var status in new[] { "current-required", "password-rules", "confirmation", "unchanged", "incorrect-current", "conflict", "rate-limit", "save-failed", "invalid-form", "form-expired" })
        {
            html = await Render(status);
            var feedbackCount = System.Text.RegularExpressions.Regex.Matches(html, "id=\"profile-password-feedback\"").Count;
            await interactive.Dispatcher.InvokeAsync(() => interactive.RenderSecurityAsync(status));
            check(feedbackCount == 1 && html.Contains("Password settings") && notifications.Messages.Count == 0,
                $"{status} displays one in-card message with a neutral heading and no popup");
        }
        html = await Render("rate-limit");
        check(html.Contains("is-warning") && html.Contains("Wait up to 5 minutes, then try again.") && !html.Contains("5 attempts"),
            "Rate-limit feedback uses an amber warning and a short retry instruction");

        var feedback = services.GetRequiredService<StaffProfilePasswordFeedback>();
        var successToken = feedback.CreateSuccessToken();
        var expiredToken = services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("ProjectLens.Profile.PasswordChange.Success.v1").ToTimeLimitedDataProtector()
            .Protect("password-changed", DateTimeOffset.UtcNow.AddMinutes(-1));
        check(feedback.IsSuccessToken(successToken) && !feedback.IsSuccessToken("1") && !feedback.IsSuccessToken("invalid-token") &&
              !feedback.IsSuccessToken(successToken[..12] + (successToken[12] == 'A' ? "B" : "A") + successToken[13..]) && !feedback.IsSuccessToken(expiredToken),
            "Success feedback requires a valid, untampered and unexpired server-issued token");
        async Task<string> RenderLogin(string token, string? error = null) => await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<LoginWithFeedback>(ParameterView.FromDictionary(new Dictionary<string, object?>
            { [nameof(LoginWithFeedback.TestToken)] = token, [nameof(LoginWithFeedback.TestError)] = error }))).ToHtmlString());
        check(!(await RenderLogin("1")).Contains("Password changed successfully") && !(await RenderLogin(expiredToken)).Contains("Password changed successfully"),
            "A typed or expired login URL cannot display a false password-change success notification");
        check((await RenderLogin(successToken)).Contains("Password changed successfully") && (await RenderLogin(successToken)).Contains("Sign in with your new password.") &&
              !(await RenderLogin(successToken, "1")).Contains("Password changed successfully"),
            "The login success message explains the next step and does not appear alongside a failed sign-in");
    }

    internal sealed class PasswordRepository : IStaffProfilePasswordRepository
    {
        public readonly string OtherHash = StaffPasswordHasher.Hash("other demonstration password");
        public readonly Dictionary<int, string> Hashes = new() { [42] = StaffPasswordHasher.Hash(OldPassword) };
        public int Reads, Writes, LastId;
        public bool Conflict, Fail;
        public CancellationToken LastToken;
        public PasswordRepository() { Hashes[7] = OtherHash; }
        public Task<string?> GetHashAsync(int staffId, CancellationToken cancellationToken = default)
        { Reads++; LastId = staffId; LastToken = cancellationToken; if (Fail) throw new IOException("Sensitive database diagnostic"); return Task.FromResult(Hashes.GetValueOrDefault(staffId)); }
        public Task<bool> TryUpdateAsync(int staffId, string expectedHash, string newHash, CancellationToken cancellationToken = default)
        {
            LastId = staffId; LastToken = cancellationToken;
            if (Conflict || !Hashes.TryGetValue(staffId, out var old) || old != expectedHash) return Task.FromResult(false);
            Writes++; Hashes[staffId] = newHash; return Task.FromResult(true);
        }
    }
    private sealed class TestAntiforgeryState : AntiforgeryStateProvider
    {
        public override AntiforgeryRequestToken? GetAntiforgeryToken() => new("SyntheticToken", "__RequestVerificationToken");
    }
    private sealed class SignedOutAuthentication : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));
    }
    private sealed class LoginWithFeedback : ProjectLens.Components.Pages.Login
    {
        [Parameter] public string? TestToken { get; set; }
        [Parameter] public string? TestError { get; set; }
        protected override void OnParametersSet()
        {
            PasswordChanged = TestToken;
            Error = TestError;
            base.OnParametersSet();
        }
    }
    private sealed class PasswordDatabaseFactory(PasswordCommands capture) : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() => new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=unused;Database=unused;Integrated Security=True;TrustServerCertificate=True")
            .AddInterceptors(new NoPasswordConnection(), capture).Options);
        public Task<ApplicationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) => Task.FromResult(CreateDbContext());
    }
    private sealed class NoPasswordConnection : DbConnectionInterceptor
    {
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default) => ValueTask.FromResult(InterceptionResult.Suppress());
    }
    private sealed class PasswordCommands : DbCommandInterceptor
    {
        public string? SavedHash;
        public int ChangedRows = 1, OwnerParameter;
        public string ReadSql = "", UpdateSql = "";
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            UpdateSql = command.CommandText;
            OwnerParameter = command.Parameters.Cast<DbParameter>().Where(p => p.Value is int).Select(p => (int)p.Value!).Single();
            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(ChangedRows));
        }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            ReadSql = command.CommandText;
            var table = new DataTable(); table.Columns.Add("Password", typeof(string));
            if (SavedHash is not null) table.Rows.Add(SavedHash);
            return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(table.CreateDataReader()));
        }
    }
#pragma warning disable BL0006
    private sealed class SecurityRenderer(IServiceProvider services) : Renderer(services, services.GetRequiredService<ILoggerFactory>())
    {
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
        protected override Task UpdateDisplayAsync(in RenderBatch batch) => Task.CompletedTask;
        protected override void HandleException(Exception exception) => throw new InvalidOperationException("Security form rendering failed", exception);
        public async Task<ProfileSecurity> RenderSecurityAsync(string? status = null)
        {
            var component = (ProfileSecurity)InstantiateComponent(typeof(ProfileSecurity));
            await RenderRootComponentAsync(AssignRootComponentId(component), ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ProfileSecurity.Status)] = status })); return component;
        }
    }
#pragma warning restore BL0006
}

