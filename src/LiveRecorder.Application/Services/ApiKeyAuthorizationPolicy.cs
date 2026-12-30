using LiveRecorder.Domain.Enums;
using Microsoft.AspNetCore.Http;

namespace LiveRecorder.Application.Services;

/// <summary>
/// Evaluates route-level authorization rules and permanent security guardrails for API key requests.
/// </summary>
public static class ApiKeyAuthorizationPolicy
{
    private static readonly string[] AlwaysBlockedExactPaths =
    [
        "/api/auth/change-password",
        "/api/auth/logout",
        "/api/auth/oauth/settings",
        "/api/auth/oauth/test"
    ];

    private static readonly string[] OperateBlockedDestructivePaths =
    [
        "/api/live-rooms/batch/delete",
        "/api/record-tasks/batch/delete",
        "/api/record-tasks/delete",
        "/api/record-tasks/delete-completed",
        "/api/record-tasks/delete-missing-files",
        "/api/record-sessions/delete",
        "/api/record-sessions/delete-conditional",
        "/api/record-sessions/delete-empty"
    ];

    public static bool IsAllowed(
        ApiKeyScope scope,
        string httpMethod,
        PathString path,
        out string denyReason)
    {
        var normalizedValue = (path.Value ?? string.Empty).TrimEnd('/');
        var normalizedPath = new PathString(normalizedValue.Length == 0 ? "/" : normalizedValue);

        // Permanent guardrail: NO API key (even Admin) can manage passwords, logout, SSO, or API keys.
        if (normalizedPath.StartsWithSegments("/api/auth/api-keys", StringComparison.OrdinalIgnoreCase) ||
            AlwaysBlockedExactPaths.Any(blocked => normalizedPath.Equals(blocked, StringComparison.OrdinalIgnoreCase)))
        {
            denyReason = "出于安全限制，API 密钥禁止访问密码、单点登录或密钥管理接口。";
            return false;
        }

        var isReadMethod = HttpMethods.IsGet(httpMethod) || HttpMethods.IsHead(httpMethod);

        if (scope == ApiKeyScope.Read)
        {
            if (!isReadMethod)
            {
                denyReason = "当前 API 密钥为只读权限（Read），禁止执行写入或操作类请求。";
                return false;
            }

            if (normalizedPath.StartsWithSegments("/api/settings", StringComparison.OrdinalIgnoreCase))
            {
                denyReason = "只读 API 密钥禁止读取含敏感凭据的系统设置，请使用管理员权限密钥。";
                return false;
            }

            denyReason = string.Empty;
            return true;
        }

        if (scope == ApiKeyScope.Operate)
        {
            if (normalizedPath.StartsWithSegments("/api/settings", StringComparison.OrdinalIgnoreCase))
            {
                denyReason = "操作权限（Operate）API 密钥禁止访问或修改含敏感凭据的系统设置，请使用管理员权限密钥。";
                return false;
            }

            if (!isReadMethod &&
                (OperateBlockedDestructivePaths.Any(blocked => normalizedPath.Equals(blocked, StringComparison.OrdinalIgnoreCase)) ||
                 normalizedPath.Equals("/api/cleanup-operations", StringComparison.OrdinalIgnoreCase)))
            {
                denyReason = "操作权限（Operate）API 密钥禁止执行高危批量删除或清理任务，请使用管理员权限密钥。";
                return false;
            }

            denyReason = string.Empty;
            return true;
        }

        // Admin scope: all non-guardrail routes allowed.
        denyReason = string.Empty;
        return true;
    }
}
