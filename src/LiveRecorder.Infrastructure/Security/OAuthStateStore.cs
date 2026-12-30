using Microsoft.Extensions.Caching.Memory;
using LiveRecorder.Application.Abstractions.Auth;
using LiveRecorder.Application.Models.Auth;

namespace LiveRecorder.Infrastructure.Security;

/// <summary>
/// In-memory store for pending SSO authorizations. An application restart simply invalidates pending
/// logins (the user retries), which is preferable to persisting transient PKCE verifiers.
/// </summary>
public sealed class OAuthStateStore : IOAuthStateStore
{
    private static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan DeviceLifetime = TimeSpan.FromMinutes(15);
    private readonly IMemoryCache _cache;
    private readonly object _gate = new();

    public OAuthStateStore(IMemoryCache cache)
    {
        _cache = cache;
    }

    public void SaveState(string state, OAuthStatePayload payload)
    {
        payload.CreatedAt = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            _cache.Set(StateKey(state), payload, StateLifetime);
        }
    }

    public OAuthStatePayload? TakeState(string state)
    {
        if (string.IsNullOrWhiteSpace(state))
        {
            return null;
        }

        var key = StateKey(state);
        lock (_gate)
        {
            if (!_cache.TryGetValue(key, out OAuthStatePayload? payload))
            {
                return null;
            }

            _cache.Remove(key);
            return payload;
        }
    }

    public void SaveDevice(string userCode, OAuthDevicePending pending)
    {
        lock (_gate)
        {
            _cache.Set(DeviceKey(userCode), pending, DeviceLifetime);
        }
    }

    public OAuthDevicePending? GetDevice(string userCode)
    {
        if (string.IsNullOrWhiteSpace(userCode))
        {
            return null;
        }

        lock (_gate)
        {
            return _cache.TryGetValue(DeviceKey(userCode), out OAuthDevicePending? pending) ? pending : null;
        }
    }

    public void RemoveDevice(string userCode)
    {
        if (string.IsNullOrWhiteSpace(userCode))
        {
            return;
        }

        lock (_gate)
        {
            _cache.Remove(DeviceKey(userCode));
        }
    }

    private static string StateKey(string state) => $"oauth:state:{state.Trim()}";

    private static string DeviceKey(string userCode) => $"oauth:device:{userCode.Trim().ToUpperInvariant()}";
}
