using Microsoft.AspNetCore.Diagnostics;

namespace ProjectLens.Services;

// Render independently of authentication/database services: those may be what failed.
public sealed class RequestExceptionHandler(ILogger<RequestExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        if (context.RequestAborted.IsCancellationRequested) return true;
        if (context.Response.HasStarted) return false;
        logger.LogError(exception, "Request failed at {Path}", context.Request.Path);
        var status = UiFailure.HttpStatus(exception);
        if (context.Request.Path.StartsWithSegments("/api") || context.Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase))
        {
            await Results.Problem(title: "The request could not be completed", detail: "Please try again shortly. Check saved values before repeating a save.", statusCode: status).ExecuteAsync(context);
        }
        else
        {
            context.Response.StatusCode = status;
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.WriteAsync("""
                <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Page unavailable · ProjectLens</title>
                <style>body{margin:0;min-height:100vh;display:grid;place-items:center;background:#eef2f6;color:#213b56;font-family:Segoe UI,Arial,sans-serif}main{max-width:520px;margin:24px;padding:30px;border:1px solid #bdccda;border-radius:20px;background:linear-gradient(150deg,#f6f9fc,#d8e2ed);box-shadow:0 8px 24px #18243612}small{font-weight:700;color:#267a8c}h1{font-size:23px;margin:12px 0}p{font-size:14px;line-height:1.7;color:#526b81}a{display:inline-block;margin-top:12px;padding:10px 15px;border:1px solid #355c7e;border-radius:10px;background:#264b6a;color:white;text-decoration:none}</style></head>
                <body><main><small>PROJECTLENS</small><h1>This page is temporarily unavailable</h1><p>The request could not be completed. Please try again shortly. Check saved values before repeating a save.</p><a href="/">Back to dashboard</a></main></body></html>
                """, cancellationToken);
        }
        return true;
    }
}
