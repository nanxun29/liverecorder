namespace LiveRecorder.Domain.Enums;

/// <summary>
/// API 密钥的权限范围。
/// </summary>
public enum ApiKeyScope
{
    /// <summary>只读权限：仅允许 GET/HEAD 查询，禁止导出敏感设置。</summary>
    Read = 1,

    /// <summary>操作权限：允许查询、管理直播间/录制/转码/上传/恢复，禁止修改系统设置与高危批量删除。</summary>
    Operate = 2,

    /// <summary>管理员权限：允许全部业务与系统设置接口，但永久禁止修改密码、SSO 与 API 密钥。</summary>
    Admin = 3
}
