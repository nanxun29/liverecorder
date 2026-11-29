using LiveRecorder.Application.Models.Auth;

namespace LiveRecorder.Application.Abstractions.Auth;

/// <summary>
/// OAuth2 / OIDC sign in. The flow is implemented in-process (no ASP.NET Core authentication scheme)
/// so the existing bearer-token session model and client contract stay unchanged.
/// </summary>
public interface IOAuthService
{
    Task<OAuthProviderInfoDto> GetProviderInfoAsync(CancellationToken cancellationToken = default);

    Task<OAuthSettingsDto> GetSettingsAsync(CancellationToken cancellationToken = default);

    Task<OAuthSettingsDto> UpdateSettingsAsync(OAuthSettingsDto settings, CancellationToken cancellationToken = default);

    /// <summary>Builds the provider authorize url (authorization code + PKCE + state + nonce).</summary>
    Task<OAuthStartResultDto> BeginAuthorizationAsync(
        BeginOAuthRequest request,
        string redirectUri,
        CancellationToken cancellationToken = default);

    /// <summary>Exchanges the authorization code, validates the identity and mints an app session.</summary>
    Task<OAuthCallbackResultDto> HandleCallbackAsync(
        string code,
        string state,
        string? error,
        string redirectUri,
        CancellationToken cancellationToken = default);

    Task<OAuthDeviceStartResultDto> BeginDeviceAuthorizationAsync(
        string verificationBaseUri,
        CancellationToken cancellationToken = default);

    Task<OAuthDevicePollResultDto> PollDeviceAuthorizationAsync(
        string userCode,
        CancellationToken cancellationToken = default);

    Task<OAuthTestResultDto> TestConnectionAsync(
        OAuthSettingsDto? draft,
        string? redirectUri,
        CancellationToken cancellationToken = default);
}

/// <summary>Short lived store for pending SSO authorizations (state / PKCE / device codes).</summary>
public interface IOAuthStateStore
{
    void SaveState(string state, OAuthStatePayload payload);

    OAuthStatePayload? TakeState(string state);

    void SaveDevice(string userCode, OAuthDevicePending pending);

    OAuthDevicePending? GetDevice(string userCode);

    void RemoveDevice(string userCode);
}
