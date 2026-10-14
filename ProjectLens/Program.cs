using CurrieTechnologies.Razor.SweetAlert2;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Application.Repositories;
using ProjectLens.Application.Services;
using ProjectLens.Application.Validators;
using ProjectLens.Components;
using ProjectLens.Infrastructure;
using ProjectLens.Infrastructure.Auditing;
using ProjectLens.Infrastructure.Repositories;
using ProjectLens.Services;
using ProjectLens.Services.PasswordRecovery;
using ProjectLens.Shared.Services;
using Radzen;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Net.Http.Headers;
var builder = WebApplication.CreateBuilder(args);
// Blazor Server
builder.Services.AddRazorComponents()
   .AddInteractiveServerComponents(options =>
   {
       options.DetailedErrors = true;
   });
builder.Services.AddControllers();
builder.Services.AddAuthentication(
       CookieAuthenticationDefaults.AuthenticationScheme)
   .AddCookie(options =>
   {
       options.LoginPath = "/login";
       options.AccessDeniedPath = "/access-denied";
       options.Cookie.Name = "ProjectLens.Auth";
       options.Cookie.HttpOnly = true;
       options.Cookie.SameSite = SameSiteMode.Lax;
       options.ExpireTimeSpan = TimeSpan.FromHours(8);
       options.SlidingExpiration = true;
       options.EventsType = typeof(StaffCookieAuthenticationEvents);
   });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("ProjectsAccess", policy =>
        policy.RequireRole(
            AuthorizationRoles.Administrator,
            AuthorizationRoles.ProjectManager));
    options.AddPolicy("AdminOnly", policy =>
        policy.RequireRole(AuthorizationRoles.Administrator));
});
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddConfigurationAuthorization();


// Radzen
builder.Services.AddRadzenComponents()
   .AddRadzenCookieThemeService(options =>
   {
       options.Name = "MyApplicationTheme";
       options.Duration = TimeSpan.FromDays(365);
   });
// Database
builder.Services.AddDbContextFactory<ApplicationDbContext>(
   (serviceProvider, options) =>
   {
       options.UseSqlServer(
           builder.Configuration.GetConnectionString("DefaultConnection"),
           sqlOptions =>
           {
               sqlOptions.EnableRetryOnFailure(
                   maxRetryCount: 5,
                   maxRetryDelay: TimeSpan.FromSeconds(10),
                   errorNumbersToAdd: null);
           });
       options.AddInterceptors(
           serviceProvider.GetRequiredService<AuditSaveChangesInterceptor>());
       options.EnableDetailedErrors();
   },
   ServiceLifetime.Scoped);
builder.Services.AddScoped(provider =>
{
    var factory = provider.GetRequiredService<
        IDbContextFactory<ApplicationDbContext>>();
    return factory.CreateDbContext();
});
// Repositories
builder.Services.AddScoped<IProjectRepository, ProjectRepository>();
builder.Services.AddScoped<IMemberAssignedProjectRepository,
   MemberAssignedProjectRepository>();
builder.Services.AddScoped<IPhaseMasterRepository, PhaseMasterRepository>();
builder.Services.AddScoped<IProjectPhaseRepository, ProjectPhaseRepository>();
builder.Services.AddScoped<IProjectPhaseCustomFieldRepository,
   ProjectPhaseCustomFieldRepository>();
builder.Services.AddScoped<IProjectPhaseCustomFieldService,
   ProjectPhaseCustomFieldService>();
builder.Services.AddScoped<IProjectPhaseService, ProjectPhaseService>();
builder.Services.AddScoped<ITaskDetailsRepository, TaskDetailsRepository>();
builder.Services.AddScoped<ITaskDetailsService, TaskDetailsService>();
builder.Services.AddScoped<IWBSRepository, WBSRepository>();
builder.Services.AddScoped<IWBSService, WBSService>();
builder.Services.AddScoped<IStaffRegistrationRepository,
   StaffRegistrationRepository>();
builder.Services.AddScoped<IStaffDirectoryRepository, StaffDirectoryRepository>();
builder.Services.AddScoped<StaffRegistrationValidator>();
builder.Services.AddScoped<IStaffRegistrationService,
   StaffRegistrationService>();
builder.Services.AddScoped<IStaffDirectoryService, StaffDirectoryService>();
builder.Services.AddOptions<StaffPhotoStorageOptions>()
   .Bind(builder.Configuration.GetSection(
       StaffPhotoStorageOptions.SectionName))
   .Validate(
       options => StaffPhotoStorageOptions.IsValidFormat(
           options.FileNameFormat),
       "StaffPhotos:FileNameFormat must include {staffId} and {uniqueId} once, with optional {timestamp} and safe filename characters.")
   .ValidateOnStart();
builder.Services.AddScoped<IStaffPhotoStorage, StaffPhotoStorage>();
builder.Services.AddScoped<ITaskPhaseEntryRepository,
   TaskPhaseEntryRepository>();
builder.Services.AddScoped<ITaskPhaseEntryService,
   TaskPhaseEntryService>();
builder.Services.AddScoped<ISystemSettingRepository,
   SystemSettingRepository>();
builder.Services.AddScoped<IWorkingCalendarRepository,
   WorkingCalendarRepository>();
builder.Services.AddScoped<IWorkingCalendarService,
   WorkingCalendarService>();
builder.Services.AddScoped<ISystemSettingService, SystemSettingService>();
builder.Services.AddScoped<IHolidayRepository, WorkingCalendarRepository>();
builder.Services.AddScoped<IHolidayConfigurationService,
   HolidayConfigurationService>();
builder.Services.AddScoped<StaffAuthenticationService>();
builder.Services.AddScoped<StaffAuthenticationVersion>();
builder.Services.AddScoped<StaffCookieAuthenticationEvents>();
builder.Services.AddScoped<AuthenticationStateProvider,
   StaffRevalidatingAuthenticationStateProvider>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddGmailEmailDelivery(
   builder.Configuration,
   builder.Environment);
builder.Services.AddScoped<IPermissionService, PermissionService>();
builder.Services.AddScoped<IStaffManagementAuthorization, StaffManagementAuthorization>();
builder.Services.AddScoped<RolePermissionConfigurationService>();
builder.Services.AddScoped<ITaskAuthorization, TaskAuthorization>();
builder.Services.AddProfilePasswordSecurity();
builder.Services.AddPasswordRecovery(
   builder.Configuration,
   builder.Environment);
builder.Services.AddScoped<IStaffProfileService, StaffProfileService>();
builder.Services.AddScoped<IStaffProfileProjectsRepository,
   StaffProfileProjectsRepository>();
builder.Services.AddScoped<IStaffProfileProjectsService,
   StaffProfileProjectsService>();
builder.Services.AddScoped<IStaffProfileWorkRepository,
   StaffProfileWorkRepository>();
builder.Services.AddScoped<IStaffProfileWorkSummaryService,
   StaffProfileWorkSummaryService>();
builder.Services.AddScoped<IStaffProfilePhotoRepository,
   StaffProfilePhotoRepository>();
builder.Services.AddScoped<IStaffProfilePhotoService,
   StaffProfilePhotoService>();
builder.Services.AddScoped<StaffProfilePhotoChanges>();
// Services
builder.Services.AddScoped<IProjectService, ProjectService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IPhaseMasterService, PhaseMasterService>();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<AuditSaveChangesInterceptor>();
builder.Services.AddScoped<IAuditLogRepository, AuditLogRepository>();
builder.Services.AddScoped<IAuditLogService, AuditLogService>();
builder.Services.AddSweetAlert2();
builder.Services.AddHttpClient();
var app = builder.Build();
// Downloads
app.MapGet("/downloads/holiday-import-template", () =>
       Results.File(
           HolidayExcel.Template(),
           HolidayExcel.ContentType,
           "Holiday_Import_Template.xlsx"))
   .RequireAuthorization(ConfigurationAuthorization.HolidaysAccess);
using (var scope = app.Services.CreateScope())
{
    await StaffDataInitializer.InitializeAsync(
        scope.ServiceProvider.GetRequiredService<
            IDbContextFactory<ApplicationDbContext>>());
}
app.MapGet("/downloads/staff-import-template", async (
   IDbContextFactory<ApplicationDbContext> dbContextFactory,
   CancellationToken cancellationToken) =>
{
    const string resourceName =
        "ProjectLens.Shared.Template.Staff_Import_Template.xlsx";
    var assembly =
        typeof(ProjectLens.Application.Models.StaffImportResult).Assembly;
    using var stream =
        assembly.GetManifestResourceStream(resourceName);
    if (stream is null)
        return Results.NotFound();
    await using var db =
        await dbContextFactory.CreateDbContextAsync(cancellationToken);
    var positions = await db.Roles.AsNoTracking()
        .Where(x => x.Name != "")
        .Select(x => x.Name.Trim())
        .Distinct()
        .OrderBy(x => x)
        .ToListAsync(cancellationToken);
    var departments = await db.Departments.AsNoTracking()
        .Where(x => x.Name != "")
        .Select(x => x.Name.Trim())
        .Distinct()
        .OrderBy(x => x)
        .ToListAsync(cancellationToken);
    var teams = await db.Teams.AsNoTracking()
        .Where(x => x.Name != "")
        .Select(x => x.Name.Trim())
        .Distinct()
        .OrderBy(x => x)
        .ToListAsync(cancellationToken);
    var template =
        StaffImportTemplateBuilder.Build(
            stream, positions, departments, teams);
    return Results.File(
        template,
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "Staff_Import_Template.xlsx");
});
// Middleware
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseStaticFiles();
app.UseAntiforgery();
// Existing staff login
app.MapPost("/auth/login", async (
   HttpContext context,
   StaffAuthenticationService authentication,
   IAntiforgery antiforgery) =>
{
    await antiforgery.ValidateRequestAsync(context);
    var form = await context.Request.ReadFormAsync(
        context.RequestAborted);
    var staffId = form["staffId"].ToString();
    var password = form["password"].ToString();
    var returnUrl = form["returnUrl"].ToString();
    var staff = await authentication.AuthenticateAsync(
        staffId,
        password,
        context.RequestAborted);
    if (staff is null)
    {
        return Results.LocalRedirect(
            $"/login?error=1&returnUrl={Uri.EscapeDataString(SafeReturnUrl(returnUrl))}");
    }
    var claims = new List<Claim>
   {
       new(ClaimTypes.NameIdentifier, staff.Id.ToString()),
       new(ClaimTypes.Name, staff.Name),
       new(ClaimTypes.Role, staff.Role),
       new("staff_id", staff.StaffId),
       new(
           StaffAuthenticationVersion.ClaimName,
           staff.AuthenticationVersion.ToString(
               System.Globalization.CultureInfo.InvariantCulture))
   };
    if (staff.TeamId is int teamId)
    {
        claims.Add(new Claim("team_id", teamId.ToString()));
    }
    var principal = new ClaimsPrincipal(
        new ClaimsIdentity(
            claims,
            CookieAuthenticationDefaults.AuthenticationScheme));
    await context.SignInAsync(
        CookieAuthenticationDefaults.AuthenticationScheme,
        principal);
    return Results.LocalRedirect(SafeReturnUrl(returnUrl));
}).AllowAnonymous();
// Existing staff logout
app.MapPost("/auth/logout", async (
   HttpContext context,
   IAntiforgery antiforgery) =>
{
    await antiforgery.ValidateRequestAsync(context);
    await context.SignOutAsync(
        CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.LocalRedirect("/login");
}).RequireAuthorization();
// GitHub OAuth login
app.MapGet("/auth/github/login", (
   IConfiguration config,
   HttpContext context) =>
{
    var clientId = config["GitHubOAuth:ClientId"];
    var redirectUri = config["GitHubOAuth:RedirectUri"];
    if (string.IsNullOrWhiteSpace(clientId) ||
        !Uri.TryCreate(redirectUri, UriKind.Absolute, out var callbackUri) ||
        callbackUri.Scheme != Uri.UriSchemeHttps)
    {
        return Results.Problem(
            "GitHub OAuth configuration is missing or invalid.");
    }
    var state = Convert.ToHexString(
        RandomNumberGenerator.GetBytes(32));
    context.Response.Cookies.Append(
        "ProjectLens.GitHubOAuth.State",
        state,
        new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
            MaxAge = TimeSpan.FromMinutes(10),
            Path = "/"
        });
    var url =
        "https://github.com/login/oauth/authorize" +
        $"?client_id={Uri.EscapeDataString(clientId)}" +
        $"&redirect_uri={Uri.EscapeDataString(callbackUri.AbsoluteUri)}" +
        $"&scope={Uri.EscapeDataString("read:user")}" +
        $"&state={Uri.EscapeDataString(state)}";
    return Results.Redirect(url);
}).AllowAnonymous();
// GitHub OAuth callback
app.MapGet("/auth/github/callback", async (
   HttpContext context,
   IConfiguration config,
   IHttpClientFactory httpClientFactory,
   string? code,
   string? state,
   string? error) =>
{
    const string stateCookieName = "ProjectLens.GitHubOAuth.State";
    var expectedState =
        context.Request.Cookies[stateCookieName];
    context.Response.Cookies.Delete(
        stateCookieName,
        new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            Path = "/"
        });
    if (!string.IsNullOrWhiteSpace(error))
    {
        return Results.BadRequest(
            "GitHub authorization was denied or cancelled.");
    }
    if (string.IsNullOrWhiteSpace(code))
    {
        return Results.BadRequest(
            "Missing authorization code. Start the GitHub login flow again.");
    }
    if (string.IsNullOrWhiteSpace(state))
    {
        return Results.BadRequest(
            "Missing OAuth state in the callback URL.");
    }
    if (string.IsNullOrWhiteSpace(expectedState))
    {
        return Results.BadRequest(
            "OAuth state cookie was not received. Check HTTPS and browser cookies.");
    }
    var suppliedBytes = Encoding.UTF8.GetBytes(state);
    var expectedBytes = Encoding.UTF8.GetBytes(expectedState);
    if (!CryptographicOperations.FixedTimeEquals(
            suppliedBytes, expectedBytes))
    {
        return Results.BadRequest(
            "OAuth state mismatch. Start a fresh GitHub login.");
    }
    var clientId = config["GitHubOAuth:ClientId"];
    var clientSecret = config["GitHubOAuth:ClientSecret"];
    var redirectUri = config["GitHubOAuth:RedirectUri"];
    if (string.IsNullOrWhiteSpace(clientId) ||
        string.IsNullOrWhiteSpace(clientSecret) ||
        string.IsNullOrWhiteSpace(redirectUri))
    {
        return Results.Problem(
            "GitHub OAuth credentials or callback configuration are missing.");
    }
    var http = httpClientFactory.CreateClient();
    // Exchange authorization code for an access token.
    using var tokenRequest = new HttpRequestMessage(
        HttpMethod.Post,
        "https://github.com/login/oauth/access_token");
    tokenRequest.Headers.Accept.Add(
        new MediaTypeWithQualityHeaderValue("application/json"));
    tokenRequest.Content = new FormUrlEncodedContent(
        new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["code"] = code,
            ["redirect_uri"] = redirectUri
        });
    using var tokenResponse =
        await http.SendAsync(tokenRequest, context.RequestAborted);
    if (!tokenResponse.IsSuccessStatusCode)
    {
        return Results.Problem(
            "GitHub token exchange failed.",
            statusCode: StatusCodes.Status502BadGateway);
    }
    var tokenBody =
        await tokenResponse.Content.ReadAsStringAsync(
            context.RequestAborted);
    string? accessToken;
    try
    {
        using var tokenJson = JsonDocument.Parse(tokenBody);
        if (tokenJson.RootElement.TryGetProperty(
                "error", out _))
        {
            return Results.BadRequest(
                "GitHub rejected the authorization code. Start a fresh login.");
        }
        if (!tokenJson.RootElement.TryGetProperty(
                "access_token", out var accessTokenElement))
        {
            return Results.Problem(
                "GitHub did not return an access token.",
                statusCode: StatusCodes.Status502BadGateway);
        }
        accessToken = accessTokenElement.GetString();
    }
    catch (JsonException)
    {
        // Do not expose the raw response, which may contain sensitive data.
        return Results.Problem(
            "GitHub returned an unexpected token response.",
            statusCode: StatusCodes.Status502BadGateway);
    }
    if (string.IsNullOrWhiteSpace(accessToken))
    {
        return Results.Problem(
            "GitHub returned an empty access token.",
            statusCode: StatusCodes.Status502BadGateway);
    }
    // Retrieve the authenticated GitHub user's profile.
    using var userRequest = new HttpRequestMessage(
        HttpMethod.Get,
        "https://api.github.com/user");
    userRequest.Headers.Authorization =
        new AuthenticationHeaderValue("Bearer", accessToken);
    userRequest.Headers.UserAgent.ParseAdd("ProjectLens");
    using var userResponse =
        await http.SendAsync(userRequest, context.RequestAborted);
    if (!userResponse.IsSuccessStatusCode)
    {
        return Results.Problem(
            "Could not retrieve the GitHub user.",
            statusCode: StatusCodes.Status502BadGateway);
    }
    using var userJson = JsonDocument.Parse(
        await userResponse.Content.ReadAsStringAsync(
            context.RequestAborted));
    if (!userJson.RootElement.TryGetProperty(
            "login", out var loginElement))
    {
        return Results.Problem(
            "GitHub user response did not contain a login.");
    }
    var githubLogin = loginElement.GetString();
    // Verification only. No token is returned to the browser.
    // This does not authenticate the user into ProjectLens
    // or grant Copilot model access.
    return Results.Content(
        $"GitHub OAuth successful. Connected account: {githubLogin}. " +
        "No Copilot token has been saved.",
        "text/plain");
}).AllowAnonymous();
app.MapStaticAssets();
app.MapProfilePasswordChange();
app.MapPasswordRecovery();
app.MapRazorComponents<App>()
   .AddInteractiveServerRenderMode();
app.Run();
static string SafeReturnUrl(string? returnUrl) =>
   !string.IsNullOrWhiteSpace(returnUrl) &&
   Uri.IsWellFormedUriString(returnUrl, UriKind.Relative) &&
   returnUrl.StartsWith('/') &&
   !returnUrl.StartsWith("//")
       ? returnUrl
       : "/";
