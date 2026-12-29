using LiveRecorder.Application.Abstractions.Auth;
using LiveRecorder.Application.Models.Auth;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/auth/api-keys")]
public sealed class ApiKeysController : ControllerBase
{
    private readonly IApiKeyService _apiKeyService;

    public ApiKeysController(IApiKeyService apiKeyService)
    {
        _apiKeyService = apiKeyService;
    }

    /// <summary>获取当前账号的 API 密钥列表（仅展示前缀，不包含完整明文）。</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ApiKeyDto>>> List(CancellationToken cancellationToken)
    {
        var currentUser = CurrentUser();
        return Ok(await _apiKeyService.ListAsync(currentUser.UserId, cancellationToken));
    }

    /// <summary>创建新的 API 密钥。完整明文密钥仅在此响应中返回一次。</summary>
    [HttpPost]
    public async Task<ActionResult<CreateApiKeyResponse>> Create(
        [FromBody] CreateApiKeyRequest request,
        CancellationToken cancellationToken)
    {
        var currentUser = CurrentUser();
        return Ok(await _apiKeyService.CreateAsync(currentUser.UserId, request, cancellationToken));
    }

    /// <summary>更新 API 密钥名称、权限范围或启用状态。</summary>
    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<ApiKeyDto>> Update(
        Guid id,
        [FromBody] UpdateApiKeyRequest request,
        CancellationToken cancellationToken)
    {
        var currentUser = CurrentUser();
        return Ok(await _apiKeyService.UpdateAsync(currentUser.UserId, id, request, cancellationToken));
    }

    /// <summary>吊销并删除指定的 API 密钥，吊销后立即失效。</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken cancellationToken)
    {
        var currentUser = CurrentUser();
        await _apiKeyService.RevokeAsync(currentUser.UserId, id, cancellationToken);
        return NoContent();
    }

    private AuthenticatedUser CurrentUser() =>
        HttpContext.Items["CurrentUser"] as AuthenticatedUser
        ?? throw new InvalidOperationException("未登录。");
}
