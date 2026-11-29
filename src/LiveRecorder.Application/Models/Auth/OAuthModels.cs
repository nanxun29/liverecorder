using System.Text.Json.Serialization;

namespace LiveRecorder.Application.Models.Auth;

/// <summary>
/// OAuth2 / OIDC single sign-on configuration. Stored as one JSON app setting
/// (<c>auth.oauth.config</c>) so the (already very large) general settings payload stays untouched.
/// </summary>
public sealed class OAuthSettingsDto
{
    public bool Enabled { get; set; }

    /// <summary>Label shown on the login button, e.g. "Keycloak" or "企业 SSO".</summary>
    public string DisplayName { get; set; } = "单点登录";

    /// <summary>OIDC issuer / authority used for discovery (<c>{authority}/.well-known/openid-configuration</c>).</summary>
    public string Authority { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;

    /// <summary>Never echoed back to clients: the API returns a placeholder instead.</summary>
    public string ClientSecret { get; set; } = string.Empty;

    public string Scopes { get; set; } = "openid profile email";

    // Manual endpoint overrides for non OIDC compliant providers.
    public string AuthorizeUrl { get; set; } = string.Empty;

    public string TokenUrl { get; set; } = string.Empty;

    public string UserInfoUrl { get; set; } = string.Empty;

    public string EndSessionUrl { get; set; } = string.Empty;

    /// <summary>Public base url used to build the redirect uri when behind a reverse proxy.</summary>
    public string ExternalBaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Claim paths (dot notation, e.g. <c>groups</c>, <c>roles</c>, <c>realm_access.roles</c>) that carry
    /// the user's group membership.
    /// </summary>
    public string GroupsClaim { get; set; } = "groups,roles,realm_access.roles";

    /// <summary>
    /// Group names allowed to sign in. Mandatory while SSO is enabled: when empty nobody can log in
    /// (fail closed) instead of accidentally allowing everyone.
    /// </summary>
    public List<string> AllowedGroups { get; set; } = [];

    public string SubjectClaim { get; set; } = "sub";

    public string UsernameClaim { get; set; } = "preferred_username";

    public string DisplayNameClaim { get; set; } = "name";

    public string EmailClaim { get; set; } = "email";

    /// <summary>Create a local account on first successful sign in.</summary>
    public bool AutoProvisionUsers { get; set; } = true;

    /// <summary>Keep username/password login available next to SSO.</summary>
    public bool AllowLocalPasswordLogin { get; set; } = true;

    public bool DeviceFlowEnabled { get; set; } = true;

    /// <summary>Skip the login page and go straight to the identity provider.</summary>
    public bool AutoRedirect { get; set; } = false;

    public int ClockSkewSeconds { get; set; } = 300;

    public OAuthSettingsDto Clone() => new()
    {
        Enabled = Enabled,
        DisplayName = DisplayName,
        Authority = Authority,
        ClientId = ClientId,
        ClientSecret = ClientSecret,
        Scopes = Scopes,
        AuthorizeUrl = AuthorizeUrl,
        TokenUrl = TokenUrl,
        UserInfoUrl = UserInfoUrl,
        EndSessionUrl = EndSessionUrl,
        ExternalBaseUrl = ExternalBaseUrl,
        GroupsClaim = GroupsClaim,
        AllowedGroups = [.. AllowedGroups],
        SubjectClaim = SubjectClaim,
        UsernameClaim = UsernameClaim,
        DisplayNameClaim = DisplayNameClaim,
        EmailClaim = EmailClaim,
        AutoProvisionUsers = AutoProvisionUsers,
        AllowLocalPasswordLogin = AllowLocalPasswordLogin,
        DeviceFlowEnabled = DeviceFlowEnabled,
        AutoRedirect = AutoRedirect,
        ClockSkewSeconds = ClockSkewSeconds
    };
}

/// <summary>What the login page is allowed to know about SSO.</summary>
public sealed class OAuthProviderInfoDto
{
    public bool Enabled { get; init; }

    public string DisplayName { get; init; } = "单点登录";

    /// <summary>True when the configuration is incomplete (e.g. no allowed groups).</summary>
    public bool Misconfigured { get; init; }

    public string? MisconfiguredReason { get; init; }

    public bool AllowLocalPasswordLogin { get; init; } = true;

    public bool DeviceFlowEnabled { get; init; }

    public bool AutoRedirect { get; init; }
}

public sealed class BeginOAuthRequest
{
    /// <summary>Frontend route to return to after a successful login.</summary>
    public string? ReturnUrl { get; set; }

    public bool RememberMe { get; set; }

    /// <summary>"web" (browser redirect) or "device" (mobile device flow).</summary>
    public string? Flow { get; set; }

    /// <summary>Local device code to attach the session to when <see cref="Flow"/> is "device".</summary>
    public string? UserCode { get; set; }
}

public sealed class OAuthStartResultDto
{
    public required string RedirectUrl { get; init; }
}

/// <summary>Result of a completed authorization: the same contract as a password login.</summary>
public sealed class OAuthCallbackResultDto
{
    public required LoginResponse Session { get; init; }

    public string? ReturnUrl { get; init; }

    public bool RememberMe { get; init; }

    /// <summary>True when this callback authorized a pending mobile device flow.</summary>
    public bool DeviceAuthorized { get; init; }

    public string? DeviceUserCode { get; init; }
}

public sealed class OAuthDeviceStartResultDto
{
    public required string UserCode { get; init; }

    public required string VerificationUri { get; init; }

    public int IntervalSeconds { get; init; } = 5;

    public DateTimeOffset ExpiresAt { get; init; }

    /// <summary>True when the provider implements RFC 8628 and drives the polling itself.</summary>
    public bool ProviderDriven { get; init; }
}

public sealed class OAuthDevicePollRequest
{
    public string UserCode { get; set; } = string.Empty;
}

public sealed class OAuthDevicePollResultDto
{
    /// <summary>pending | slowDown | denied | expired | succeeded</summary>
    public required string Status { get; init; }

    public string? Message { get; init; }

    public LoginResponse? Session { get; init; }
}

public sealed class OAuthTestRequest
{
    public OAuthSettingsDto? Settings { get; set; }
}

public sealed class OAuthTestResultDto
{
    public bool Success { get; init; }

    public required string Message { get; init; }

    public string? Issuer { get; init; }

    public string? AuthorizeEndpoint { get; init; }

    public string? TokenEndpoint { get; init; }

    public string? UserInfoEndpoint { get; init; }

    public string? DeviceAuthorizationEndpoint { get; init; }

    public bool SupportsIdToken { get; init; }

    public string? RedirectUri { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>Payload stored for a pending authorization (state machine of the SSO flow).</summary>
public sealed class OAuthStatePayload
{
    public string Provider { get; set; } = "oidc";

    public string? CodeVerifier { get; set; }

    public string? Nonce { get; set; }

    public string? ReturnUrl { get; set; }

    public bool RememberMe { get; set; }

    /// <summary>"web" | "device".</summary>
    public string Flow { get; set; } = "web";

    /// <summary>Local user code for the fallback device flow (empty when provider driven).</summary>
    public string? UserCode { get; set; }

    /// <summary>Provider device code, used to poll the token endpoint (provider driven flow).</summary>
    public string? ProviderDeviceCode { get; set; }

    public string? RedirectUri { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Status of a pending device authorization.</summary>
public sealed class OAuthDevicePending
{
    /// <summary>pending | succeeded | denied | expired</summary>
    public string Status { get; set; } = "pending";

    public string? Message { get; set; }

    public OAuthCallbackResultDto? Result { get; set; }

    public string? ProviderDeviceCode { get; set; }

    public string? RedirectUri { get; set; }

    public string? ClientId { get; set; }

    public string? TokenEndpoint { get; set; }

    public string? UserInfoEndpoint { get; set; }

    public string? Scope { get; set; }

    public string? ClientSecret { get; set; }

    public bool ProviderDriven { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }
}
