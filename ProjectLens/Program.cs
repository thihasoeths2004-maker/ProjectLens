using CurrieTechnologies.Razor.SweetAlert2;
using GitHub.Copilot;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Application.Repositories;
using ProjectLens.Application.Services;
using ProjectLens.Application.Validators;
using ProjectLens.Components;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Infrastructure.Auditing;
using ProjectLens.Infrastructure.Repositories;
using ProjectLens.Infrastructure.Security;
using ProjectLens.Infrastructure.Services;
using ProjectLens.Infrastructure.Services.Copilot;
using ProjectLens.Services;
using ProjectLens.Services.PasswordRecovery;
using ProjectLens.Shared.Services;
using Radzen;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

var bootstrapAdmin = args.Length > 0 && args[0] == BootstrapAdministrator.Command;
if (bootstrapAdmin && args.Length != 1)
{
    Console.Error.WriteLine("Run bootstrap-admin without additional arguments. Supply the password through secure configuration.");
    Environment.ExitCode = 1;
    return;
}

var builder = WebApplication.CreateBuilder(bootstrapAdmin ? [] : args);
var bootstrapPassword = bootstrapAdmin ? builder.Configuration[BootstrapAdministrator.PasswordKey] : null;
if (bootstrapAdmin && !BootstrapAdministrator.IsValidTemporaryPassword(bootstrapPassword))
{
    Console.Error.WriteLine($"Set {BootstrapAdministrator.PasswordKey} to a generated temporary password of at least " +
        $"{BootstrapAdministrator.TemporaryPasswordMinimumLength} characters and at most {ProjectLens.Shared.Constants.StaffPasswordRules.MaximumLength}.");
    Environment.ExitCode = 1;
    return;
}
// Blazor Server
builder.Services.AddRazorComponents()
   .AddInteractiveServerComponents(options =>
   {
       options.DetailedErrors = builder.Environment.IsDevelopment();
   });
builder.Services.AddControllers();
builder.Services.AddExceptionHandler<RequestExceptionHandler>();
builder.Services.AddProblemDetails();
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
builder.Services.AddScoped<IWBSBulkDeleteService, WBSBulkDeleteService>();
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
builder.Services.AddScoped<PermissionService>();
builder.Services.AddScoped<IPermissionService>(services => services.GetRequiredService<PermissionService>());
// Register and summaries share one authorized External Review service.
builder.Services.AddScoped<IExternalReviewService, ExternalReviewService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IStaffManagementAuthorization, StaffManagementAuthorization>();
builder.Services.AddScoped<RolePermissionConfigurationService>();
builder.Services.AddScoped<OrganizationConfigurationService>();
builder.Services.AddScoped<ITaskAuthorization, TaskAuthorization>();
builder.Services.AddScoped<IProjectAuthorization, ProjectAuthorization>();
builder.Services.AddProfilePasswordSecurity();
builder.Services.AddBootstrapAdminPasswordChange();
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

builder.Services.AddScoped<ProjectLens.Infrastructure.Services.Copilot.GitHubCopilotConnectionService>();
builder.Services.AddScoped<ProjectLens.Infrastructure.Services.Copilot.AtlasToolHandlers>();
builder.Services.AddScoped<ProjectLens.Infrastructure.Services.Copilot.AtlasInsightsTools>();
builder.Services.AddScoped<ProjectLens.Infrastructure.Services.Copilot.AtlasWorkQueryService>();
builder.Services.AddScoped<
    IGitHubCopilotService,
    GitHubCopilotService>();
// Services
builder.Services.AddScoped<IProjectService, ProjectService>();
builder.Services.AddScoped<ProjectNameValidationService>();
builder.Services.AddScoped<ProjectLens.Services.WbsImport.WbsImportService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IPhaseMasterService, PhaseMasterService>();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<AuditSaveChangesInterceptor>();
builder.Services.AddScoped<IAuditLogRepository, AuditLogRepository>();
builder.Services.AddScoped<IAuditLogService, AuditLogService>();
builder.Services.AddScoped<IProjectLifecycleService, ProjectLifecycleService>();
builder.Services.AddSweetAlert2();
builder.Services.AddHttpClient();
GitHubOAuthHttp.Register(builder.Services);
var app = builder.Build();
if (bootstrapAdmin)
{
    await using (app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var created = await BootstrapAdministrator.CreateAsync(
            scope.ServiceProvider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>(),
            bootstrapPassword!, scope.ServiceProvider.GetRequiredService<TimeProvider>());
        Console.WriteLine(created
            ? $"Created {BootstrapAdministrator.StaffId}. Remove the setup secret and change the temporary password at first sign-in."
            : $"{BootstrapAdministrator.StaffId} already exists. Its credentials were preserved.");
    }
    return;
}

// Downloads
app.MapGet("/downloads/holiday-import-template", () =>
       Results.File(
           HolidayExcel.Template(),
           HolidayExcel.ContentType,
           "Holiday_Import_Template.xlsx"))
   .RequireAuthorization(ConfigurationAuthorization.HolidaysAccess);
await using (var scope = app.Services.CreateAsyncScope())
{
    var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
    await StaffDataInitializer.InitializeAsync(dbFactory);
    if (!await BootstrapAdministrator.ExistsAsync(dbFactory))
    {
        Console.Error.WriteLine($"Administrator setup is required. Configure {BootstrapAdministrator.PasswordKey} and run {BootstrapAdministrator.Command}.");
        Environment.ExitCode = 1;
        return;
    }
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
app.UseExceptionHandler();
if (!app.Environment.IsDevelopment())
{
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
    if (staff.MustChangePassword)
        return Results.LocalRedirect(BootstrapAdminPasswordEndpoint.PagePath);

    var claims = new List<Claim>
   {
       new(ClaimTypes.NameIdentifier, staff.Id.ToString()),
       new(ClaimTypes.Name, staff.Name),
       new(ClaimTypes.Role, staff.Role),
       new("staff_id", staff.StaffId),
       new(AtlasBrowserSession.ClaimName, Guid.NewGuid().ToString("N")),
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
    HttpContext context,
    IDataProtectionProvider dataProtectionProvider) =>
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

    // Get the currently logged-in ProjectLens user.
    var staffIdValue = context.User.FindFirstValue(
        ClaimTypes.NameIdentifier);

    if (!int.TryParse(staffIdValue, out var staffId))
    {
        return Results.Unauthorized();
    }

    // Generate a random OAuth state value.
    var state = Convert.ToHexString(
        RandomNumberGenerator.GetBytes(32));

    // Bind the state to this ProjectLens user and protect it.
    var protector = dataProtectionProvider.CreateProtector(
        "ProjectLens.GitHubOAuth.State.v1");

    var protectedState = protector.Protect(
        $"{staffId}|{state}|{DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds()}");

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
        $"&scope={Uri.EscapeDataString("read:user offline_access")}" +
        $"&state={Uri.EscapeDataString(protectedState)}" +
        "&prompt=select_account";


    return Results.Redirect(url);
}).RequireAuthorization();

// GitHub OAuth callback

app.MapGet("/auth/github/callback", async (
    HttpContext context,
    IConfiguration config,
    IHttpClientFactory httpClientFactory,
    IDbContextFactory<ApplicationDbContext> dbContextFactory,
    IDataProtectionProvider dataProtectionProvider,
    ILoggerFactory loggerFactory,
    string? code,
    string? state,
    string? error) =>
{
    const string stateCookieName = "ProjectLens.GitHubOAuth.State";
    var oauthLogger = loggerFactory.CreateLogger("ProjectLens.GitHubOAuth");

    var expectedState = context.Request.Cookies[stateCookieName];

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
        return Results.BadRequest(
            "GitHub authorization was denied or cancelled.");

    if (string.IsNullOrWhiteSpace(code) ||
        string.IsNullOrWhiteSpace(state) ||
        string.IsNullOrWhiteSpace(expectedState))
    {
        return Results.BadRequest(
            "OAuth information is missing. Start the GitHub connection again.");
    }

    // Unprotect the state generated by the login endpoint.
    string statePayload;

    try
    {
        var stateProtector = dataProtectionProvider.CreateProtector(
            "ProjectLens.GitHubOAuth.State.v1");

        statePayload = stateProtector.Unprotect(state);
    }
    catch (CryptographicException)
    {
        return Results.BadRequest(
            "Invalid OAuth state. Start the GitHub connection again.");
    }

    var stateParts = statePayload.Split('|');

    if (stateParts.Length != 3 ||
        !int.TryParse(stateParts[0], out var initiatingStaffId) ||
        !long.TryParse(stateParts[2], out var expiryTimestamp))
    {
        return Results.BadRequest("Invalid OAuth state payload.");
    }

    var stateBytes = Encoding.UTF8.GetBytes(stateParts[1]);
    var cookieBytes = Encoding.UTF8.GetBytes(expectedState);

    if (stateBytes.Length != cookieBytes.Length ||
        !CryptographicOperations.FixedTimeEquals(
            stateBytes, cookieBytes))
    {
        return Results.BadRequest(
            "OAuth state mismatch. Start the GitHub connection again.");
    }

    if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > expiryTimestamp)
    {
        return Results.BadRequest(
            "GitHub connection expired. Please try again.");
    }

    // The callback must belong to the same logged-in ProjectLens user.
    var currentStaffIdValue = context.User.FindFirstValue(
        ClaimTypes.NameIdentifier);

    if (!int.TryParse(currentStaffIdValue, out var currentStaffId) ||
        currentStaffId != initiatingStaffId)
    {
        return Results.BadRequest(
            "The logged-in ProjectLens account changed. Start again.");
    }

    var clientId = config["GitHubOAuth:ClientId"];
    var clientSecret = config["GitHubOAuth:ClientSecret"];
    var redirectUri = config["GitHubOAuth:RedirectUri"];

    if (string.IsNullOrWhiteSpace(clientId) ||
        string.IsNullOrWhiteSpace(clientSecret) ||
        string.IsNullOrWhiteSpace(redirectUri))
    {
        return Results.Problem(
            "GitHub OAuth configuration is missing.");
    }

    using var http = httpClientFactory.CreateClient(GitHubOAuthHttp.ClientName);

    // Exchange the authorization code for a GitHub access token.
    HttpResponseMessage tokenResponse;
    try
    {
        tokenResponse = await GitHubOAuthHttp.SendAsync(http, () => new HttpRequestMessage(
            HttpMethod.Post, "https://github.com/login/oauth/access_token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId, ["client_secret"] = clientSecret,
                ["code"] = code, ["redirect_uri"] = redirectUri
            })
        }, "authorization-code exchange", oauthLogger, context.RequestAborted);
    }
    catch (TimeoutException)
    {
        return Results.Problem(
            "The GitHub token exchange did not complete in time. Start the GitHub connection again.",
            statusCode: StatusCodes.Status504GatewayTimeout);
    }
    catch (HttpRequestException)
    {
        return Results.Problem(
            "ProjectLens could not reach GitHub over HTTPS. Check the laptop's " +
            "VPN, antivirus HTTPS inspection, or firewall settings and try again.",
            statusCode: StatusCodes.Status502BadGateway);
    }
    using var tokenResponseLease = tokenResponse;

    if (!tokenResponse.IsSuccessStatusCode)
    {
        return Results.Problem(
            "GitHub token exchange failed.",
            statusCode: StatusCodes.Status502BadGateway);
    }

    var tokenBody = await tokenResponse.Content.ReadAsStringAsync(
        context.RequestAborted);

string? accessToken;
    string? refreshToken = null;
    long? expiresInSeconds = null;
    long? refreshTokenExpiresInSeconds = null;

    try
    {
        using var tokenJson = JsonDocument.Parse(tokenBody);
        var root = tokenJson.RootElement;

        if (root.TryGetProperty("error", out _))
        {
            GitHubOAuthHttp.LogOAuthError(oauthLogger, "authorization-code exchange", root);
            return Results.BadRequest(
                "GitHub rejected the authorization code. Please try again.");
        }

        if (!root.TryGetProperty("access_token", out var accessTokenElement))
        {
            return Results.Problem(
                "GitHub did not return an access token.",
                statusCode: StatusCodes.Status502BadGateway);
        }

        accessToken = accessTokenElement.GetString();

        if (root.TryGetProperty("refresh_token", out var refreshTokenElement))
            refreshToken = refreshTokenElement.GetString();

        if (root.TryGetProperty("expires_in", out var expiresElement) &&
            expiresElement.TryGetInt64(out var expiresValue))
        {
            expiresInSeconds = expiresValue;
        }

        if (root.TryGetProperty(
                "refresh_token_expires_in", out var refreshExpiresElement) &&
            refreshExpiresElement.TryGetInt64(out var refreshExpiresValue))
        {
            refreshTokenExpiresInSeconds = refreshExpiresValue;
        }
    }
    catch (JsonException)
    {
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

    if (string.IsNullOrWhiteSpace(refreshToken) ||
        expiresInSeconds is not > 0 ||
        refreshTokenExpiresInSeconds is not > 0)
    {
        return Results.Problem(
            "GitHub did not provide the required expiring-token information. " +
            "Check your GitHub OAuth app settings and reconnect.",
            statusCode: StatusCodes.Status502BadGateway);
    }

    // Retrieve the GitHub account associated with this token.


    // Retrieve the GitHub account associated with this token.
    HttpResponseMessage userResponse;
    try
    {
        userResponse = await GitHubOAuthHttp.SendAsync(http, () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            return request;
        }, "user-profile lookup", oauthLogger, context.RequestAborted);
    }
    catch (TimeoutException)
    {
        return Results.Problem(
            "GitHub's profile lookup did not complete in time. Start the GitHub connection again.",
            statusCode: StatusCodes.Status504GatewayTimeout);
    }
    catch (HttpRequestException)
    {
        return Results.Problem(
            "ProjectLens could not reach GitHub over HTTPS. Check the laptop's " +
            "VPN, antivirus HTTPS inspection, or firewall settings and try again.",
            statusCode: StatusCodes.Status502BadGateway);
    }

    using var userResponseLease = userResponse;
    if (!userResponse.IsSuccessStatusCode)
    {
        return Results.Problem(
            "Could not retrieve the GitHub user.",
            statusCode: StatusCodes.Status502BadGateway);
    }

    string? githubLogin;

    try
    {
        using var userJson = JsonDocument.Parse(
            await userResponse.Content.ReadAsStringAsync(
                context.RequestAborted));

        if (!userJson.RootElement.TryGetProperty(
                "login", out var loginElement))
        {
            return Results.Problem(
                "GitHub user response did not contain a login.");
        }

        githubLogin = loginElement.GetString();
    }
    catch (JsonException)
    {
        return Results.Problem(
            "GitHub returned an unexpected user response.",
            statusCode: StatusCodes.Status502BadGateway);
    }

    if (string.IsNullOrWhiteSpace(githubLogin))
    {
        return Results.Problem("GitHub username is empty.");
    }

    await using var db = await dbContextFactory.CreateDbContextAsync(
        context.RequestAborted);

    // Encrypt the access token before storing it.
    var tokenProtector = dataProtectionProvider.CreateProtector(
        "ProjectLens.GitHubCopilotConnection.AccessToken.v1");

    var protectedAccessToken = tokenProtector.Protect(accessToken);

    // Encrypt the refresh token before storing it.
    var refreshTokenProtector = dataProtectionProvider.CreateProtector(
        "ProjectLens.GitHubCopilotConnection.RefreshToken.v1");

    var protectedRefreshToken = string.IsNullOrWhiteSpace(refreshToken)
        ? null
        : refreshTokenProtector.Protect(refreshToken);



    var connection = await db.GitHubCopilotConnections
        .SingleOrDefaultAsync(
            x => x.StaffId == currentStaffId,
            context.RequestAborted);

    var now = DateTime.UtcNow;

    var accessTokenExpiresAtUtc = expiresInSeconds is > 0
        ? now.AddSeconds(expiresInSeconds.Value)
        : (DateTime?)null;

    var refreshTokenExpiresAtUtc = refreshTokenExpiresInSeconds is > 0
        ? now.AddSeconds(refreshTokenExpiresInSeconds.Value)
        : (DateTime?)null;

    if (connection is null)
    {
        connection = new GitHubCopilotConnection
        {
            StaffId = currentStaffId,
            GitHubLogin = githubLogin,
            ProtectedAccessToken = protectedAccessToken,
            ConnectedAtUtc = now,
            UpdatedAtUtc = now,
            ProtectedRefreshToken = protectedRefreshToken,
            AccessTokenExpiresAtUtc = accessTokenExpiresAtUtc,
            RefreshTokenExpiresAtUtc = refreshTokenExpiresAtUtc,
        };

        db.GitHubCopilotConnections.Add(connection);
    }
    else
    {
        connection.GitHubLogin = githubLogin;
        connection.ProtectedAccessToken = protectedAccessToken;
        connection.UpdatedAtUtc = now;
        connection.ProtectedRefreshToken = protectedRefreshToken;
        connection.AccessTokenExpiresAtUtc = accessTokenExpiresAtUtc;
        connection.RefreshTokenExpiresAtUtc = refreshTokenExpiresAtUtc;
    }

    await db.SaveChangesAsync(context.RequestAborted);

    // Never return the access token to the browser.
    // Return to Atlas after GitHub connects successfully.
    return Results.LocalRedirect("/atlas?github=connected");
}).RequireAuthorization();


app.MapPost("/auth/github/disconnect", async (
    HttpContext context,
    IAntiforgery antiforgery,
    IDbContextFactory<ApplicationDbContext> dbContextFactory) =>
{
    await antiforgery.ValidateRequestAsync(context);

    var staffIdValue = context.User.FindFirstValue(
        ClaimTypes.NameIdentifier);

    if (!int.TryParse(staffIdValue, out var staffId))
    {
        return Results.Unauthorized();
    }

    await using var db =
        await dbContextFactory.CreateDbContextAsync(
            context.RequestAborted);

    var connection = await db.GitHubCopilotConnections
        .SingleOrDefaultAsync(
            x => x.StaffId == staffId,
            context.RequestAborted);

    if (connection is not null)
    {
        db.GitHubCopilotConnections.Remove(connection);

        await db.SaveChangesAsync(context.RequestAborted);
    }

    return Results.LocalRedirect("/atlas?github=disconnected");
}).RequireAuthorization();


app.MapStaticAssets();
app.MapProfilePasswordChange();
app.MapBootstrapAdminPasswordChange();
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
