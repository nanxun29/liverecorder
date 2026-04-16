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
}
