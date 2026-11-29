using System.Net;
using System.Text;
using LiveRecorder.Application.Abstractions.Auth;
using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Models.Auth;
using LiveRecorder.Application.Models.Logs;
using LiveRecorder.Application.Services;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Security;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiveRecorder.Tests;

/// <summary>
/// Exercises the SSO authorization-code flow end to end (state handling, group gate, provisioning)
/// against a fake identity provider, using the userinfo path so no real token signing is needed.
/// </summary>
public sealed class OAuthServiceGroupGateTests
{
    private const string TokenResponse = "{\"access_token\":\"access-token\",\"token_type\":\"Bearer\",\"expires_in\":300}";

    [Fact]
    public async Task HandleCallback_rejects_an_unknown_state()
    {
        var harness = CreateHarness("{\"sub\":\"u1\"}");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Service.HandleCallbackAsync("code", "not-a-known-state", null, harness.RedirectUri));
    }

    [Fact]
    public async Task HandleCallback_fails_closed_when_no_allowed_groups_are_configured()
    {
        var harness = CreateHarness("{\"sub\":\"u1\",\"preferred_username\":\"nanxun\",\"groups\":[\"ops\"]}");
        await harness.ConfigureAsync(allowedGroups: []);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.CompleteLoginAsync());

        Assert.Contains("未配置允许的用户组", exception.Message);
        Assert.Empty(harness.Users.Items);
    }

    [Fact]
    public async Task HandleCallback_denies_a_user_outside_the_allowed_groups()
    {
        var harness = CreateHarness("{\"sub\":\"u1\",\"preferred_username\":\"nanxun\",\"groups\":[\"other-team\"]}");
        await harness.ConfigureAsync(allowedGroups: ["liverecorder"]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.CompleteLoginAsync());

        Assert.Contains("不在允许的用户组内", exception.Message);
        Assert.Empty(harness.Users.Items);
    }

    [Fact]
    public async Task HandleCallback_reads_nested_keycloak_roles_for_the_group_gate()
    {
        var harness = CreateHarness(
            "{\"sub\":\"u1\",\"preferred_username\":\"nanxun\",\"realm_access\":{\"roles\":[\"liverecorder\"]}}");
        await harness.ConfigureAsync(allowedGroups: ["liverecorder"]);

        var result = await harness.CompleteLoginAsync();

        Assert.False(string.IsNullOrWhiteSpace(result.Session.Token));
        Assert.Single(harness.Users.Items);
    }

    [Fact]
    public async Task HandleCallback_provisions_a_local_account_without_a_password()
    {
        var harness = CreateHarness("{\"sub\":\"u1\",\"preferred_username\":\"nanxun\",\"name\":\"Nan Xun\",\"email\":\"nanxun@example.com\",\"groups\":[\"ops\"]}");
        await harness.ConfigureAsync(allowedGroups: ["Ops"]);

        var result = await harness.CompleteLoginAsync();

        Assert.Equal("nanxun", result.Session.User.Username);
        Assert.Equal("Nan Xun", result.Session.User.DisplayName);
        var created = Assert.Single(harness.Users.Items);
        Assert.Equal("oidc", created.ExternalProvider);
        Assert.Equal("u1", created.ExternalSubject);
        Assert.Equal("nanxun@example.com", created.Email);
        Assert.False(created.HasPassword);
        Assert.NotNull(created.LastLoginAt);
    }

    [Fact]
    public async Task HandleCallback_reuses_the_same_account_for_a_repeat_login()
    {
        var harness = CreateHarness("{\"sub\":\"u1\",\"preferred_username\":\"nanxun\",\"groups\":[\"ops\"]}");
        await harness.ConfigureAsync(allowedGroups: ["ops"]);

        var first = await harness.CompleteLoginAsync();
        var second = await harness.CompleteLoginAsync();

        Assert.Equal(first.Session.User.UserId, second.Session.User.UserId);
        Assert.Single(harness.Users.Items);
        Assert.NotEqual(first.Session.Token, second.Session.Token);
    }

    [Fact]
    public async Task HandleCallback_refuses_to_provision_when_auto_provisioning_is_disabled()
    {
        var harness = CreateHarness("{\"sub\":\"u1\",\"preferred_username\":\"nanxun\",\"groups\":[\"ops\"]}");
        await harness.ConfigureAsync(allowedGroups: ["ops"], autoProvision: false);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.CompleteLoginAsync());

        Assert.Contains("尚未在本系统中创建", exception.Message);
        Assert.Empty(harness.Users.Items);
    }

    [Fact]
    public async Task ProviderInfo_reports_the_missing_group_configuration()
    {
        var harness = CreateHarness("{\"sub\":\"u1\"}");
        await harness.ConfigureAsync(allowedGroups: []);

        var info = await harness.Service.GetProviderInfoAsync();

        Assert.True(info.Enabled);
        Assert.True(info.Misconfigured);
        Assert.Contains("允许", info.MisconfiguredReason ?? string.Empty);
    }

    [Fact]
    public async Task UpdateSettings_keeps_the_configured_groups_and_masks_nothing_internally()
    {
        var harness = CreateHarness("{\"sub\":\"u1\"}");
        await harness.ConfigureAsync(allowedGroups: ["ops", "ops", " liverecorder "]);

        var settings = await harness.Service.GetSettingsAsync();

        Assert.Equal(2, settings.AllowedGroups.Count);
        Assert.Contains("liverecorder", settings.AllowedGroups);
    }

    private static Harness CreateHarness(string userInfoJson)
    {
        var handler = new FakeHttpMessageHandler(request =>
            request.RequestUri!.AbsolutePath.EndsWith("/token", StringComparison.OrdinalIgnoreCase)
                ? TokenResponse
                : userInfoJson);
        return new Harness(handler);
    }

    private sealed class Harness
    {
        private readonly FakeHttpMessageHandler _handler;

        public Harness(FakeHttpMessageHandler handler)
        {
            _handler = handler;
            Users = new FakeUserAccountRepository();
            Sessions = new FakeUserSessionRepository();
            Settings = new FakeAppSettingRepository();
            StateStore = new OAuthStateStore(new MemoryCache(new MemoryCacheOptions()));
            var unitOfWork = new NoOpUnitOfWork();
            var authService = new AuthService(Users, Sessions, unitOfWork);
            Service = new OAuthService(
                Settings,
                unitOfWork,
                Users,
                authService,
                StateStore,
                new MemoryCache(new MemoryCacheOptions()),
                new FakeHttpClientFactory(handler),
                new FakeSystemLogService(),
                NullLogger<OAuthService>.Instance);
            RedirectUri = "https://recorder.example.com/api/auth/oauth/callback";
        }

        public OAuthService Service { get; }

        public FakeUserAccountRepository Users { get; }

        public FakeUserSessionRepository Sessions { get; }

        public FakeAppSettingRepository Settings { get; }

        public IOAuthStateStore StateStore { get; }

        public string RedirectUri { get; }

        public async Task ConfigureAsync(
            IReadOnlyList<string> allowedGroups,
            bool autoProvision = true)
        {
            await Service.UpdateSettingsAsync(new OAuthSettingsDto
            {
                Enabled = true,
                DisplayName = "Test SSO",
                ClientId = "live-recorder",
                ClientSecret = "secret",
                AuthorizeUrl = "https://sso.example.com/authorize",
                TokenUrl = "https://sso.example.com/token",
                UserInfoUrl = "https://sso.example.com/userinfo",
                GroupsClaim = "groups,realm_access.roles",
                AllowedGroups = [.. allowedGroups],
                AutoProvisionUsers = autoProvision
            });
        }

        /// <summary>Runs the browser round trip: start (captures state) then callback.</summary>
        public async Task<OAuthCallbackResultDto> CompleteLoginAsync()
        {
            var start = await Service.BeginAuthorizationAsync(
                new BeginOAuthRequest { ReturnUrl = "/record-tasks" },
                RedirectUri);
            var state = ReadQueryValue(start.RedirectUrl, "state");
            Assert.False(string.IsNullOrWhiteSpace(state));
            _handler.AssertTokenExchangeCalled = true;
            return await Service.HandleCallbackAsync("auth-code", state, null, RedirectUri);
        }

        private static string ReadQueryValue(string url, string key)
        {
            var query = new Uri(url).Query.TrimStart('?');
            foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = pair.Split('=', 2);
                if (string.Equals(parts[0], key, StringComparison.Ordinal))
                {
                    return Uri.UnescapeDataString(parts[1]);
                }
            }

            return string.Empty;
        }
    }

    private sealed class FakeHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string> _respond;

        public FakeHttpMessageHandler(Func<HttpRequestMessage, string> respond)
        {
            _respond = respond;
        }

        public bool AssertTokenExchangeCalled { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = _respond(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class FakeHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;

        public FakeHttpClientFactory(HttpMessageHandler handler)
        {
            _handler = handler;
        }

        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }

    private sealed class FakeUserAccountRepository : IUserAccountRepository
    {
        public List<UserAccount> Items { get; } = [];

        public Task<UserAccount?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.FirstOrDefault(item => item.Id == id));

        public Task<UserAccount?> GetByUsernameAsync(string username, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.FirstOrDefault(item =>
                string.Equals(item.Username, username, StringComparison.OrdinalIgnoreCase)));

        public Task<UserAccount?> GetByExternalIdentityAsync(
            string provider,
            string subject,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.FirstOrDefault(item =>
                item.ExternalProvider == provider && item.ExternalSubject == subject));

        public Task<UserAccount?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.FirstOrDefault(item => item.Email == email));

        public Task<bool> UsernameExistsAsync(string username, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.Any(item => string.Equals(item.Username, username, StringComparison.OrdinalIgnoreCase)));

        public Task AddAsync(UserAccount userAccount, CancellationToken cancellationToken = default)
        {
            Items.Add(userAccount);
            return Task.CompletedTask;
        }

        public void Update(UserAccount userAccount)
        {
            if (!Items.Contains(userAccount))
            {
                Items.Add(userAccount);
            }
        }
    }

    private sealed class FakeUserSessionRepository : IUserSessionRepository
    {
        private readonly List<UserSession> _sessions = [];

        public Task<UserSession?> GetByTokenAsync(string token, CancellationToken cancellationToken = default) =>
            Task.FromResult(_sessions.FirstOrDefault(item => item.Token == token));

        public Task AddAsync(UserSession session, CancellationToken cancellationToken = default)
        {
            _sessions.Add(session);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<UserSession>> ListActiveByUserIdAsync(
            Guid userId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UserSession>>(
                _sessions.Where(item => item.UserAccountId == userId).ToList());

        public void Update(UserSession session)
        {
        }
    }

    private sealed class FakeAppSettingRepository : IAppSettingRepository
    {
        private readonly Dictionary<string, AppSetting> _items = new(StringComparer.OrdinalIgnoreCase);

        public Task<AppSetting?> GetByKeyAsync(string key, CancellationToken cancellationToken = default)
        {
            _items.TryGetValue(key, out var item);
            return Task.FromResult(item);
        }

        public Task<IReadOnlyList<AppSetting>> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AppSetting>>(_items.Values.ToList());

        public Task AddAsync(AppSetting setting, CancellationToken cancellationToken = default)
        {
            _items[setting.Key] = setting;
            return Task.CompletedTask;
        }

        public void Update(AppSetting setting) => _items[setting.Key] = setting;
    }

    private sealed class FakeSystemLogService : ISystemLogService
    {
        public List<string> Messages { get; } = [];

        public Task WriteAsync(
            SystemLogLevel level,
            string category,
            string message,
            string? detail = null,
            Guid? liveRoomId = null,
            Guid? recordSessionId = null,
            Guid? recordTaskId = null,
            CancellationToken cancellationToken = default)
        {
            Messages.Add($"{category}:{message}");
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<SystemLogDto>> ListAsync(
            Guid? liveRoomId = null,
            Guid? recordSessionId = null,
            Guid? recordTaskId = null,
            SystemLogLevel? level = null,
            string? content = null,
            int take = 200,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SystemLogDto>>([]);
    }

    private sealed class NoOpUnitOfWork : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
    }
}
