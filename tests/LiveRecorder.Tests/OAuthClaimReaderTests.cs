using System.Security.Claims;
using LiveRecorder.Infrastructure.Security;

namespace LiveRecorder.Tests;

/// <summary>
/// The SSO group gate depends entirely on reading group claims correctly, so this covers the shapes
/// real providers emit (Keycloak nested arrays, plain arrays, delimited strings, multiple claims).
/// </summary>
public sealed class OAuthClaimReaderTests
{
    [Fact]
    public void ReadValues_reads_plain_array_group_claim()
    {
        var claims = new[] { new Claim("groups", "[\"liverecorder\",\"ops\"]") };

        var values = OAuthClaimReader.ReadValues(claims, "groups");

        Assert.Equal(["liverecorder", "ops"], values);
    }

    [Fact]
    public void ReadValues_reads_keycloak_nested_roles()
    {
        var claims = new[]
        {
            new Claim("realm_access", "{\"roles\":[\"recorder-admin\",\"offline_access\"]}")
        };

        var values = OAuthClaimReader.ReadValues(claims, "realm_access.roles");

        Assert.Equal(["recorder-admin", "offline_access"], values);
    }

    [Fact]
    public void ReadValues_splits_delimited_string_values()
    {
        var claims = new[] { new Claim("groups", "liverecorder, ops") };

        var values = OAuthClaimReader.ReadValues(claims, "groups");

        Assert.Equal(["liverecorder", "ops"], values);
    }

    [Fact]
    public void ReadValues_collects_every_matching_claim_and_deduplicates()
    {
        var claims = new[]
        {
            new Claim("groups", "liverecorder"),
            new Claim("groups", "Ops"),
            new Claim("groups", "ops")
        };

        var values = OAuthClaimReader.ReadValues(claims, "groups");

        Assert.Equal(2, values.Count);
        Assert.Contains("liverecorder", values);
        Assert.Contains("Ops", values);
    }

    [Fact]
    public void ReadValues_returns_empty_for_unknown_or_malformed_paths()
    {
        var claims = new[]
        {
            new Claim("realm_access", "not-json"),
            new Claim("groups", "liverecorder")
        };

        Assert.Empty(OAuthClaimReader.ReadValues(claims, "realm_access.roles"));
        Assert.Empty(OAuthClaimReader.ReadValues(claims, "missing"));
        Assert.Empty(OAuthClaimReader.ReadValues(claims, ""));
    }

    [Fact]
    public void ReadString_prefers_the_first_non_empty_value()
    {
        var claims = new[]
        {
            new Claim("preferred_username", ""),
            new Claim("preferred_username", "nanxun")
        };

        Assert.Equal("nanxun", OAuthClaimReader.ReadString(claims, "preferred_username"));
    }
}
