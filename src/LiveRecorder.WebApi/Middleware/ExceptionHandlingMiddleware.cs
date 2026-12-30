using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LiveRecorder.WebApi.Middleware;

public sealed class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The client went away (navigation, cancel button, timeout). This is a normal outcome,
            // not a server fault: never log it as an error and never answer with a 500.
            _logger.LogDebug(
                "Request {Method} {Path} was aborted by the client",
                context.Request.Method,
                context.Request.Path);
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = 499;
            }
        }
        catch (OperationCanceledException ex)
        {
            // Cancelled on purpose (server side cancel of a request-scoped operation).
            _logger.LogInformation(ex, "Request {Method} {Path} was cancelled", context.Request.Method, context.Request.Path);
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status409Conflict;
                await context.Response.WriteAsJsonAsync(new
                {
                    message = "操作已取消。",
                    detail = "Operation was cancelled."
                });
            }
        }
        catch (DatabaseCircuitOpenException)
        {
            // Circuit is open — fast-fail with 503
            _logger.LogDebug(
                "Database circuit breaker is open, returning 503. Failures={Failures}",
                DatabaseCircuitBreaker.ConsecutiveFailures);
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await context.Response.WriteAsJsonAsync(new
                {
                    message = "Database temporarily unavailable",
                    detail = "The database is currently unreachable. Requests will be accepted again once connectivity is restored.",
                    retryAfterSeconds = 30
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception");

            if (context.Response.HasStarted)
            {
                return;
            }

            // Detect database-related exceptions BEFORE InvalidOperationException so
            // EF Core / Npgsql connectivity errors wrapped in InvalidOperationException
            // return 503 instead of 400.
            var statusCode = ex switch
            {
                DatabaseCircuitOpenException => StatusCodes.Status503ServiceUnavailable,
                _ when IsDatabaseException(ex) => StatusCodes.Status503ServiceUnavailable,
                UnauthorizedAccessException => StatusCodes.Status403Forbidden,
                KeyNotFoundException => StatusCodes.Status404NotFound,
                FileNotFoundException => StatusCodes.Status404NotFound,
                DirectoryNotFoundException => StatusCodes.Status404NotFound,
                ArgumentException and not ArgumentNullException => StatusCodes.Status400BadRequest,
                FormatException => StatusCodes.Status400BadRequest,
                System.Text.Json.JsonException => StatusCodes.Status400BadRequest,
                InvalidOperationException => StatusCodes.Status400BadRequest,
                NotSupportedException => StatusCodes.Status400BadRequest,
                _ => StatusCodes.Status500InternalServerError
            };

            context.Response.StatusCode = statusCode;

            await context.Response.WriteAsJsonAsync(new
            {
                message = statusCode switch
                {
                    StatusCodes.Status503ServiceUnavailable => "Database temporarily unavailable",
                    StatusCodes.Status500InternalServerError => "Internal Server Error",
                    _ => ex.Message
                },
                detail = statusCode switch
                {
                    StatusCodes.Status503ServiceUnavailable => "The database is currently unreachable. Please retry later.",
                    StatusCodes.Status500InternalServerError => "An unexpected server error occurred.",
                    _ => null
                }
            });
        }
    }

    /// <summary>
    /// Check if an exception (or any of its inner exceptions) is a database-related error
    /// that should be surfaced as 503 Service Unavailable.
    /// </summary>
    private static bool IsDatabaseException(Exception ex)
    {
        var current = ex;
        while (current is not null)
        {
            if (current is NpgsqlException or DbUpdateException)
            {
                return true;
            }

            if (current is InvalidOperationException ioEx &&
                (ioEx.Message.Contains("database", StringComparison.OrdinalIgnoreCase) ||
                 ioEx.Message.Contains("connection", StringComparison.OrdinalIgnoreCase) ||
                 ioEx.Message.Contains("Npgsql", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (current is TimeoutException && current.Message.Contains("database", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            current = current.InnerException;
        }

        return false;
    }
}
