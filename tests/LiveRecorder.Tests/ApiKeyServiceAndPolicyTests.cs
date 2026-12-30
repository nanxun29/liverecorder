using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Models.Auth;
using LiveRecorder.Application.Services;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using LiveRecorder.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace LiveRecorder.Tests;

public sealed class ApiKeyServiceAndPolicyTests
{
    [Fact]
    public async Task Create_validate_toggle_and_revoke_api_key_lifecycle()
    {
        var options = new DbContextOptionsBuilder<LiveRecorderDbContext>()
            .UseInMemoryDatabase($"apikey-test-{Guid.NewGuid()}")
            .Options;
        await using var dbContext = new LiveRecorderDbContext(options);

        var user = new UserAccount("admin", "Admin", "hashed-pw", DateTimeOffset.UtcNow);
        await dbContext.UserAccounts.AddAsync(user);
        await dbContext.SaveChangesAsync();

        var service = new ApiKeyService(
            new ApiKeyRepository(dbContext),
            new UserAccountRepository(dbContext),
            dbContext,
            new NoOpSystemLogService());

        var created = await service.CreateAsync(user.Id, new CreateApiKeyRequest
        {
            Name = "Dify Assistant",
            Scope = ApiKeyScope.Operate,
            ExpiresInDays = 30
        });

        Assert.StartsWith("lr_live_", created.PlaintextKey);
        Assert.Equal("Dify Assistant", created.ApiKey.Name);
        Assert.Equal(ApiKeyScope.Operate, created.ApiKey.Scope);
        Assert.True(created.ApiKey.IsEnabled);
        Assert.NotNull(created.ApiKey.ExpiresAt);

        // Stored record must hold SHA-256 hash, never plaintext
        var stored = await dbContext.ApiKeys.SingleAsync();
        Assert.NotEqual(created.PlaintextKey, stored.KeyHash);
        Assert.Equal(ApiKeyService.ComputeSha256Hex(created.PlaintextKey), stored.KeyHash);

        // Validate succeeds and records IP/usage
        var authUser = await service.ValidateKeyAsync(created.PlaintextKey, "203.0.113.10");
        Assert.NotNull(authUser);
        Assert.Equal("api_key", authUser!.AuthMethod);
        Assert.Equal(ApiKeyScope.Operate, authUser.ApiKeyScope);
        Assert.Equal(user.Id, authUser.UserId);
        Assert.Equal("203.0.113.10", (await dbContext.ApiKeys.SingleAsync()).LastUsedIp);

        // Disable rejects validation
        await service.UpdateAsync(user.Id, created.ApiKey.Id, new UpdateApiKeyRequest { IsEnabled = false });
        Assert.Null(await service.ValidateKeyAsync(created.PlaintextKey));

        // Re-enable allows validation again
        await service.UpdateAsync(user.Id, created.ApiKey.Id, new UpdateApiKeyRequest { IsEnabled = true });
        Assert.NotNull(await service.ValidateKeyAsync(created.PlaintextKey));

        // Revoke removes from list and permanently rejects validation
        await service.RevokeAsync(user.Id, created.ApiKey.Id);
        Assert.Empty(await service.ListAsync(user.Id));
        Assert.Null(await service.ValidateKeyAsync(created.PlaintextKey));
    }

    [Theory]
    [InlineData(ApiKeyScope.Read, "POST", "/api/auth/change-password")]
    [InlineData(ApiKeyScope.Operate, "POST", "/api/auth/change-password")]
    [InlineData(ApiKeyScope.Admin, "POST", "/api/auth/change-password")]
    [InlineData(ApiKeyScope.Admin, "POST", "/api/auth/logout")]
    [InlineData(ApiKeyScope.Admin, "GET", "/api/auth/api-keys")]
    [InlineData(ApiKeyScope.Admin, "POST", "/api/auth/api-keys")]
    [InlineData(ApiKeyScope.Admin, "DELETE", "/api/auth/api-keys/00000000-0000-0000-0000-000000000001")]
    [InlineData(ApiKeyScope.Admin, "GET", "/api/auth/oauth/settings")]
    [InlineData(ApiKeyScope.Admin, "PUT", "/api/auth/oauth/settings")]
    [InlineData(ApiKeyScope.Admin, "POST", "/api/auth/oauth/test")]
    public void Guardrail_permanently_blocks_auth_and_key_management_for_all_scopes(
        ApiKeyScope scope,
        string method,
        string path)
    {
        var allowed = ApiKeyAuthorizationPolicy.IsAllowed(scope, method, new PathString(path), out var reason);

        Assert.False(allowed);
        Assert.NotEmpty(reason);
    }

    [Theory]
    [InlineData(ApiKeyScope.Read, "GET", "/api/live-rooms", true)]
    [InlineData(ApiKeyScope.Read, "GET", "/api/dashboard", true)]
    [InlineData(ApiKeyScope.Read, "POST", "/api/live-rooms", false)]
    [InlineData(ApiKeyScope.Read, "GET", "/api/settings", false)]
    [InlineData(ApiKeyScope.Read, "GET", "/api/settings/export", false)]
    [InlineData(ApiKeyScope.Operate, "POST", "/api/live-rooms", true)]
    [InlineData(ApiKeyScope.Operate, "POST", "/api/record-tasks/start", true)]
    [InlineData(ApiKeyScope.Operate, "GET", "/api/settings", false)]
    [InlineData(ApiKeyScope.Operate, "PUT", "/api/settings", false)]
    [InlineData(ApiKeyScope.Operate, "GET", "/api/settings/export", false)]
    [InlineData(ApiKeyScope.Admin, "GET", "/api/settings", true)]
    [InlineData(ApiKeyScope.Operate, "POST", "/api/live-rooms/batch/delete", false)]
    [InlineData(ApiKeyScope.Operate, "POST", "/api/record-tasks/delete", false)]
    [InlineData(ApiKeyScope.Operate, "POST", "/api/record-tasks/delete-completed", false)]
    [InlineData(ApiKeyScope.Operate, "POST", "/api/record-tasks/delete-missing-files", false)]
    [InlineData(ApiKeyScope.Operate, "POST", "/api/record-sessions/delete", false)]
    [InlineData(ApiKeyScope.Operate, "POST", "/api/record-sessions/delete-conditional", false)]
    [InlineData(ApiKeyScope.Operate, "POST", "/api/record-sessions/delete-empty", false)]
    [InlineData(ApiKeyScope.Operate, "POST", "/api/cleanup-operations", false)]
    [InlineData(ApiKeyScope.Admin, "PUT", "/api/settings", true)]
    [InlineData(ApiKeyScope.Admin, "POST", "/api/live-rooms/batch/delete", true)]
    [InlineData(ApiKeyScope.Admin, "POST", "/api/record-sessions/delete", true)]
    [InlineData(ApiKeyScope.Admin, "POST", "/api/record-tasks/delete", true)]
    public void Scope_matrix_enforces_expected_access(
        ApiKeyScope scope,
        string method,
        string path,
        bool expectedAllowed)
    {
        var allowed = ApiKeyAuthorizationPolicy.IsAllowed(scope, method, new PathString(path), out _);
        Assert.Equal(expectedAllowed, allowed);
    }

    private sealed class NoOpSystemLogService : ISystemLogService
    {
        public Task WriteAsync(
            SystemLogLevel level,
            string category,
            string message,
            string? detail = null,
            Guid? liveRoomId = null,
            Guid? recordSessionId = null,
            Guid? recordTaskId = null,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<LiveRecorder.Application.Models.Logs.SystemLogDto>> ListAsync(
            Guid? liveRoomId = null,
            Guid? recordSessionId = null,
            Guid? recordTaskId = null,
            SystemLogLevel? level = null,
            string? content = null,
            int take = 200,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LiveRecorder.Application.Models.Logs.SystemLogDto>>([]);
    }
}
