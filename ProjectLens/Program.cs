using CurrieTechnologies.Razor.SweetAlert2;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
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
using ProjectLens.Shared.Services;
using Radzen;
using System.Security.Claims;
using ProjectLens.Services.PasswordRecovery;
using Microsoft.AspNetCore.Components.Authorization;


var builder = WebApplication.CreateBuilder(args);


// Blazor Server
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(options =>
    {
        options.DetailedErrors = true;
    });

// Register MVC controllers so MapControllers() can find required services
builder.Services.AddControllers();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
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
        policy.RequireRole(AuthorizationRoles.Administrator, AuthorizationRoles.ProjectManager));
    options.AddPolicy("AdminOnly", policy => policy.RequireRole(AuthorizationRoles.Administrator));
});
builder.Services.AddCascadingAuthenticationState();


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
            builder.Configuration
                .GetConnectionString("DefaultConnection"),
            sqlOptions =>
            {
                sqlOptions.EnableRetryOnFailure(
                    maxRetryCount: 5,
                    maxRetryDelay: TimeSpan.FromSeconds(10),
                    errorNumbersToAdd: null);
            });

        options.AddInterceptors(
            serviceProvider
                .GetRequiredService<AuditSaveChangesInterceptor>());

        options.EnableDetailedErrors();
    },
    ServiceLifetime.Scoped);

builder.Services.AddScoped(provider =>
{
    var factory = provider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
    return factory.CreateDbContext();
});


// Repositories
builder.Services.AddScoped<IProjectRepository, ProjectRepository>();

builder.Services.AddScoped<IMemberAssignedProjectRepository,
    MemberAssignedProjectRepository>();

builder.Services.AddScoped<IPhaseMasterRepository,
    PhaseMasterRepository>();

builder.Services.AddScoped<IProjectPhaseRepository,
    ProjectPhaseRepository>();

builder.Services.AddScoped<IProjectPhaseCustomFieldRepository,
    ProjectPhaseCustomFieldRepository>();

builder.Services.AddScoped<IProjectPhaseCustomFieldService,
    ProjectPhaseCustomFieldService>();

builder.Services.AddScoped<IProjectPhaseService, ProjectPhaseService>();

builder.Services.AddScoped<ITaskDetailsRepository, TaskDetailsRepository>();
builder.Services.AddScoped<ITaskDetailsService, TaskDetailsService>();
builder.Services.AddScoped<IWBSRepository, WBSRepository>();
builder.Services.AddScoped<IWBSService, WBSService>();

builder.Services.AddScoped<IStaffRegistrationRepository, StaffRegistrationRepository>();
builder.Services.AddScoped<IStaffDirectoryRepository, StaffDirectoryRepository>();
builder.Services.AddScoped<StaffRegistrationValidator>();
builder.Services.AddScoped<IStaffRegistrationService, StaffRegistrationService>();
builder.Services.AddScoped<IStaffDirectoryService, StaffDirectoryService>();
builder.Services.AddOptions<StaffPhotoStorageOptions>()
    .Bind(builder.Configuration.GetSection(StaffPhotoStorageOptions.SectionName))
    .Validate(options => StaffPhotoStorageOptions.IsValidFormat(options.FileNameFormat),
        "StaffPhotos:FileNameFormat must include {staffId} and {uniqueId} once, with optional {timestamp} and safe filename characters.")
    .ValidateOnStart();
builder.Services.AddScoped<IStaffPhotoStorage, StaffPhotoStorage>();
builder.Services.AddScoped<ITaskPhaseEntryRepository, TaskPhaseEntryRepository>();
builder.Services.AddScoped<ITaskPhaseEntryService, TaskPhaseEntryService>();
builder.Services.AddScoped<ISystemSettingRepository, SystemSettingRepository>();
builder.Services.AddScoped<
    IWorkingCalendarRepository,
    WorkingCalendarRepository>();

builder.Services.AddScoped<
    IWorkingCalendarService,
    WorkingCalendarService>();

builder.Services.AddScoped<ISystemSettingService, SystemSettingService>();
builder.Services.AddScoped<IHolidayRepository, WorkingCalendarRepository>();
builder.Services.AddScoped<IHolidayConfigurationService, HolidayConfigurationService>();
builder.Services.AddScoped<StaffAuthenticationService>();
builder.Services.AddScoped<StaffAuthenticationVersion>();
builder.Services.AddScoped<StaffCookieAuthenticationEvents>();
builder.Services.AddScoped<AuthenticationStateProvider, StaffRevalidatingAuthenticationStateProvider>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddGmailEmailDelivery(builder.Configuration, builder.Environment);
builder.Services.AddProfilePasswordSecurity();
builder.Services.AddPasswordRecovery(builder.Configuration, builder.Environment);
builder.Services.AddScoped<IStaffProfileService, StaffProfileService>();
builder.Services.AddScoped<IStaffProfileProjectsRepository, StaffProfileProjectsRepository>();
builder.Services.AddScoped<IStaffProfileProjectsService, StaffProfileProjectsService>();
builder.Services.AddScoped<IStaffProfileWorkRepository, StaffProfileWorkRepository>();
builder.Services.AddScoped<IStaffProfileWorkSummaryService, StaffProfileWorkSummaryService>();
builder.Services.AddScoped<IStaffProfilePhotoRepository, StaffProfilePhotoRepository>();
builder.Services.AddScoped<IStaffProfilePhotoService, StaffProfilePhotoService>();
builder.Services.AddScoped<StaffProfilePhotoChanges>();




// Services
builder.Services.AddScoped<IProjectService,
    ProjectService>();

builder.Services.AddScoped<IUserService,
    UserService>();

builder.Services.AddScoped<IPhaseMasterService,
    PhaseMasterService>();

builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();

builder.Services.AddHttpContextAccessor();

builder.Services.AddScoped<AuditSaveChangesInterceptor>();

builder.Services.AddScoped<IAuditLogRepository, AuditLogRepository>();

builder.Services.AddScoped<IAuditLogService, AuditLogService>();

builder.Services.AddSweetAlert2();

var app = builder.Build();

app.MapGet("/downloads/holiday-import-template", () => Results.File(
    HolidayExcel.Template(), HolidayExcel.ContentType, "Holiday_Import_Template.xlsx"))
    .RequireAuthorization("AdminOnly");

using (var scope = app.Services.CreateScope())
{
    await StaffDataInitializer.InitializeAsync(
        scope.ServiceProvider
            .GetRequiredService<IDbContextFactory<ApplicationDbContext>>());
}

app.MapGet("/downloads/staff-import-template", async (
    IDbContextFactory<ApplicationDbContext> dbContextFactory,
    CancellationToken cancellationToken) =>
{
    const string resourceName = "ProjectLens.Shared.Template.Staff_Import_Template.xlsx";
    var assembly = typeof(ProjectLens.Application.Models.StaffImportResult).Assembly;
    using var stream = assembly.GetManifestResourceStream(resourceName);
    if (stream is null) return Results.NotFound();

    await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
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

    var template = StaffImportTemplateBuilder.Build(stream, positions, departments, teams);
    return Results.File(
        template,
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "Staff_Import_Template.xlsx");
});



if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}


app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// Uploaded staff photos are created at runtime and are not in the static asset manifest.
app.UseStaticFiles();

app.UseAntiforgery();

app.MapPost("/auth/login", async (HttpContext context, StaffAuthenticationService authentication,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery) =>
{
    await antiforgery.ValidateRequestAsync(context);
    var form = await context.Request.ReadFormAsync(context.RequestAborted);
    var staffId = form["staffId"].ToString();
    var password = form["password"].ToString();
    var returnUrl = form["returnUrl"].ToString();
    var staff = await authentication.AuthenticateAsync(staffId, password, context.RequestAborted);
    if (staff is null)
        return Results.LocalRedirect($"/login?error=1&returnUrl={Uri.EscapeDataString(SafeReturnUrl(returnUrl))}");

    var claims = new List<Claim>
    {
        new(ClaimTypes.NameIdentifier, staff.Id.ToString()),
        new(ClaimTypes.Name, staff.Name),
        new(ClaimTypes.Role, staff.Role),
        new("staff_id", staff.StaffId),
        new(StaffAuthenticationVersion.ClaimName, staff.AuthenticationVersion.ToString(System.Globalization.CultureInfo.InvariantCulture))
    };
    if (staff.TeamId is int teamId) claims.Add(new Claim("team_id", teamId.ToString()));

    var principal = new ClaimsPrincipal(new ClaimsIdentity(
        claims, CookieAuthenticationDefaults.AuthenticationScheme));
    await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
    return Results.LocalRedirect(SafeReturnUrl(returnUrl));
}).AllowAnonymous();

app.MapPost("/auth/logout", async (HttpContext context,
    Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery) =>
{
    await antiforgery.ValidateRequestAsync(context);
    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.LocalRedirect("/login");
}).RequireAuthorization();

app.MapStaticAssets();
app.MapProfilePasswordChange();
app.MapPasswordRecovery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();


app.Run();

static string SafeReturnUrl(string? returnUrl) =>
    !string.IsNullOrWhiteSpace(returnUrl) && Uri.IsWellFormedUriString(returnUrl, UriKind.Relative) &&
    returnUrl.StartsWith('/') && !returnUrl.StartsWith("//")
        ? returnUrl
        : "/";
