using LiveRecorder.Application.Abstractions.Auth;
using LiveRecorder.Application.Services;

namespace LiveRecorder.WebApi.Middleware;

public sealed class ApiTokenAuthenticationMiddleware
{
    private static readonly string[] AnonymousApiPaths =
    [
        "/api/auth/login",
        "/api/auth/oauth/provider",
        "/api/auth/oauth/start",
        "/api/auth/oauth/callback",
        "/api/auth/oauth/device/start",
        "/api/auth/oauth/device/poll",
        "/api/openapi/ai.json"
    ];

    private static readonly string[] ServerSentEventsPaths =
    [
        "/api/record-sessions/stream",
        "/api/operations/stream"
    ];

    private readonly RequestDelegate _next;

    public ApiTokenAuthenticationMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, IAuthService authService, IApiKeyService apiKeyService)
    {
        if (HttpMethods.IsOptions(context.Request.Method))
        {
            await _next(context);
            return;
        }

        var path = context.Request.Path;
        if (!path.StartsWithSegments("/api") || IsAnonymousPath(path))
        {
            await _next(context);
            return;
        }

        var authorization = context.Request.Headers.Authorization.ToString();
        var bearerToken = authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? authorization["Bearer ".Length..].Trim()
            : string.Empty;

        var headerApiKey = context.Request.Headers["X-API-Key"].ToString().Trim();
        var isApiKeyAuth = !string.IsNullOrWhiteSpace(headerApiKey) ||
            bearerToken.StartsWith("lr_", StringComparison.Ordinal);

        if (isApiKeyAuth)
        {
            var rawKey = !string.IsNullOrWhiteSpace(headerApiKey) ? headerApiKey : bearerToken;
            var remoteIp = ResolveClientIp(context);
            var apiUser = await apiKeyService.ValidateKeyAsync(rawKey, remoteIp, context.RequestAborted);
            if (apiUser is null || !apiUser.ApiKeyScope.HasValue)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new
                {
                    message = "API 密钥无效、已停用或已过期。"
                });
                return;
            }

            if (!ApiKeyAuthorizationPolicy.IsAllowed(apiUser.ApiKeyScope.Value, context.Request.Method, path, out var denyReason))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new
                {
                    message = denyReason
                });
                return;
            }

            context.Items["CurrentUser"] = apiUser;
            await _next(context);
            return;
        }

        var token = bearerToken;
        if (string.IsNullOrWhiteSpace(token) && IsServerSentEventsRequest(context))
        {
            token = context.Request.Query["access_token"].ToString().Trim();
        }

        var user = await authService.ValidateTokenAsync(token, context.RequestAborted);
        if (user is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new
            {
                message = "Unauthorized"
            });
            return;
        }

        context.Items["CurrentUser"] = user;
        await _next(context);
    }

    private static string? ResolveClientIp(HttpContext context)
    {
        var forwardedFor = context.Request.Headers["X-Forwarded-For"].ToString();
        if (!string.IsNullOrWhiteSpace(forwardedFor))
        {
            var first = forwardedFor.Split(',')[0].Trim();
            if (!string.IsNullOrWhiteSpace(first))
            {
                return first;
            }
        }

        return context.Connection.RemoteIpAddress?.ToString();
    }

    private static bool IsAnonymousPath(PathString path)
    {
        foreach (var anonymousPath in AnonymousApiPaths)
        {
            if (path.Equals(anonymousPath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // GET /api/auth/oauth/{provider}/start
        if (path.StartsWithSegments("/api/auth/oauth", StringComparison.OrdinalIgnoreCase, out var remainder))
        {
            var segments = remainder.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
            if (segments.Length == 2 && string.Equals(segments[1], "start", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // GET /api/media/stream/{ticket} (ticket itself is a short-lived cryptographic bearer)
        if (path.StartsWithSegments("/api/media/stream", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static bool IsServerSentEventsRequest(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            return false;
        }

        var isStreamPath = ServerSentEventsPaths.Any(candidate =>
            context.Request.Path.Equals(candidate, StringComparison.OrdinalIgnoreCase));
        if (!isStreamPath)
        {
            return false;
        }

        return context.Request.Headers.Accept.ToString()
            .Contains("text/event-stream", StringComparison.OrdinalIgnoreCase);
    }
}
