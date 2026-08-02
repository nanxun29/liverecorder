using System.Net;
using System.Text.Json;
using PostgresService.WebApi;

var builder = WebApplication.CreateBuilder(args);
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});
builder.Services.AddSingleton<SecretStore>();
builder.Services.AddSingleton<AdminSessionStore>();
builder.Services.AddSingleton<PostgresAdminService>();

var app = builder.Build();
var secretStore = app.Services.GetRequiredService<SecretStore>();
var sessionStore = app.Services.GetRequiredService<AdminSessionStore>();
var postgres = app.Services.GetRequiredService<PostgresAdminService>();

secretStore.EnsureInitialized();
await postgres.InitializeAsync(CancellationToken.None);

app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (Exception exception)
    {
        app.Logger.LogError(exception, "PostgreSQL 管理请求失败：{Method} {Path}", context.Request.Method, context.Request.Path);
        if (context.Response.HasStarted)
        {
            throw;
        }

        var status = exception switch
        {
            ArgumentException => StatusCodes.Status400BadRequest,
            FileNotFoundException or KeyNotFoundException => StatusCodes.Status404NotFound,
            UnauthorizedAccessException => StatusCodes.Status401Unauthorized,
            InvalidOperationException => StatusCodes.Status409Conflict,
            OperationCanceledException when context.RequestAborted.IsCancellationRequested => 499,
            _ => StatusCodes.Status500InternalServerError
        };
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(new
        {
            error = status == 500 ? "数据库管理服务发生内部错误。" : exception.Message
        });
    }
});

app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    if (path.StartsWithSegments("/api/v1") && path != "/api/v1/auth/login")
    {
        context.Request.Cookies.TryGetValue("pg_admin_session", out var token);
        if (!sessionStore.Validate(token))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { error = "管理会话无效或已过期。" });
            return;
        }

        if (!HttpMethods.IsGet(context.Request.Method) &&
            context.Request.Headers.TryGetValue("Origin", out var origin) &&
            Uri.TryCreate(origin.ToString(), UriKind.Absolute, out var originUri) &&
            !string.Equals(originUri.Authority, context.Request.Host.Value, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { error = "跨来源管理请求已被拒绝。" });
            return;
        }
    }
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", timestamp = DateTimeOffset.UtcNow }));
app.MapGet("/health/ready", async (CancellationToken cancellationToken) =>
{
    await postgres.GetOverviewAsync(cancellationToken);
    return Results.Ok(new { status = "ready", timestamp = DateTimeOffset.UtcNow });
});

app.MapPost("/internal/v1/enroll", async (
    HttpContext context,
    EnrollRequest request,
    CancellationToken cancellationToken) =>
{
    if (context.Connection.RemoteIpAddress is null || !IPAddress.IsLoopback(context.Connection.RemoteIpAddress))
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    var authorization = context.Request.Headers.Authorization.ToString();
    const string prefix = "Bearer ";
    if (!authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
        !secretStore.VerifyEnrollmentToken(authorization[prefix.Length..]))
    {
        return Results.Unauthorized();
    }

    var credential = await postgres.EnrollAsync(request, cancellationToken);
    return Results.Ok(credential);
});

app.MapPost("/api/v1/auth/login", (HttpContext context, LoginRequest request) =>
{
    if (!string.Equals(request.Username, "admin", StringComparison.OrdinalIgnoreCase) ||
        !secretStore.VerifyAdminPassword(request.Password))
    {
        return Results.Json(new { error = "用户名或密码错误。" }, statusCode: StatusCodes.Status401Unauthorized);
    }

    var token = sessionStore.Create();
    context.Response.Cookies.Append("pg_admin_session", token, new CookieOptions
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = context.Request.IsHttps,
        MaxAge = TimeSpan.FromHours(12),
        Path = "/"
    });
    return Results.Ok(new { username = "admin" });
});

app.MapPost("/api/v1/auth/logout", (HttpContext context) =>
{
    context.Request.Cookies.TryGetValue("pg_admin_session", out var token);
    sessionStore.Revoke(token);
    context.Response.Cookies.Delete("pg_admin_session", new CookieOptions { Path = "/" });
    return Results.NoContent();
});

app.MapGet("/api/v1/overview", postgres.GetOverviewAsync);
app.MapGet("/api/v1/clients", postgres.ListClientsAsync);
app.MapPost("/api/v1/clients/{appId}/rotate", async (string appId, CancellationToken cancellationToken) =>
    Results.Ok(new { password = await postgres.RotateClientPasswordAsync(appId, cancellationToken) }));
app.MapPost("/api/v1/clients/{appId}/revoke", async (string appId, CancellationToken cancellationToken) =>
{
    await postgres.RevokeClientAsync(appId, cancellationToken);
    return Results.NoContent();
});
app.MapPost("/api/v1/enrollment-token/rotate", () =>
    Results.Ok(new { token = secretStore.RotateEnrollmentToken() }));

app.MapGet("/api/v1/databases", postgres.ListDatabasesAsync);
app.MapPost("/api/v1/databases", async (CreateDatabaseRequest request, CancellationToken cancellationToken) =>
{
    await postgres.CreateDatabaseAsync(request, cancellationToken);
    return Results.NoContent();
});
app.MapDelete("/api/v1/databases/{name}", async (
    string name, string confirmation, CancellationToken cancellationToken) =>
{
    await postgres.DropDatabaseAsync(name, confirmation, cancellationToken);
    return Results.NoContent();
});

app.MapGet("/api/v1/roles", postgres.ListRolesAsync);
app.MapPost("/api/v1/roles", async (CreateRoleRequest request, CancellationToken cancellationToken) =>
{
    await postgres.CreateRoleAsync(request, cancellationToken);
    return Results.NoContent();
});
app.MapDelete("/api/v1/roles/{name}", async (
    string name, string confirmation, CancellationToken cancellationToken) =>
{
    await postgres.DropRoleAsync(name, confirmation, cancellationToken);
    return Results.NoContent();
});

app.MapGet("/api/v1/sessions", postgres.ListSessionsAsync);
app.MapPost("/api/v1/sessions/{processId:int}/terminate", async (
    int processId, CancellationToken cancellationToken) =>
{
    await postgres.TerminateSessionAsync(processId, cancellationToken);
    return Results.NoContent();
});
app.MapPost("/api/v1/query", postgres.ExecuteReadOnlyQueryAsync);

app.MapGet("/api/v1/backups", postgres.ListBackupsAsync);
app.MapPost("/api/v1/backups", async (BackupRequest request, CancellationToken cancellationToken) =>
    Results.Ok(await postgres.CreateBackupAsync(request.Database, cancellationToken)));
app.MapPost("/api/v1/backups/restore", async (RestoreRequest request, CancellationToken cancellationToken) =>
{
    await postgres.RestoreBackupAsync(request, cancellationToken);
    return Results.NoContent();
});

app.MapFallbackToFile("index.html");
app.Run();

public partial class Program;
