using LiveRecorder.Application.Abstractions.Auth;

namespace LiveRecorder.WebApi.Middleware;

public sealed class ApiTokenAuthenticationMiddleware
{
    private readonly RequestDelegate _next;

    public ApiTokenAuthenticationMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, IAuthService authService)
    {
        if (HttpMethods.IsOptions(context.Request.Method))
        {
            await _next(context);
            return;
        }

        var path = context.Request.Path;
        if (!path.StartsWithSegments("/api") ||
            path.StartsWithSegments("/api/auth/login"))
        {
            await _next(context);
            return;
        }

        var authorization = context.Request.Headers.Authorization.ToString();
        var token = authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? authorization["Bearer ".Length..].Trim()
            : string.Empty;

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

    private static bool IsServerSentEventsRequest(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method) ||
            !context.Request.Path.Equals("/api/record-sessions/stream", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return context.Request.Headers.Accept.ToString()
            .Contains("text/event-stream", StringComparison.OrdinalIgnoreCase);
    }
}
