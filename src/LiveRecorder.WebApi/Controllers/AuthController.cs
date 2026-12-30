using LiveRecorder.Application.Abstractions.Auth;
using LiveRecorder.Application.Models.Auth;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    /// <summary>Placeholder returned instead of the stored client secret.</summary>
    private const string SecretPlaceholder = "********";

    private readonly IAuthService _authService;
    private readonly IOAuthService _oauthService;

    public AuthController(IAuthService authService, IOAuthService oauthService)
    {
        _authService = authService;
        _oauthService = oauthService;
    }

    [HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        var oauth = await _oauthService.GetSettingsAsync(cancellationToken);
        if (oauth.Enabled && !oauth.AllowLocalPasswordLogin)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "当前已关闭本地密码登录，请使用单点登录。" });
        }

        var result = await _authService.LoginAsync(request, cancellationToken);
        return Ok(result);
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var authorization = Request.Headers.Authorization.ToString();
        var token = authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? authorization["Bearer ".Length..].Trim()
            : string.Empty;

        await _authService.LogoutAsync(token, cancellationToken);
        return NoContent();
    }

    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var currentUser = CurrentUser();
        await _authService.ChangePasswordAsync(currentUser.UserId, request, cancellationToken);
        return NoContent();
    }

    /// <summary>Returns the authenticated profile (used by the SSO callback to hydrate the session).</summary>
    [HttpGet("me")]
    public ActionResult<AuthenticatedUser> Me() => Ok(CurrentUser());

    // ── SSO / OIDC ───────────────────────────────────────────────────────────

    /// <summary>Public provider information for the login page (no secrets).</summary>
    [HttpGet("oauth/provider")]
    public async Task<ActionResult<OAuthProviderInfoDto>> GetProvider(CancellationToken cancellationToken) =>
        Ok(await _oauthService.GetProviderInfoAsync(cancellationToken));

    /// <summary>Starts the authorization code flow and redirects to the identity provider.</summary>
    [HttpGet("oauth/start")]
    public async Task<IActionResult> Start(
        [FromQuery] string? returnUrl,
        [FromQuery] bool rememberMe = false,
        [FromQuery] string? flow = null,
        [FromQuery] string? userCode = null,
        CancellationToken cancellationToken = default)
    {
        var request = new BeginOAuthRequest
        {
            ReturnUrl = returnUrl,
            RememberMe = rememberMe,
            Flow = flow,
            UserCode = userCode
        };

        var redirectUri = await BuildRedirectUriAsync(cancellationToken);
        var result = await _oauthService.BeginAuthorizationAsync(request, redirectUri, cancellationToken);
        return Redirect(result.RedirectUrl);
    }

    /// <summary>Authorization code callback. Redirects back to the SPA with the session in the fragment.</summary>
    [HttpGet("oauth/callback")]
    public async Task<IActionResult> Callback(
        [FromQuery] string? code,
        [FromQuery] string? state,
        [FromQuery] string? error,
        CancellationToken cancellationToken = default)
    {
        var baseUrl = await ResolveExternalBaseUrlAsync(cancellationToken);
        try
        {
            var result = await _oauthService.HandleCallbackAsync(
                code ?? string.Empty,
                state ?? string.Empty,
                error,
                $"{baseUrl}/api/auth/oauth/callback",
                cancellationToken);

            if (result.DeviceAuthorized)
            {
                return Content(BuildDeviceAuthorizedHtml(result.DeviceUserCode), "text/html; charset=utf-8");
            }

            var fragment = new List<string>
            {
                $"token={Uri.EscapeDataString(result.Session.Token)}",
                $"expiresAt={Uri.EscapeDataString(result.Session.ExpiresAt.ToString("O"))}"
            };
            if (result.RememberMe)
            {
                fragment.Add("rememberMe=1");
            }

            if (!string.IsNullOrWhiteSpace(result.ReturnUrl))
            {
                fragment.Add($"returnUrl={Uri.EscapeDataString(result.ReturnUrl)}");
            }

            return Redirect($"{baseUrl}/auth/callback#{string.Join('&', fragment)}");
        }
        catch (Exception ex) when (ex is InvalidOperationException)
        {
            return Redirect($"{baseUrl}/auth/callback#error={Uri.EscapeDataString(ex.Message)}");
        }
    }

    /// <summary>Device flow (RFC 8628) start — used by the mobile app.</summary>
    [HttpPost("oauth/device/start")]
    public async Task<ActionResult<OAuthDeviceStartResultDto>> DeviceStart(CancellationToken cancellationToken) =>
        Ok(await _oauthService.BeginDeviceAuthorizationAsync(await ResolveExternalBaseUrlAsync(cancellationToken), cancellationToken));

    [HttpPost("oauth/device/poll")]
    public async Task<ActionResult<OAuthDevicePollResultDto>> DevicePoll(
        [FromBody] OAuthDevicePollRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _oauthService.PollDeviceAuthorizationAsync(request.UserCode, cancellationToken));

    /// <summary>Authenticated: current SSO configuration (client secret masked).</summary>
    [HttpGet("oauth/settings")]
    public async Task<ActionResult<OAuthSettingsDto>> GetSettings(CancellationToken cancellationToken)
    {
        EnsureAuthenticated();
        var settings = await _oauthService.GetSettingsAsync(cancellationToken);
        return Ok(Mask(settings));
    }

    /// <summary>Authenticated: saves the SSO configuration. A masked secret keeps the stored one.</summary>
    [HttpPut("oauth/settings")]
    public async Task<ActionResult<OAuthSettingsDto>> UpdateSettings(
        [FromBody] OAuthSettingsDto request,
        CancellationToken cancellationToken)
    {
        EnsureAuthenticated();
        if (request is null)
        {
            return BadRequest("设置内容不能为空。");
        }

        if (string.Equals(request.ClientSecret, SecretPlaceholder, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(request.ClientSecret))
        {
            var existing = await _oauthService.GetSettingsAsync(cancellationToken);
            request.ClientSecret = existing.ClientSecret;
        }

        var saved = await _oauthService.UpdateSettingsAsync(request, cancellationToken);
        return Ok(Mask(saved));
    }

    /// <summary>Authenticated: validates the (draft) SSO configuration against the provider.</summary>
    [HttpPost("oauth/test")]
    public async Task<ActionResult<OAuthTestResultDto>> Test(
        [FromBody] OAuthTestRequest? request,
        CancellationToken cancellationToken)
    {
        EnsureAuthenticated();
        var draft = request?.Settings;
        if (draft is not null &&
            (string.Equals(draft.ClientSecret, SecretPlaceholder, StringComparison.Ordinal) ||
             string.IsNullOrWhiteSpace(draft.ClientSecret)))
        {
            var existing = await _oauthService.GetSettingsAsync(cancellationToken);
            draft.ClientSecret = existing.ClientSecret;
        }

        var redirectUri = await BuildRedirectUriAsync(cancellationToken);
        return Ok(await _oauthService.TestConnectionAsync(draft, redirectUri, cancellationToken));
    }

    private static OAuthSettingsDto Mask(OAuthSettingsDto settings)
    {
        var clone = settings.Clone();
        clone.ClientSecret = string.IsNullOrWhiteSpace(settings.ClientSecret) ? string.Empty : SecretPlaceholder;
        return clone;
    }

    private AuthenticatedUser CurrentUser() =>
        HttpContext.Items["CurrentUser"] as AuthenticatedUser
        ?? throw new InvalidOperationException("未登录。");

    private void EnsureAuthenticated() => _ = CurrentUser();

    /// <summary>Redirect uri registered at the identity provider (this API origin).</summary>
    private async Task<string> BuildRedirectUriAsync(CancellationToken cancellationToken) =>
        $"{await ResolveExternalBaseUrlAsync(cancellationToken)}/api/auth/oauth/callback";

    private async Task<string> ResolveExternalBaseUrlAsync(CancellationToken cancellationToken)
    {
        var settings = await _oauthService.GetSettingsAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(settings.ExternalBaseUrl) &&
            Uri.TryCreate(settings.ExternalBaseUrl.Trim(), UriKind.Absolute, out var configuredUri) &&
            (configuredUri.Scheme == Uri.UriSchemeHttp || configuredUri.Scheme == Uri.UriSchemeHttps))
        {
            return configuredUri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
        }

        var forwardedProto = Request.Headers["X-Forwarded-Proto"].ToString();
        var forwardedHost = Request.Headers["X-Forwarded-Host"].ToString();
        var rawScheme = string.IsNullOrWhiteSpace(forwardedProto) ? Request.Scheme : forwardedProto.Split(',')[0].Trim();
        var scheme = string.Equals(rawScheme, "https", StringComparison.OrdinalIgnoreCase)
            ? "https"
            : "http";
        var rawHost = !string.IsNullOrWhiteSpace(forwardedHost)
            ? forwardedHost.Split(',')[0].Trim()
            : Request.Host.Value;

        if (!string.IsNullOrWhiteSpace(rawHost) &&
            !rawHost.Contains('/') &&
            !rawHost.Contains('\\') &&
            !rawHost.Contains('@') &&
            Uri.TryCreate($"{scheme}://{rawHost}", UriKind.Absolute, out var derivedUri) &&
            derivedUri.AbsolutePath == "/")
        {
            return derivedUri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
        }

        var fallbackScheme = string.Equals(Request.Scheme, "https", StringComparison.OrdinalIgnoreCase) ? "https" : "http";
        return $"{fallbackScheme}://{Request.Host.Value}".TrimEnd('/');
    }

    private static string BuildDeviceAuthorizedHtml(string? userCode)
    {
        const string style =
            "body{font-family:system-ui,-apple-system,'Segoe UI',sans-serif;display:grid;place-items:center;" +
            "min-height:100vh;margin:0;background:#f6f7fb;color:#1f2937}" +
            ".card{background:#fff;padding:32px 40px;border-radius:16px;text-align:center;box-shadow:0 10px 30px rgba(15,23,42,.08)}" +
            ".code{font-size:22px;font-weight:700;letter-spacing:.12em;margin:12px 0}";

        return "<!DOCTYPE html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\" />" +
               "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />" +
               "<title>授权成功</title><style>" + style + "</style></head><body><div class=\"card\">" +
               "<h1>授权成功</h1><p>请返回 Live Recorder App 继续登录。</p>" +
               "<p class=\"code\">" + System.Net.WebUtility.HtmlEncode(userCode ?? string.Empty) + "</p>" +
               "</div></body></html>";
    }
}
