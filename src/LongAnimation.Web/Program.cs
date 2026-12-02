using System.Net;
using System.Security.Cryptography;
using System.Text;
using LongAnimation.Core.Studio;
using LongAnimation.Web;

var builder = WebApplication.CreateBuilder(args);
var studioPath = builder.Configuration["studio"] ?? StudioCatalog.FindDefaultRoot(Environment.CurrentDirectory);
var portText = builder.Configuration["port"] ?? "5138";
if (!int.TryParse(portText, out var port) || port is < 1 or > 65535)
{
    throw new ArgumentException("Cổng phải là số từ 1 đến 65535.");
}

builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));
builder.Services.AddSingleton(new StudioCatalog(studioPath));
builder.Services.AddSingleton<JobManager>();
builder.Services.AddHostedService<JobLifetimeService>();
var app = builder.Build();
var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

app.Use(async (context, next) =>
{
    var host = context.Request.Host;
    if (context.Connection.RemoteIpAddress is not { } address || !IPAddress.IsLoopback(address)
        || (host.Host != "127.0.0.1" && !string.Equals(host.Host, "localhost", StringComparison.OrdinalIgnoreCase))
        || host.Port != context.Connection.LocalPort)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'none'";
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers.CacheControl = "no-store";
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        if (context.Request.Headers["Sec-Fetch-Site"] == "cross-site")
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (context.Request.Path != "/api/session")
        {
            var supplied = context.Request.Headers["X-Longanim-Token"].ToString();
            if (context.Request.Path.Value?.EndsWith("/video", StringComparison.Ordinal) == true)
            {
                supplied = context.Request.Query["token"].ToString();
            }

            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(supplied), Encoding.UTF8.GetBytes(token)))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
        }
    }

    try
    {
        await next(context);
    }
    catch (ArgumentException ex)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new { error = ex.Message });
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        app.Logger.LogError(ex, "Lỗi truy cập studio");
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new { error = "Không truy cập được file: " + ex.Message });
    }
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/api/session", () => Results.Ok(new { token }));
app.MapGet("/api/stories", (StudioCatalog catalog) => Results.Ok(new { root = catalog.Root, stories = catalog.List() }));
app.MapGet("/api/prompts", (string story, StudioCatalog catalog) =>
{
    var path = Path.Combine(Path.GetDirectoryName(catalog.ResolveStory(story))!, "prompts.md");
    return File.Exists(path) ? Results.Ok(new { content = File.ReadAllText(path) }) : Results.NotFound(new { error = "Chưa có prompts.md. Hãy tạo prompts trước." });
});
app.MapGet("/api/jobs/current", (JobManager jobs) => Results.Ok(jobs.Current()));
app.MapGet("/api/jobs/{id:guid}", (Guid id, JobManager jobs) =>
    jobs.Find(id) is { } job ? Results.Ok(job) : Results.NotFound(new { error = "Không tìm thấy tác vụ." }));
app.MapPost("/api/jobs", (JobRequest request, JobManager jobs) =>
{
    try
    {
        var job = jobs.Start(request);
        return Results.Accepted($"/api/jobs/{job.Id}", job);
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
});
app.MapPost("/api/jobs/{id:guid}/cancel", (Guid id, JobManager jobs) =>
    jobs.Cancel(id) ? Results.Accepted() : Results.NotFound(new { error = "Tác vụ không còn chạy." }));
app.MapGet("/api/jobs/{id:guid}/video", (Guid id, JobManager jobs) =>
    jobs.Video(id) is { } path && File.Exists(path)
        ? Results.File(path, "video/mp4", enableRangeProcessing: true)
        : Results.NotFound(new { error = "Không tìm thấy video của tác vụ." }));
app.MapPost("/api/shutdown", (HttpContext context, IHostApplicationLifetime lifetime) =>
{
    context.Response.OnCompleted(() =>
    {
        lifetime.StopApplication();
        return Task.CompletedTask;
    });
    return Results.Accepted();
});

app.Run();
