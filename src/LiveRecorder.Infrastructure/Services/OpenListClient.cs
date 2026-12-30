using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiveRecorder.Application.Models.Settings;

namespace LiveRecorder.Infrastructure.Services;

public interface IOpenListClient
{
    Task EnsureAuthenticatedAsync(
        OpenListConnectionRequest connection,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default);

    Task<OpenListConnectionTestDto> TestConnectionAsync(
        OpenListConnectionRequest connection,
        CancellationToken cancellationToken = default);

    Task<OpenListDirectoryListDto> ListDirectoriesAsync(
        OpenListDirectoryRequest request,
        CancellationToken cancellationToken = default);

    Task EnsureDirectoryAsync(
        OpenListConnectionRequest connection,
        string path,
        CancellationToken cancellationToken = default);

    Task<OpenListObjectInfo?> TryGetObjectAsync(
        OpenListConnectionRequest connection,
        string path,
        CancellationToken cancellationToken = default);

    Task<OpenListCopyResult> CopyFileAsync(
        OpenListConnectionRequest connection,
        string sourcePath,
        string targetPath,
        CancellationToken cancellationToken = default);

    Task<OpenListTaskInfo?> TryGetCopyTaskAsync(
        OpenListConnectionRequest connection,
        string taskId,
        CancellationToken cancellationToken = default);

    Task<bool> TryCancelCopyTaskAsync(
        OpenListConnectionRequest connection,
        string taskId,
        CancellationToken cancellationToken = default);

    Task RenameAsync(
        OpenListConnectionRequest connection,
        string path,
        string newName,
        CancellationToken cancellationToken = default);

    Task MoveAsync(
        OpenListConnectionRequest connection,
        string sourcePath,
        string targetDirectory,
        CancellationToken cancellationToken = default);

    Task DeleteFileAsync(
        OpenListConnectionRequest connection,
        string path,
        CancellationToken cancellationToken = default);

    Task TryDeleteEmptyStagingDirectoryAsync(
        OpenListConnectionRequest connection,
        string stagingDirectoryPath,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

public sealed record OpenListObjectInfo(
    string Name,
    long Size,
    bool IsDirectory,
    IReadOnlyDictionary<string, string> Hashes);

public sealed record OpenListCopyResult(IReadOnlyList<string> TaskIds);

public sealed record OpenListTaskInfo(
    string Id,
    int State,
    double Progress,
    string Status,
    string? Error);

public sealed class OpenListApiException : InvalidOperationException
{
    public OpenListApiException(
        string operation,
        int apiCode,
        HttpStatusCode httpStatusCode,
        string apiMessage,
        TimeSpan? retryAfter = null)
        : base($"{operation} failed with code {apiCode}: {apiMessage}")
    {
        Operation = operation;
        ApiCode = apiCode;
        HttpStatusCode = httpStatusCode;
        ApiMessage = apiMessage;
        RetryAfter = retryAfter;
    }

    public string Operation { get; }

    public int ApiCode { get; }

    public HttpStatusCode HttpStatusCode { get; }

    public string ApiMessage { get; }

    public TimeSpan? RetryAfter { get; }

    public bool IsRateLimited =>
        HttpStatusCode == HttpStatusCode.TooManyRequests ||
        ApiCode == 429 ||
        ApiMessage.Contains("too many", StringComparison.OrdinalIgnoreCase) ||
        ApiMessage.Contains("尝试过多", StringComparison.OrdinalIgnoreCase) ||
        ApiMessage.Contains("请求过于频繁", StringComparison.OrdinalIgnoreCase);

    public bool IsAuthenticationFailure =>
        HttpStatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ||
        ApiCode is 401 or 403 ||
        Operation.Contains("login", StringComparison.OrdinalIgnoreCase) &&
        (
         ApiMessage.Contains("password", StringComparison.OrdinalIgnoreCase) ||
         ApiMessage.Contains("credential", StringComparison.OrdinalIgnoreCase) ||
         ApiMessage.Contains("用户名", StringComparison.OrdinalIgnoreCase) ||
         ApiMessage.Contains("密码", StringComparison.OrdinalIgnoreCase));
}

public sealed class OpenListClient : IOpenListClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly OpenListUploadHealthState _healthState;
    private readonly ConcurrentDictionary<string, TokenCacheEntry> _tokens = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _loginGate = new(1, 1);

    public OpenListClient(
        IHttpClientFactory httpClientFactory,
        OpenListUploadHealthState? healthState = null)
    {
        _httpClientFactory = httpClientFactory;
        _healthState = healthState ?? new OpenListUploadHealthState();
    }

    public async Task EnsureAuthenticatedAsync(
        OpenListConnectionRequest connection,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        _ = await GetTokenAsync(connection, forceRefresh, cancellationToken);
    }

    public async Task<OpenListConnectionTestDto> TestConnectionAsync(
        OpenListConnectionRequest connection,
        CancellationToken cancellationToken = default)
    {
        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        probeCts.CancelAfter(TimeSpan.FromSeconds(15));
        var token = probeCts.Token;

        var baseUrl = NormalizeBaseUrl(connection.BaseUrl);
        await GetTokenAsync(connection, forceRefresh: true, recordHealth: false, token);

        using var client = _httpClientFactory.CreateClient("openlist");
        using var response = await client.GetAsync($"{baseUrl}/api/public/settings", token);
        var envelope = await ReadEnvelopeAsync(response, token);
        EnsureSuccess(envelope, "OpenList connection test", recordHealth: false);

        string? version = null;
        if (envelope.Data is { ValueKind: JsonValueKind.Object } data &&
            data.TryGetProperty("version", out var versionElement))
        {
            version = versionElement.GetString();
        }

        var sourceTask = TestDirectoryAsync(connection, connection.SourcePath, requireWrite: false, token);
        var destinationTask = TestDirectoryAsync(connection, connection.DestinationPath, requireWrite: true, token);
        await Task.WhenAll(sourceTask, destinationTask);
        var sourcePath = await sourceTask;
        var destinationPath = await destinationTask;
        var success = (sourcePath?.Success ?? true) && (destinationPath?.Success ?? true);

        return new OpenListConnectionTestDto
        {
            Success = success,
            Version = version,
            Message = success
                ? (string.IsNullOrWhiteSpace(version)
                    ? "OpenList 登录和目录检查成功。"
                    : $"OpenList 登录和目录检查成功：{version}")
                : "OpenList 登录成功，但一个或多个配置目录不可用。",
            SourcePath = sourcePath,
            DestinationPath = destinationPath
        };
    }

    private async Task<OpenListPathCheckDto?> TestDirectoryAsync(
        OpenListConnectionRequest connection,
        string? path,
        bool requireWrite,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var normalizedPath = NormalizePath(path);
        try
        {
            var directory = await ListDirectoriesAsync(
                new OpenListDirectoryRequest
                {
                    BaseUrl = connection.BaseUrl,
                    Username = connection.Username,
                    Password = connection.Password,
                    Path = normalizedPath
                },
                cancellationToken);
            var success = !requireWrite || directory.CanWrite;
            return new OpenListPathCheckDto
            {
                Path = normalizedPath,
                Success = success,
                CanWrite = directory.CanWrite,
                Message = success
                    ? (requireWrite ? "目录可访问且允许写入。" : "目录可访问。")
                    : "目录可访问，但 OpenList 未授予写入权限。"
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new OpenListPathCheckDto
            {
                Path = normalizedPath,
                Success = false,
                CanWrite = false,
                Message = ex.Message
            };
        }
    }

    public async Task<OpenListDirectoryListDto> ListDirectoriesAsync(
        OpenListDirectoryRequest request,
        CancellationToken cancellationToken = default)
    {
        using var listCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        listCts.CancelAfter(TimeSpan.FromSeconds(12));
        var token = listCts.Token;

        var path = NormalizePath(request.Path);
        var envelope = await SendAuthorizedAsync(
            request,
            () => CreateJsonRequest(
                HttpMethod.Post,
                "/api/fs/list",
                new { path, password = string.Empty, refresh = false, page = 1, per_page = 0 }),
            token,
            recordHealth: false);
        EnsureSuccess(envelope, $"OpenList list '{path}'", recordHealth: false);

        if (envelope.Data is not { ValueKind: JsonValueKind.Object } data)
        {
            throw new InvalidOperationException("OpenList list response did not contain directory data.");
        }

        var canWrite = data.TryGetProperty("write", out var writeElement) && writeElement.ValueKind == JsonValueKind.True;
        var directories = new List<OpenListDirectoryItemDto>();
        if (data.TryGetProperty("content", out var contentElement) && contentElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in contentElement.EnumerateArray())
            {
                if (!item.TryGetProperty("is_dir", out var isDirectoryElement) || !isDirectoryElement.GetBoolean())
                {
                    continue;
                }

                var name = item.TryGetProperty("name", out var nameElement)
                    ? nameElement.GetString()
                    : null;
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                directories.Add(new OpenListDirectoryItemDto
                {
                    Name = name,
                    Path = CombinePath(path, name)
                });
            }
        }

        return new OpenListDirectoryListDto
        {
            Path = path,
            CanWrite = canWrite,
            Directories = directories.OrderBy(static item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray()
        };
    }

    public async Task EnsureDirectoryAsync(
        OpenListConnectionRequest connection,
        string path,
        CancellationToken cancellationToken = default)
    {
        path = NormalizePath(path);
        if (path == "/")
        {
            return;
        }

        var accumulated = string.Empty;
        foreach (var segment in SplitPath(path))
        {
            accumulated = CombinePath(accumulated, segment);
            var existing = await TryGetObjectAsync(connection, accumulated, cancellationToken);
            if (existing is not null)
            {
                if (!existing.IsDirectory)
                {
                    throw new InvalidOperationException($"OpenList path '{accumulated}' exists but is not a directory.");
                }

                continue;
            }

            var currentPath = accumulated;
            var envelope = await SendAuthorizedAsync(
                connection,
                () => CreateJsonRequest(HttpMethod.Post, "/api/fs/mkdir", new { path = currentPath }),
                cancellationToken);
            if (envelope.Code == 200)
            {
                continue;
            }

            if (ContainsAny(envelope.Message, "exist", "already"))
            {
                var racedObject = await TryGetObjectAsync(connection, currentPath, cancellationToken);
                if (racedObject?.IsDirectory == true)
                {
                    continue;
                }
            }

            EnsureSuccess(envelope, $"OpenList mkdir '{currentPath}'");
        }
    }

    public async Task<OpenListObjectInfo?> TryGetObjectAsync(
        OpenListConnectionRequest connection,
        string path,
        CancellationToken cancellationToken = default)
    {
        path = NormalizePath(path);
        var result = await TryGetObjectCoreAsync(connection, path, cancellationToken);
        if (result is not null || path == "/")
        {
            return result;
        }

        // Cloud drivers can complete a server-side copy without invalidating
        // OpenList's directory cache. Refreshing the parent also makes files
        // written directly into a local mount visible before they are copied.
        if (!await TryRefreshDirectoryAsync(connection, GetDirectoryName(path), cancellationToken))
        {
            return null;
        }

        return await TryGetObjectCoreAsync(connection, path, cancellationToken);
    }

    private async Task<OpenListObjectInfo?> TryGetObjectCoreAsync(
        OpenListConnectionRequest connection,
        string path,
        CancellationToken cancellationToken)
    {
        var envelope = await SendAuthorizedAsync(
            connection,
            () => CreateJsonRequest(
                HttpMethod.Post,
                "/api/fs/get",
                new { path, password = string.Empty }),
            cancellationToken);

        if (envelope.Code != 200)
        {
            if (envelope.Code == 404 || ContainsAny(envelope.Message, "not found", "object not found", "no such file"))
            {
                return null;
            }

            EnsureSuccess(envelope, $"OpenList get '{path}'");
        }

        if (envelope.Data is not { ValueKind: JsonValueKind.Object } data)
        {
            return null;
        }

        var name = data.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? string.Empty : string.Empty;
        var size = data.TryGetProperty("size", out var sizeElement) && sizeElement.TryGetInt64(out var parsedSize)
            ? parsedSize
            : 0;
        var isDirectory = data.TryGetProperty("is_dir", out var isDirectoryElement) && isDirectoryElement.GetBoolean();
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (data.TryGetProperty("hash_info", out var hashElement) && hashElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in hashElement.EnumerateObject())
            {
                var value = property.Value.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    hashes[property.Name] = value;
                }
            }
        }

        return new OpenListObjectInfo(name, size, isDirectory, hashes);
    }

    private async Task<bool> TryRefreshDirectoryAsync(
        OpenListConnectionRequest connection,
        string path,
        CancellationToken cancellationToken)
    {
        var envelope = await SendAuthorizedAsync(
            connection,
            () => CreateJsonRequest(
                HttpMethod.Post,
                "/api/fs/list",
                new { path, password = string.Empty, refresh = true, page = 1, per_page = 0 }),
            cancellationToken);

        if (envelope.Code == 200)
        {
            return true;
        }

        // OpenList commonly reports a missing directory as code 500 instead
        // of 404. A caller probing a not-yet-created target should still see
        // that as a normal cache miss.
        if (envelope.Code == 404 || ContainsAny(envelope.Message, "not found", "object not found", "no such file"))
        {
            return false;
        }

        EnsureSuccess(envelope, $"OpenList refresh '{path}'");
        return true;
    }

    public async Task<OpenListCopyResult> CopyFileAsync(
        OpenListConnectionRequest connection,
        string sourcePath,
        string targetPath,
        CancellationToken cancellationToken = default)
    {
        sourcePath = NormalizePath(sourcePath);
        targetPath = NormalizePath(targetPath);
        var sourceDirectory = GetDirectoryName(sourcePath);
        var targetDirectory = GetDirectoryName(targetPath);
        var sourceName = GetFileName(sourcePath);
        var targetName = GetFileName(targetPath);
        if (!string.Equals(sourceName, targetName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("OpenList server-side copy requires source and target file names to match.");
        }

        var envelope = await SendAuthorizedAsync(
            connection,
            () => CreateJsonRequest(
                HttpMethod.Post,
                "/api/fs/copy",
                new
                {
                    src_dir = sourceDirectory,
                    dst_dir = targetDirectory,
                    names = new[] { sourceName },
                    overwrite = false,
                    skip_existing = false,
                    merge = false
                }),
            cancellationToken);
        EnsureSuccess(envelope, $"OpenList copy '{sourcePath}' to '{targetPath}'");

        var taskIds = new List<string>();
        if (envelope.Data is { ValueKind: JsonValueKind.Object } data &&
            data.TryGetProperty("tasks", out var tasksElement) &&
            tasksElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var taskElement in tasksElement.EnumerateArray())
            {
                if (!taskElement.TryGetProperty("id", out var idElement))
                {
                    continue;
                }

                var taskId = idElement.GetString();
                if (!string.IsNullOrWhiteSpace(taskId))
                {
                    taskIds.Add(taskId);
                }
            }
        }

        return new OpenListCopyResult(taskIds);
    }

    public async Task<OpenListTaskInfo?> TryGetCopyTaskAsync(
        OpenListConnectionRequest connection,
        string taskId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(taskId))
        {
            return null;
        }

        var encodedTaskId = Uri.EscapeDataString(taskId.Trim());
        var envelope = await SendAuthorizedAsync(
            connection,
            () => new HttpRequestMessage(HttpMethod.Post, $"/api/task/copy/info?tid={encodedTaskId}"),
            cancellationToken);
        if (envelope.Code != 200)
        {
            if (envelope.Code == 404 || ContainsAny(envelope.Message, "task not found", "not found"))
            {
                return null;
            }

            EnsureSuccess(envelope, $"OpenList copy task '{taskId}'");
        }

        if (envelope.Data is not { ValueKind: JsonValueKind.Object } data)
        {
            return null;
        }

        var id = data.TryGetProperty("id", out var idElement) ? idElement.GetString() ?? taskId : taskId;
        var state = data.TryGetProperty("state", out var stateElement) && stateElement.TryGetInt32(out var parsedState)
            ? parsedState
            : -1;
        var progress = data.TryGetProperty("progress", out var progressElement) && progressElement.TryGetDouble(out var parsedProgress)
            ? parsedProgress
            : 0;
        var status = data.TryGetProperty("status", out var statusElement) ? statusElement.GetString() ?? string.Empty : string.Empty;
        var error = data.TryGetProperty("error", out var errorElement) ? errorElement.GetString() : null;
        return new OpenListTaskInfo(id, state, progress, status, error);
    }

    public async Task<bool> TryCancelCopyTaskAsync(
        OpenListConnectionRequest connection,
        string taskId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(taskId))
        {
            return true;
        }

        var encodedTaskId = Uri.EscapeDataString(taskId.Trim());
        var envelope = await SendAuthorizedAsync(
            connection,
            () => new HttpRequestMessage(HttpMethod.Post, $"/api/task/copy/cancel?tid={encodedTaskId}"),
            cancellationToken);
        return envelope.Code == 200 || envelope.Code == 404 || ContainsAny(envelope.Message, "not found", "finished");
    }

    public async Task RenameAsync(
        OpenListConnectionRequest connection,
        string path,
        string newName,
        CancellationToken cancellationToken = default)
    {
        path = NormalizePath(path);
        if (string.IsNullOrWhiteSpace(newName) || newName.Contains('/') || newName.Contains('\\'))
        {
            throw new InvalidOperationException("OpenList 新文件名无效。");
        }

        var envelope = await SendAuthorizedAsync(
            connection,
            () => CreateJsonRequest(HttpMethod.Post, "/api/fs/rename", new { path, name = newName.Trim() }),
            cancellationToken);
        EnsureSuccess(envelope, $"OpenList rename '{path}'");
    }

    public async Task MoveAsync(
        OpenListConnectionRequest connection,
        string sourcePath,
        string targetDirectory,
        CancellationToken cancellationToken = default)
    {
        sourcePath = NormalizePath(sourcePath);
        targetDirectory = NormalizePath(targetDirectory);
        var envelope = await SendAuthorizedAsync(
            connection,
            () => CreateJsonRequest(
                HttpMethod.Post,
                "/api/fs/move",
                new
                {
                    src_dir = GetDirectoryName(sourcePath),
                    dst_dir = targetDirectory,
                    names = new[] { GetFileName(sourcePath) },
                    overwrite = false
                }),
            cancellationToken);
        EnsureSuccess(envelope, $"OpenList move '{sourcePath}' to '{targetDirectory}'");
    }

    public async Task DeleteFileAsync(
        OpenListConnectionRequest connection,
        string path,
        CancellationToken cancellationToken = default)
    {
        path = NormalizePath(path);
        var existing = await TryGetObjectAsync(connection, path, cancellationToken);
        if (existing is null) return;
        if (existing.IsDirectory) throw new InvalidOperationException($"OpenList cleanup path is a directory: '{path}'.");

        var envelope = await SendAuthorizedAsync(
            connection,
            () => CreateJsonRequest(
                HttpMethod.Post,
                "/api/fs/remove",
                new { dir = GetDirectoryName(path), names = new[] { GetFileName(path) } }),
            cancellationToken);
        EnsureSuccess(envelope, $"OpenList remove '{path}'");
    }

    public async Task TryDeleteEmptyStagingDirectoryAsync(
        OpenListConnectionRequest connection,
        string stagingDirectoryPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(stagingDirectoryPath))
        {
            return;
        }

        var normalized = NormalizePath(stagingDirectoryPath);
        var name = GetFileName(normalized);
        if (!name.StartsWith(".liverecorder-staging-", StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            var existing = await TryGetObjectAsync(connection, normalized, cancellationToken);
            if (existing is null || !existing.IsDirectory)
            {
                return;
            }

            var listEnvelope = await SendAuthorizedAsync(
                connection,
                () => CreateJsonRequest(
                    HttpMethod.Post,
                    "/api/fs/list",
                    new { path = normalized, password = string.Empty, refresh = true, page = 1, per_page = 5 }),
                cancellationToken,
                recordHealth: false);
            if (listEnvelope.Code == 200 &&
                listEnvelope.Data is { ValueKind: JsonValueKind.Object } data &&
                data.TryGetProperty("content", out var content) &&
                content.ValueKind == JsonValueKind.Array &&
                content.GetArrayLength() > 0)
            {
                return;
            }

            _ = await SendAuthorizedAsync(
                connection,
                () => CreateJsonRequest(
                    HttpMethod.Post,
                    "/api/fs/remove",
                    new { dir = GetDirectoryName(normalized), names = new[] { name } }),
                cancellationToken,
                recordHealth: false);
        }
        catch
        {
            // Staging directory removal is best-effort and must never fail a completed upload.
        }
    }

    public static string NormalizeBaseUrl(string baseUrl)
    {
        if (!Uri.TryCreate(baseUrl?.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException("OpenList 地址必须是有效的 HTTP 或 HTTPS URL。");
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        var davIndex = path.IndexOf("/dav", StringComparison.OrdinalIgnoreCase);
        if (davIndex >= 0 && (davIndex + 4 == path.Length || path[davIndex + 4] == '/'))
        {
            path = path[..davIndex];
        }

        return new UriBuilder(uri)
        {
            Path = path,
            Query = string.Empty,
            Fragment = string.Empty
        }.Uri.ToString().TrimEnd('/');
    }

    public static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Trim() == "/")
        {
            return "/";
        }

        var segments = path
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Any(static segment => segment is "." or ".."))
        {
            throw new InvalidOperationException("OpenList 路径不能包含 '.' 或 '..' 段。");
        }

        return "/" + string.Join('/', segments);
    }

    public static string CombinePath(params string?[] parts)
    {
        var segments = parts
            .Where(static part => !string.IsNullOrWhiteSpace(part))
            .SelectMany(static part => part!.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToArray();
        return NormalizePath("/" + string.Join('/', segments));
    }

    private async Task<ApiEnvelope> SendAuthorizedAsync(
        OpenListConnectionRequest connection,
        Func<HttpRequestMessage> requestFactory,
        CancellationToken cancellationToken,
        bool recordHealth = true)
    {
        ApiEnvelope? lastUnauthorized = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var forceRefresh = attempt > 0;
            var token = await GetTokenAsync(connection, forceRefresh, recordHealth, cancellationToken);
            var baseUrl = NormalizeBaseUrl(connection.BaseUrl);
            using var client = _httpClientFactory.CreateClient("openlist");
            using var request = requestFactory();
            request.RequestUri = new Uri(baseUrl + request.RequestUri, UriKind.Absolute);
            request.Headers.TryAddWithoutValidation("Authorization", token);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var envelope = await ReadEnvelopeAsync(response, cancellationToken);
            if (response.StatusCode != HttpStatusCode.Unauthorized && envelope.Code != 401)
            {
                return envelope;
            }

            lastUnauthorized = envelope;
            InvalidateToken(connection);
        }

        var failure = lastUnauthorized ?? new ApiEnvelope(
            401,
            "OpenList 登录状态无效，请检查账号或密码。",
            null,
            HttpStatusCode.Unauthorized,
            null);
        var exception = new OpenListApiException(
            "OpenList authenticated request",
            failure.Code,
            failure.HttpStatusCode,
            failure.Message,
            failure.RetryAfter);
        if (recordHealth)
        {
            _healthState.MarkProviderFailure(exception, DateTimeOffset.UtcNow);
        }

        throw exception;
    }

    private Task<string> GetTokenAsync(
        OpenListConnectionRequest connection,
        bool forceRefresh,
        CancellationToken cancellationToken) =>
        GetTokenAsync(connection, forceRefresh, recordHealth: true, cancellationToken);

    private async Task<string> GetTokenAsync(
        OpenListConnectionRequest connection,
        bool forceRefresh,
        bool recordHealth,
        CancellationToken cancellationToken)
    {
        var cacheKey = BuildCacheKey(connection);
        if (!forceRefresh && _tokens.TryGetValue(cacheKey, out var cached) && cached.ExpiresAt > DateTimeOffset.UtcNow)
        {
            return cached.Token;
        }

        await _loginGate.WaitAsync(cancellationToken);
        try
        {
            if (!forceRefresh && _tokens.TryGetValue(cacheKey, out cached) && cached.ExpiresAt > DateTimeOffset.UtcNow)
            {
                return cached.Token;
            }

            var baseUrl = NormalizeBaseUrl(connection.BaseUrl);
            using var client = _httpClientFactory.CreateClient("openlist");
            using var response = await client.PostAsJsonAsync(
                $"{baseUrl}/api/auth/login",
                new { username = connection.Username?.Trim() ?? string.Empty, password = connection.Password ?? string.Empty },
                JsonOptions,
                cancellationToken);
            var envelope = await ReadEnvelopeAsync(response, cancellationToken);
            EnsureSuccess(envelope, "OpenList login", recordHealth);
            if (envelope.Data is not { ValueKind: JsonValueKind.Object } data ||
                !data.TryGetProperty("token", out var tokenElement) ||
                string.IsNullOrWhiteSpace(tokenElement.GetString()))
            {
                throw new InvalidOperationException("OpenList 登录响应未包含 token。");
            }

            var token = tokenElement.GetString()!;
            _tokens[cacheKey] = new TokenCacheEntry(token, DateTimeOffset.UtcNow.AddMinutes(20));
            if (recordHealth)
            {
                _healthState.MarkHealthy();
            }

            return token;
        }
        finally
        {
            _loginGate.Release();
        }
    }

    private void InvalidateToken(OpenListConnectionRequest connection) =>
        _tokens.TryRemove(BuildCacheKey(connection), out _);

    private static string BuildCacheKey(OpenListConnectionRequest connection)
    {
        var raw = $"{NormalizeBaseUrl(connection.BaseUrl)}\n{connection.Username}\n{connection.Password}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    private static HttpRequestMessage CreateJsonRequest(HttpMethod method, string path, object payload) =>
        new(method, path)
        {
            Content = JsonContent.Create(payload, options: JsonOptions)
        };

    private static async Task<ApiEnvelope> ReadEnvelopeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var retryAfter = response.Headers.RetryAfter?.Delta;
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(body))
        {
            return new ApiEnvelope((int)response.StatusCode, response.ReasonPhrase ?? "Empty response", null, response.StatusCode, retryAfter);
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var code = root.TryGetProperty("code", out var codeElement) && codeElement.TryGetInt32(out var parsedCode)
                ? parsedCode
                : (int)response.StatusCode;
            var message = root.TryGetProperty("message", out var messageElement)
                ? messageElement.GetString() ?? body
                : body;
            JsonElement? data = root.TryGetProperty("data", out var dataElement)
                ? dataElement.Clone()
                : null;
            return new ApiEnvelope(code, message, data, response.StatusCode, retryAfter);
        }
        catch (JsonException) when (!response.IsSuccessStatusCode)
        {
            return new ApiEnvelope(
                (int)response.StatusCode,
                body,
                null,
                response.StatusCode,
                retryAfter);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"OpenList 返回了无效 JSON（HTTP {(int)response.StatusCode}）：{body}", ex);
        }
    }

    private void EnsureSuccess(ApiEnvelope envelope, string operation, bool recordHealth = true)
    {
        if (envelope.Code != 200 || (int)envelope.HttpStatusCode >= 400)
        {
            var exception = new OpenListApiException(
                operation,
                envelope.Code,
                envelope.HttpStatusCode,
                envelope.Message,
                envelope.RetryAfter);
            if (recordHealth && (exception.IsRateLimited || exception.IsAuthenticationFailure))
            {
                _healthState.MarkProviderFailure(exception, DateTimeOffset.UtcNow);
            }

            throw exception;
        }

        if (recordHealth)
        {
            _healthState.MarkHealthy();
        }
    }

    private static bool ContainsAny(string? value, params string[] candidates) =>
        !string.IsNullOrWhiteSpace(value) &&
        candidates.Any(candidate => value.Contains(candidate, StringComparison.OrdinalIgnoreCase));

    private static string[] SplitPath(string path) =>
        NormalizePath(path).Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string GetDirectoryName(string path)
    {
        var normalized = NormalizePath(path);
        var index = normalized.LastIndexOf('/');
        return index <= 0 ? "/" : normalized[..index];
    }

    private static string GetFileName(string path)
    {
        var normalized = NormalizePath(path);
        var index = normalized.LastIndexOf('/');
        var name = normalized[(index + 1)..];
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException($"OpenList path '{path}' does not contain a file name.");
        }

        return name;
    }

    private sealed record TokenCacheEntry(string Token, DateTimeOffset ExpiresAt);

    private sealed record ApiEnvelope(
        int Code,
        string Message,
        JsonElement? Data,
        HttpStatusCode HttpStatusCode,
        TimeSpan? RetryAfter);
}
