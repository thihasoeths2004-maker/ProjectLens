using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using ProjectLens.Components.Features.Holiday.Pages;
using ProjectLens.Services;
using Radzen;

internal static class HolidayBrowserPreview
{
    public static async Task RunAsync()
    {
        var project = Path.GetFullPath("ProjectLens");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        { ApplicationName = typeof(HolidayList).Assembly.GetName().Name, ContentRootPath = project, EnvironmentName = "Development" });
        builder.WebHost.UseUrls("http://127.0.0.1:7159").UseStaticWebAssets();
        builder.Configuration["staticWebAssets"] = Path.Combine(AppContext.BaseDirectory, "ProjectLens.staticwebassets.runtime.json");
        builder.Logging.ClearProviders().AddConsole();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddRadzenComponents();
        builder.Services.AddAuthorization(o => o.AddPolicy("AdminOnly", p => p.RequireRole("Administrator")));
        var demoService = new HolidayDemoService();
        if (Environment.GetEnvironmentVariable("HOLIDAY_PREVIEW_PAGING") == "1")
            for (var index = 4; index <= 17; index++)
                demoService.Entries.Add(new(index, new(2026, 11, index), $"Calendar sample {index}", true, "Pagination preview only"));
        builder.Services.AddSingleton<IHolidayConfigurationService>(demoService);
        var app = builder.Build();
        app.UseStaticFiles();
        app.Use(async (context, next) => { context.User = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Role, "Administrator")], "IsolatedPreview")); await next(); });
        app.UseAuthorization(); app.UseAntiforgery();
        app.MapGet("/downloads/holiday-import-template", () => Results.File(HolidayExcel.Template(), HolidayExcel.ContentType, "Holiday_Import_Template.xlsx"));
        app.MapRazorComponents<HolidayPreviewApp>().AddAdditionalAssemblies(typeof(HolidayList).Assembly).AddInteractiveServerRenderMode();
        Console.WriteLine("Isolated Holiday browser preview (test data only): http://127.0.0.1:7159/holidays");
        await app.RunAsync();
    }
}
public sealed class HolidayPreviewApp : ComponentBase
{
    protected override void BuildRenderTree(RenderTreeBuilder b)
    {
        b.OpenElement(0, "html"); b.AddAttribute(1, "lang", "en"); b.OpenElement(2, "head");
        b.AddMarkupContent(3, "<meta charset='utf-8'><meta name='viewport' content='width=device-width, initial-scale=1'><base href='/'><link href='app.css' rel='stylesheet'><link id='radzen-theme-link' href='_content/Radzen.Blazor/css/material-base.css' rel='stylesheet'><link href='https://fonts.googleapis.com/css2?family=Inter:wght@400;500;600;700&family=Material+Icons&display=swap' rel='stylesheet'><style>body{margin:0;padding:24px;background:#f6f8fc;font-family:Inter,Arial,sans-serif}*,*::before,*::after{box-sizing:border-box}@media(max-width:540px){body{padding:12px}}</style>");
        b.OpenComponent<HeadOutlet>(4); b.CloseComponent(); b.CloseElement(); b.OpenElement(5, "body");
        b.OpenComponent<HolidayList>(6); b.AddComponentRenderMode(new InteractiveServerRenderMode()); b.CloseComponent();
        b.AddMarkupContent(7, "<script src='js/projectLens.js'></script><script src='_framework/blazor.web.js'></script><script src='_content/Radzen.Blazor/Radzen.Blazor.js'></script>");
        b.OpenComponent<Radzen.Blazor.RadzenTooltip>(8); b.AddComponentRenderMode(new InteractiveServerRenderMode()); b.CloseComponent();
        b.CloseElement(); b.CloseElement();
    }
}
