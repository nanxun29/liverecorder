using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Models.Auth;

public sealed class ApiKeyDto
{
    public Guid Id { get; init; }

    public required string Name { get; init; }

    public required string KeyPrefix { get; init; }

    public required ApiKeyScope Scope { get; init; }

    public bool IsEnabled { get; init; }

    public DateTimeOffset? ExpiresAt { get; init; }

    public DateTimeOffset? LastUsedAt { get; init; }

    public string? LastUsedIp { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

public sealed class CreateApiKeyRequest
{
    /// <summary>密钥名称（如 "ChatGPT 助手"、"Dify 工作流"）。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>权限范围：1=只读（Read），2=操作（Operate），3=管理员（Admin）。</summary>
    public ApiKeyScope Scope { get; set; } = ApiKeyScope.Operate;

    /// <summary>有效天数（可选；留空或 ≤ 0 表示永不过期）。</summary>
    public int? ExpiresInDays { get; set; }
}

public sealed class CreateApiKeyResponse
{
    public required ApiKeyDto ApiKey { get; init; }

    /// <summary>完整明文密钥，仅在创建成功时返回一次，请妥善保存。</summary>
    public required string PlaintextKey { get; init; }
}

public sealed class UpdateApiKeyRequest
{
    public string? Name { get; set; }

    public ApiKeyScope? Scope { get; set; }

    public bool? IsEnabled { get; set; }
}
