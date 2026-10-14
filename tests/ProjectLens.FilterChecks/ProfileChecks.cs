using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using ProjectLens.Components.Features.Profile.Components;
using ProjectLens.Components.Features.Profile.Pages;
using ProjectLens.Infrastructure;
using ProjectLens.Services;

internal static class ProfileChecks
{
    public static async Task RunAsync()
    {
        var passed = 0;
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            Console.WriteLine("PASS: " + name);
            passed++;
        }

        var factory = new UnavailableDatabaseFactory();
        foreach (var (identity, value) in new (string?, string?)[]
                 { (null, "42"), ("Test", null), ("Test", "invalid"), ("Test", "0"), ("Test", "-1") })
        {
            var claims = value is null ? Array.Empty<Claim>() : [new Claim(ClaimTypes.NameIdentifier, value)];
            var service = new StaffProfileService(new ProfileAuthentication(new(new ClaimsIdentity(claims, identity))), factory);
            Check(await service.GetCurrentAsync() is null && factory.Calls == 0,
                $"Unauthenticated or invalid identity ({identity ?? "anonymous"}, {value ?? "missing"}) cannot read staff data");
        }

        var authorization = typeof(MyProfile).GetCustomAttribute<AuthorizeAttribute>();
        Check(authorization is not null && authorization.Roles is null && authorization.Policy is null,
            "Profile route requires authentication and remains available to all staff roles");
        Check(typeof(MyProfile).GetCustomAttribute<RouteAttribute>()?.Template == "/profile",
            "Profile uses a fixed route without a selectable staff ID");

        var fixture = new StaffProfile("Min Thant", "PL-0042", new(2024, 1, 15), null,
            "Engineering", "Platform Team", "Project Manager");
        var mock = new ProfileFixtureService { Value = fixture };
        await using var services = new ServiceCollection().AddLogging().AddSingleton<Radzen.NotificationService>().AddSingleton<IStaffProfileService>(mock)
            .AddSingleton<IStaffProfilePhotoService, ProfilePhotoChecks.PagePhotoService>()
            .AddSingleton<IStaffProfileProjectsService, ProfileProjectChecks.PageProjectsService>()
            .AddSingleton<IStaffProfileWorkSummaryService, ProfileWorkChecks.PageWorkService>()
            .AddSingleton<IJSRuntime, HolidayTestJS>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        async Task<string> Render() => await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<MyProfile>()).ToHtmlString());

        var html = await Render();
        Check(new[] { "Min Thant", "PL-0042", "15 Jan 2024", "Engineering", "Platform Team", "Project Manager" }
                .All(html.Contains), "Profile renders the staff service's current identity and membership");
        Check(html.Contains(">MT</span>") && !html.Contains("<img"), "Missing photo uses staff initials");
        Check(!html.Contains("NRC") && !html.Contains("birth") && !html.Contains("PBKDF2-SHA256") && !html.Contains("Preferences"),
            "Profile excludes personal identifiers, stored password hashes and deferred preferences");
        Check(System.Text.RegularExpressions.Regex.Matches(html, "class=\"profile-accordion-toggle\" aria-expanded=\"false\"").Count == 4 &&
              System.Text.RegularExpressions.Regex.Matches(html, "-panel\" hidden").Count == 4,
            "All four Profile detail panels start collapsed with accessible headings while identity stays visible");

        foreach (var (status, message) in new[] { ("confirmation", "New passwords do not match"), ("incorrect-current", "Current password is incorrect") })
        {
            var feedbackHtml = await renderer.Dispatcher.InvokeAsync(async () =>
                (await renderer.RenderComponentAsync<ProfileWithSecurityFeedback>(ParameterView.FromDictionary(
                    new Dictionary<string, object?> { [nameof(ProfileWithSecurityFeedback.TestSecurityStatus)] = status }))).ToHtmlString());
            Check(feedbackHtml.Contains(message) && feedbackHtml.Contains("id=\"profile-password-form\"") &&
                  System.Text.RegularExpressions.Regex.Matches(feedbackHtml, "id=\"profile-password-feedback\"").Count == 1,
                $"The complete Profile page passes {status} feedback into its Account Security form");
            Check(feedbackHtml.Contains("aria-expanded=\"true\" aria-controls=\"profile-security-panel\"") &&
                  !feedbackHtml.Contains("id=\"profile-security-panel\" hidden"),
                $"The Account Security accordion automatically reveals {status} validation feedback");
        }
        await ProfileAccordionChecks.RunAsync(services, Check);

        // Preview uses the actual compiled Razor page; fixture data never enters production registration.
        var previewDirectory = Path.GetFullPath("artifacts/profile-stage1");
        Directory.CreateDirectory(previewDirectory);
        var css = await File.ReadAllTextAsync("ProjectLens/Components/Features/Profile/Pages/MyProfile.razor.css");
        await File.WriteAllTextAsync(Path.Combine(previewDirectory, "profile-preview.html"),
            "<!doctype html><html lang='en'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>" +
            "<title>Stage 1 · ProjectLens Profile</title><link href='https://fonts.googleapis.com/css2?family=Inter:wght@400;500;600;700&family=Material+Icons&display=swap' rel='stylesheet'>" +
            "<style>body{margin:0;padding:24px;background:#f6f8fc}*{box-sizing:border-box}@media(max-width:640px){body{padding:16px}}" + css +
            "</style></head><body>" + html + "</body></html>");

        mock.Value = fixture with { Name = "  Aye  ", PhotoUrl = "/uploads/staff/photo.png", Department = null, Team = null, Role = null };
        html = await Render();
        Check(html.Contains("src=\"/uploads/staff/photo.png\"") && html.Contains("Unassigned"),
            "Existing photo is rendered and missing membership has an explicit fallback");
        mock.Value = fixture with { Name = "  Aye  ", JoinDate = default };
        html = await Render();
        Check(html.Contains(">A</span>") && html.Contains("Not recorded") && !html.Contains("0001"),
            "Single-word names and missing join dates display gracefully");
        mock.Value = fixture with { Name = "  " };
        html = await Render();
        Check(html.Contains(">?</span>") && html.Contains("Not recorded"), "Empty names have a readable fallback");
        mock.Value = null;
        html = await Render();
        Check(html.Contains("Staff record unavailable") && !html.Contains("PL-0042"),
            "Missing staff records do not leak a prior profile");
        mock.Error = new InvalidOperationException("Sensitive database diagnostic");
        html = await Render();
        Check(html.Contains("Could not load your profile") && html.Contains("Try again") &&
              !html.Contains("Sensitive database diagnostic"), "Database failures show a retry action without exposing diagnostics");
        mock.Error = null;
        mock.Value = fixture;
        Check((await Render()).Contains("PL-0042"), "A subsequent successful load recovers from the error");

        await ProfilePhotoChecks.RunAsync(Check);
        await ProfileProjectChecks.RunAsync(Check);
        await ProfileWorkChecks.RunAsync(Check);
        await ProfilePasswordChecks.RunAsync(Check);
        Console.WriteLine($"All {passed} Profile checks passed.");
    }

    private sealed class ProfileFixtureService : IStaffProfileService
    {
        public StaffProfile? Value;
        public Exception? Error;
        public Task<StaffProfile?> GetCurrentAsync(CancellationToken cancellationToken = default) =>
            Error is null ? Task.FromResult(Value) : Task.FromException<StaffProfile?>(Error);
    }

    // Exercises the actual page's child binding without accessing a real account or database.
    private sealed class ProfileWithSecurityFeedback : MyProfile
    {
        [Parameter] public string? TestSecurityStatus { get; set; }
        protected override void OnParametersSet()
        {
            SecurityStatus = TestSecurityStatus;
            base.OnParametersSet();
        }
    }

    private sealed class ProfileAuthentication(ClaimsPrincipal user) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(user));
    }

    private sealed class UnavailableDatabaseFactory : IDbContextFactory<ApplicationDbContext>
    {
        public int Calls;
        public ApplicationDbContext CreateDbContext() { Calls++; throw new InvalidOperationException("Database must not be accessed"); }
        public Task<ApplicationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) => Task.FromResult(CreateDbContext());
    }
}

