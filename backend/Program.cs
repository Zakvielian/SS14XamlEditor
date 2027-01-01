using SS14XamlEditor.Backend.Services;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.UseUrls("http://localhost:5050");
builder.Services.AddControllers();
builder.Services.AddSingleton<WorkspaceService>();
builder.Services.AddSingleton<AppLogService>();
builder.Services.AddSingleton<ControlCatalogService>();
builder.Services.AddSingleton<AssetAndStyleService>();
builder.Services.AddSingleton<CodeBehindGeneratorService>();

var app = builder.Build();

app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
        // Клиент закрыл или перезагрузил запрос — не ошибка сервера
    }
    catch (Exception ex)
    {
        var logs = context.RequestServices.GetRequiredService<AppLogService>();
        logs.Error("Server", $"Необработанная ошибка на {context.Request.Path}: {ex.Message}", ex.ToString());
        if (!context.Response.HasStarted)
        {
            context.Response.StatusCode = 500;
            await context.Response.WriteAsJsonAsync(new { error = ex.Message });
        }
    }
});

app.MapGet("/api/health", () => Results.Ok(new { ok = true }));
app.MapControllers();
app.Run();