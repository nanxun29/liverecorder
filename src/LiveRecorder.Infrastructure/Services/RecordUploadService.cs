using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiveRecorder.Infrastructure.Services;

public sealed class RecordUploadService
{
    private static readonly TimeSpan UploadRequestTimeout = TimeSpan.FromMinutes(10);
    private static readonly Lazy<HttpClient> FallbackHttpClient = new(static () =>
        new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = 8,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            UseCookies = false
        })
        {
            Timeout = Timeout.InfiniteTimeSpan
        });

    private readonly LiveRecorderDbContext _dbContext;
    private readonly ISystemSettingsService _systemSettingsService;
    private readonly ISystemLogService _systemLogService;
    private readonly OpenListUploadQueueService _openListUploadQueue;
    private readonly IHttpClientFactory? _httpClientFactory;

    public RecordUploadService(
        LiveRecorderDbContext dbContext,
        ISystemSettingsService systemSettingsService,
        ISystemLogService systemLogService,
        OpenListUploadQueueService openListUploadQueue,
        IHttpClientFactory? httpClientFactory = null)
    {
        _dbContext = dbContext;
        _systemSettingsService = systemSettingsService;
        _systemLogService = systemLogService;
        _openListUploadQueue = openListUploadQueue;
        _httpClientFactory = httpClientFactory;
    }

    public async Task<RecordArtifactUploadItemResultDto?> TryAutoUploadTaskAsync(
        Guid recordTaskId,
        CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (!settings.EnableFileUpload || !settings.EnableAutoUpload || settings.UploadTarget == UploadTargetType.None)
        {
            return null;
        }

        if (settings.UploadTarget == UploadTargetType.OpenList)
        {
            return await _openListUploadQueue.TryEnqueueAutomaticAsync(recordTaskId, cancellationToken);
        }

        return await UploadTaskInternalAsync(recordTaskId, settings, automatic: true, cancellationToken);
    }

    public async Task<RecordArtifactUploadItemResultDto> UploadTaskAsync(
        Guid recordTaskId,
        CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (settings.UploadTarget == UploadTargetType.OpenList)
        {
            return await _openListUploadQueue.EnqueueAsync(recordTaskId, cancellationToken);
        }

        return await UploadTaskInternalAsync(recordTaskId, settings, automatic: false, cancellationToken);
    }

    public async Task<RecordArtifactUploadItemResultDto> RetryTaskAsync(
        Guid recordTaskId,
        CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (settings.UploadTarget != UploadTargetType.OpenList)
        {
            return CreateFailureResult(recordTaskId, "当前上传目标不支持队列重试。");
        }

        return await _openListUploadQueue.RetryAsync(recordTaskId, cancellationToken);
    }

    public async Task<RecordArtifactUploadBatchResultDto> RetryMatchingAsync(
        RetryRecordArtifactUploadsRequest request,
        CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (settings.UploadTarget != UploadTargetType.OpenList)
        {
            return new RecordArtifactUploadBatchResultDto
            {
                RequestedCount = 0,
                SuccessCount = 0,
                FailedCount = 1,
                Items = [CreateFailureResult(Guid.Empty, "当前上传目标不支持队列重试。")]
            };
        }

        return await _openListUploadQueue.RetryMatchingAsync(request.UploadStatus, request.Query, cancellationToken);
    }

    public async Task<RecordArtifactUploadBatchResultDto> UploadSessionAsync(
        Guid recordSessionId,
        CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (settings.UploadTarget == UploadTargetType.OpenList)
        {
            return await _openListUploadQueue.EnqueueSessionAsync(recordSessionId, cancellationToken);
        }

        var session = await _dbContext.RecordSessions
            .AsNoTracking()
            .Include(item => item.RecordTasks)
            .FirstOrDefaultAsync(item => item.Id == recordSessionId, cancellationToken);

        if (session is null)
        {
            return new RecordArtifactUploadBatchResultDto
            {
                RequestedCount = 0,
                SuccessCount = 0,
                FailedCount = 1,
                Items =
                [
                    CreateFailureResult(Guid.Empty, "Recording session was not found.")
                ]
            };
        }

        var taskIds = session.RecordTasks
            .Where(static item => !item.IsHiddenArtifactSource)
            .OrderBy(static item => item.SegmentIndex)
            .ThenBy(static item => item.CreatedAt)
            .Select(static item => item.Id)
            .ToArray();

        var items = new List<RecordArtifactUploadItemResultDto>(taskIds.Length);
        foreach (var taskId in taskIds)
        {
            items.Add(await UploadTaskInternalAsync(taskId, settings, automatic: false, cancellationToken));
        }

        return new RecordArtifactUploadBatchResultDto
        {
            RequestedCount = taskIds.Length,
            SuccessCount = items.Count(static item => item.Success),
            FailedCount = items.Count(static item => !item.Success),
            Items = items
        };
    }

    private async Task<RecordArtifactUploadItemResultDto> UploadTaskInternalAsync(
        Guid recordTaskId,
        SystemSettingsDto settings,
        bool automatic,
        CancellationToken cancellationToken)
    {
        var recordTask = await _dbContext.RecordTasks
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordSession)
            .Include(item => item.Result)
            .FirstOrDefaultAsync(item => item.Id == recordTaskId, cancellationToken);

        if (recordTask?.LiveRoom is null || recordTask.RecordSession is null || recordTask.Result is null)
        {
            return CreateFailureResult(recordTaskId, "Recording result is not ready for upload.");
        }

        if (recordTask.IsHiddenArtifactSource)
        {
            return CreateFailureResult(recordTaskId, "该分片已并入相邻录像或转存恢复目录，不能单独上传。");
        }

        if (!settings.EnableFileUpload || settings.UploadTarget == UploadTargetType.None)
        {
            return CreateFailureResult(recordTaskId, "File upload is disabled or no upload target is configured.");
        }

        var recordResult = recordTask.Result;
        var absoluteVideoPath = NormalizeAbsolutePath(recordResult.FilePath);
        var absoluteDanmakuPath = NormalizeNullablePath(recordResult.DanmakuFilePath);
        var hasVideoArtifact = !string.IsNullOrWhiteSpace(absoluteVideoPath) && File.Exists(absoluteVideoPath);
        var hasDanmakuArtifact = !string.IsNullOrWhiteSpace(absoluteDanmakuPath) && File.Exists(absoluteDanmakuPath);

        if (!hasVideoArtifact && !hasDanmakuArtifact)
        {
            if (recordResult.UploadStatus == RecordArtifactUploadStatus.Succeeded)
            {
                return new RecordArtifactUploadItemResultDto
                {
                    RecordTaskId = recordTaskId,
                    Success = true,
                    Message = "Artifacts were uploaded previously and local files are no longer available.",
                    Provider = recordResult.LastUploadProvider,
                    RemoteVideoPath = recordResult.RemoteVideoPath,
                    RemoteDanmakuPath = recordResult.RemoteDanmakuPath,
                    DeletedLocalFilesAfterUpload = recordResult.DeletedLocalFilesAfterUpload,
                    UploadStatus = RecordArtifactUploadStatus.Succeeded,
                    ProgressPercent = 100
                };
            }

            return CreateFailureResult(recordTaskId, "No local recording artifacts are available for upload.");
        }

        var uploader = CreateUploader(settings, () => _httpClientFactory?.CreateClient("upload") ?? FallbackHttpClient.Value);
        recordResult.MarkUploadStarted(uploader.ProviderName, DateTimeOffset.UtcNow);
        await _dbContext.SaveChangesAsync(cancellationToken);
        try
        {
            var remoteVideoPath = recordResult.RemoteVideoPath;
            var remoteDanmakuPath = recordResult.RemoteDanmakuPath;

            if (hasVideoArtifact && string.IsNullOrWhiteSpace(remoteVideoPath))
            {
                var relativeVideoPath = BuildRelativeRemotePath(settings.OutputRoot, absoluteVideoPath!);
                remoteVideoPath = await uploader.UploadFileAsync(absoluteVideoPath!, relativeVideoPath, cancellationToken);
                recordResult.MarkRemoteVideoUploaded(remoteVideoPath, DateTimeOffset.UtcNow);
                await _dbContext.SaveChangesAsync(CancellationToken.None);
            }

            if (hasDanmakuArtifact && string.IsNullOrWhiteSpace(remoteDanmakuPath))
            {
                var relativeDanmakuPath = BuildRelativeRemotePath(settings.OutputRoot, absoluteDanmakuPath!);
                remoteDanmakuPath = await uploader.UploadFileAsync(absoluteDanmakuPath!, relativeDanmakuPath, cancellationToken);
            }

            var deletedLocalFiles = false;
            string? deletionWarning = null;
            if (settings.DeleteLocalFilesAfterUpload)
            {
                try
                {
                    deletedLocalFiles = TryDeleteUploadedArtifacts(
                        settings.OutputRoot,
                        absoluteVideoPath,
                        hasVideoArtifact,
                        absoluteDanmakuPath,
                        hasDanmakuArtifact,
                        cancellationToken);
                }
                catch (Exception ex)
                {
                    deletionWarning = ex.Message;
                }
            }

            recordResult.MarkUploadSucceeded(
                uploader.ProviderName,
                remoteVideoPath,
                remoteDanmakuPath,
                deletedLocalFiles,
                DateTimeOffset.UtcNow);
            await _dbContext.SaveChangesAsync(CancellationToken.None);

            await _systemLogService.WriteAsync(
                deletionWarning is null ? SystemLogLevel.Info : SystemLogLevel.Warning,
                "Upload",
                automatic ? "Automatic artifact upload completed." : "Artifact upload completed.",
                BuildUploadLogDetail(uploader.ProviderName, remoteVideoPath, remoteDanmakuPath, deletedLocalFiles, deletionWarning),
                liveRoomId: recordTask.LiveRoomId,
                recordSessionId: recordTask.RecordSessionId,
                recordTaskId: recordTask.Id,
                cancellationToken: CancellationToken.None);

            return new RecordArtifactUploadItemResultDto
            {
                RecordTaskId = recordTask.Id,
                Success = true,
                Message = deletionWarning is null
                    ? "Upload completed successfully."
                    : $"Upload completed, but local cleanup was not fully successful: {deletionWarning}",
                Provider = uploader.ProviderName,
                RemoteVideoPath = remoteVideoPath,
                RemoteDanmakuPath = remoteDanmakuPath,
                DeletedLocalFilesAfterUpload = deletedLocalFiles,
                UploadStatus = RecordArtifactUploadStatus.Succeeded,
                ProgressPercent = 100
            };
        }
        catch (Exception ex)
        {
            var errorMessage = ex is OperationCanceledException && cancellationToken.IsCancellationRequested
                ? "Upload was cancelled."
                : ex.Message;
            recordResult.MarkUploadFailed(uploader.ProviderName, errorMessage, DateTimeOffset.UtcNow);
            await _dbContext.SaveChangesAsync(CancellationToken.None);

            await _systemLogService.WriteAsync(
                automatic ? SystemLogLevel.Warning : SystemLogLevel.Error,
                "Upload",
                automatic ? "Automatic artifact upload failed." : "Artifact upload failed.",
                ex.ToString(),
                liveRoomId: recordTask.LiveRoomId,
                recordSessionId: recordTask.RecordSessionId,
                recordTaskId: recordTask.Id,
                cancellationToken: CancellationToken.None);

            if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return CreateFailureResult(recordTask.Id, errorMessage, uploader.ProviderName);
        }
    }

    private static string BuildUploadLogDetail(
        string provider,
        string? remoteVideoPath,
        string? remoteDanmakuPath,
        bool deletedLocalFiles,
        string? deletionWarning)
    {
        var builder = new StringBuilder();
        builder.Append("provider=").Append(provider);
        if (!string.IsNullOrWhiteSpace(remoteVideoPath))
        {
            builder.Append("; video=").Append(remoteVideoPath);
        }

        if (!string.IsNullOrWhiteSpace(remoteDanmakuPath))
        {
            builder.Append("; danmaku=").Append(remoteDanmakuPath);
        }

        builder.Append("; deletedLocalFiles=").Append(deletedLocalFiles);
        if (!string.IsNullOrWhiteSpace(deletionWarning))
        {
            builder.Append("; cleanupWarning=").Append(deletionWarning);
        }

        return builder.ToString();
    }

    private static bool TryDeleteUploadedArtifacts(
        string outputRoot,
        string? absoluteVideoPath,
        bool hasVideoArtifact,
        string? absoluteDanmakuPath,
        bool hasDanmakuArtifact,
        CancellationToken cancellationToken = default)
    {
        var deletedAny = false;
        var absoluteOutputRoot = Path.GetFullPath(outputRoot, AppContext.BaseDirectory);

        if (hasVideoArtifact && !string.IsNullOrWhiteSpace(absoluteVideoPath) && File.Exists(absoluteVideoPath))
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.Delete(absoluteVideoPath);
            deletedAny = true;
            TryDeleteThumbnailForVideo(absoluteOutputRoot, absoluteVideoPath);
            TryPruneEmptyParentDirectories(Path.GetDirectoryName(absoluteVideoPath), absoluteOutputRoot);
        }

        if (hasDanmakuArtifact && !string.IsNullOrWhiteSpace(absoluteDanmakuPath) && File.Exists(absoluteDanmakuPath))
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.Delete(absoluteDanmakuPath);
            deletedAny = true;
            TryPruneEmptyParentDirectories(Path.GetDirectoryName(absoluteDanmakuPath), absoluteOutputRoot);
        }

        return deletedAny;
    }

    internal static void TryDeleteThumbnailForVideo(string absoluteOutputRoot, string absoluteVideoPath)
    {
        try
        {
            var relative = Path.GetRelativePath(absoluteOutputRoot, absoluteVideoPath);
            if (relative.StartsWith("..", StringComparison.Ordinal))
            {
                return;
            }

            var safe = relative.Replace('\\', '/').TrimStart('/').Replace('/', '_');
            var thumbPath = Path.Combine(absoluteOutputRoot, ".thumbnails", $"{safe}.jpg");
            if (File.Exists(thumbPath))
            {
                File.Delete(thumbPath);
            }
        }
        catch { }
    }

    internal static void TryPruneEmptyParentDirectories(string? directoryPath, string absoluteOutputRoot)
    {
        try
        {
            var normalizedRoot = Path.GetFullPath(absoluteOutputRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var current = string.IsNullOrWhiteSpace(directoryPath) ? null : Path.GetFullPath(directoryPath);
            while (!string.IsNullOrWhiteSpace(current))
            {
                var trimmed = current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(trimmed, normalizedRoot, StringComparison.OrdinalIgnoreCase) ||
                    !trimmed.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                if (!Directory.Exists(trimmed) || Directory.EnumerateFileSystemEntries(trimmed).Any())
                {
                    break;
                }

                Directory.Delete(trimmed, recursive: false);
                current = Path.GetDirectoryName(trimmed);
            }
        }
        catch { }
    }

    private static string BuildRelativeRemotePath(string outputRoot, string absolutePath)
    {
        var absoluteOutputRoot = Path.GetFullPath(outputRoot, AppContext.BaseDirectory);
        var relativePath = Path.GetRelativePath(absoluteOutputRoot, absolutePath);
        if (relativePath.StartsWith("..", StringComparison.Ordinal))
        {
            relativePath = Path.GetFileName(absolutePath);
        }

        return relativePath
            .Replace('\\', '/')
            .TrimStart('/');
    }

    private static string NormalizeAbsolutePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        return Path.IsPathRooted(path)
            ? path
            : Path.GetFullPath(path, AppContext.BaseDirectory);
    }

    private static string? NormalizeNullablePath(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : NormalizeAbsolutePath(path);

    private static RecordArtifactUploadItemResultDto CreateFailureResult(
        Guid recordTaskId,
        string message,
        string? provider = null) =>
        new()
        {
            RecordTaskId = recordTaskId,
            Success = false,
            Message = message,
            Provider = provider,
            UploadStatus = RecordArtifactUploadStatus.Failed
        };

    private static IRecordArtifactUploader CreateUploader(SystemSettingsDto settings, Func<HttpClient> clientFactory) =>
        settings.UploadTarget switch
        {
            UploadTargetType.WebDav => new WebDavRecordArtifactUploader(settings.WebDavUpload, clientFactory, UploadRequestTimeout),
            UploadTargetType.S3 => new S3RecordArtifactUploader(settings.S3Upload, clientFactory, UploadRequestTimeout),
            UploadTargetType.OpenList => new OpenListRecordArtifactUploader(settings.OpenListUpload, clientFactory, UploadRequestTimeout),
            _ => throw new InvalidOperationException("No supported upload target is configured.")
        };
}

internal interface IRecordArtifactUploader
{
    string ProviderName { get; }

    Task<string> UploadFileAsync(string localPath, string relativeRemotePath, CancellationToken cancellationToken);
}

internal sealed class WebDavRecordArtifactUploader : IRecordArtifactUploader
{
    private readonly WebDavUploadSettingsDto _settings;
    private readonly Func<HttpClient> _clientFactory;
    private readonly TimeSpan _timeout;

    public WebDavRecordArtifactUploader(
        WebDavUploadSettingsDto settings,
        Func<HttpClient> clientFactory,
        TimeSpan timeout)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clientFactory = clientFactory;
        _timeout = timeout;
    }

    public string ProviderName => "webdav";

    public async Task<string> UploadFileAsync(string localPath, string relativeRemotePath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_settings.Endpoint))
        {
            throw new InvalidOperationException("WebDAV endpoint is not configured.");
        }

        if (!Uri.TryCreate(EnsureTrailingSlash(_settings.Endpoint.Trim()), UriKind.Absolute, out var endpointUri))
        {
            throw new InvalidOperationException("WebDAV endpoint is invalid.");
        }

        var remotePath = CombineRemotePath(_settings.BasePath, relativeRemotePath);
        var fileUri = BuildWebDavUri(endpointUri, remotePath);
        var client = _clientFactory();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_timeout);
        var token = timeoutCts.Token;

        var authHeader = BuildBasicAuthorization(_settings.Username, _settings.Password);
        await EnsureCollectionsAsync(client, endpointUri, remotePath, authHeader, token);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, fileUri);
            if (!string.IsNullOrWhiteSpace(authHeader))
            {
                request.Headers.TryAddWithoutValidation("Authorization", authHeader);
            }

            await using var fileStream = File.OpenRead(localPath);
            request.Content = new StreamContent(fileStream);
            using var response = await client.SendAsync(request, token);
            if (response.StatusCode is not HttpStatusCode.Created and not HttpStatusCode.NoContent and not HttpStatusCode.OK)
            {
                var errorBody = await response.Content.ReadAsStringAsync(token);
                throw new InvalidOperationException($"WebDAV upload failed with status {(int)response.StatusCode}: {errorBody}");
            }

            return fileUri.ToString();
        }
        catch
        {
            await TryDeletePartialRemoteFileAsync(client, fileUri, authHeader);
            throw;
        }
    }

    private static async Task TryDeletePartialRemoteFileAsync(HttpClient client, Uri fileUri, string? authHeader)
    {
        try
        {
            using var cleanupCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var deleteRequest = new HttpRequestMessage(HttpMethod.Delete, fileUri);
            if (!string.IsNullOrWhiteSpace(authHeader))
            {
                deleteRequest.Headers.TryAddWithoutValidation("Authorization", authHeader);
            }

            using var _ = await client.SendAsync(deleteRequest, cleanupCts.Token);
        }
        catch
        {
            // Best-effort cleanup of partially uploaded WebDAV file.
        }
    }

    private static async Task EnsureCollectionsAsync(
        HttpClient client,
        Uri endpointUri,
        string remotePath,
        string? authorization,
        CancellationToken cancellationToken)
    {
        var segments = remotePath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length <= 1)
        {
            return;
        }

        var builder = new List<string>(segments.Length);
        for (var index = 0; index < segments.Length - 1; index++)
        {
            builder.Add(segments[index]);
            var collectionUri = BuildWebDavUri(endpointUri, string.Join('/', builder) + "/");
            using var request = new HttpRequestMessage(new HttpMethod("MKCOL"), collectionUri);
            if (!string.IsNullOrWhiteSpace(authorization))
            {
                request.Headers.TryAddWithoutValidation("Authorization", authorization);
            }

            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode is HttpStatusCode.Created or HttpStatusCode.MethodNotAllowed or HttpStatusCode.Conflict or HttpStatusCode.OK or HttpStatusCode.NoContent)
            {
                continue;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException($"WebDAV MKCOL failed with status {(int)response.StatusCode}: {body}");
        }
    }

    private static Uri BuildWebDavUri(Uri endpointUri, string remotePath)
    {
        var encodedPath = string.Join(
            '/',
            remotePath
                .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Uri.EscapeDataString));
        return new Uri(endpointUri, encodedPath);
    }

    private static string CombineRemotePath(string? basePath, string relativeRemotePath)
    {
        var parts = new[]
            {
                basePath?.Trim(),
                relativeRemotePath.Trim()
            }
            .Where(static item => !string.IsNullOrWhiteSpace(item))
            .Select(static item => item!.Trim('/'))
            .ToArray();

        return string.Join('/', parts);
    }

    private static string? BuildBasicAuthorization(string username, string password)
    {
        if (string.IsNullOrWhiteSpace(username) && string.IsNullOrWhiteSpace(password))
        {
            return null;
        }

        var raw = $"{username}:{password}";
        return $"Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes(raw))}";
    }

    private static string EnsureTrailingSlash(string value) =>
        value.EndsWith("/", StringComparison.Ordinal) ? value : value + "/";
}

internal sealed class S3RecordArtifactUploader : IRecordArtifactUploader
{
    private readonly S3UploadSettingsDto _settings;
    private readonly Func<HttpClient> _clientFactory;
    private readonly TimeSpan _timeout;

    public S3RecordArtifactUploader(
        S3UploadSettingsDto settings,
        Func<HttpClient> clientFactory,
        TimeSpan timeout)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clientFactory = clientFactory;
        _timeout = timeout;
    }

    public string ProviderName => "s3";

    public async Task<string> UploadFileAsync(string localPath, string relativeRemotePath, CancellationToken cancellationToken)
    {
        ValidateSettings();

        var objectKey = BuildObjectKey(_settings.Prefix, relativeRemotePath);
        var (requestUri, canonicalUri) = BuildRequestAndCanonicalUri(_settings, objectKey);
        var now = DateTimeOffset.UtcNow;
        var amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'");
        var dateStamp = now.ToString("yyyyMMdd");
        var region = string.IsNullOrWhiteSpace(_settings.Region) ? "us-east-1" : _settings.Region.Trim();
        var payloadHash = await ComputeFileHashAsync(localPath, cancellationToken);
        var hostHeader = requestUri.IsDefaultPort ? requestUri.Host : $"{requestUri.Host}:{requestUri.Port}";
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";
        var canonicalHeaders = $"host:{hostHeader}\n" +
                               $"x-amz-content-sha256:{payloadHash}\n" +
                               $"x-amz-date:{amzDate}\n";
        var canonicalRequest = $"PUT\n{canonicalUri}\n\n{canonicalHeaders}\n{signedHeaders}\n{payloadHash}";
        var credentialScope = $"{dateStamp}/{region}/s3/aws4_request";
        var stringToSign = "AWS4-HMAC-SHA256\n" +
                           $"{amzDate}\n" +
                           $"{credentialScope}\n" +
                           $"{ComputeSha256Hex(canonicalRequest)}";
        var signature = ComputeAwsSignature(_settings.SecretKey, dateStamp, region, stringToSign);
        var authorization = $"AWS4-HMAC-SHA256 Credential={_settings.AccessKey}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={signature}";

        var client = _clientFactory();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_timeout);
        var token = timeoutCts.Token;

        using var request = new HttpRequestMessage(HttpMethod.Put, requestUri);
        request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
        request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        request.Headers.TryAddWithoutValidation("Authorization", authorization);
        await using var fileStream = File.OpenRead(localPath);
        request.Content = new StreamContent(fileStream);

        using var response = await client.SendAsync(request, token);
        if (response.StatusCode is not HttpStatusCode.OK and not HttpStatusCode.Created and not HttpStatusCode.NoContent)
        {
            var errorBody = await response.Content.ReadAsStringAsync(token);
            throw new InvalidOperationException($"S3 upload failed with status {(int)response.StatusCode}: {errorBody}");
        }

        return requestUri.ToString();
    }

    private void ValidateSettings()
    {
        if (string.IsNullOrWhiteSpace(_settings.Endpoint))
        {
            throw new InvalidOperationException("S3 endpoint is not configured.");
        }

        if (string.IsNullOrWhiteSpace(_settings.Bucket))
        {
            throw new InvalidOperationException("S3 bucket is not configured.");
        }

        if (string.IsNullOrWhiteSpace(_settings.AccessKey) || string.IsNullOrWhiteSpace(_settings.SecretKey))
        {
            throw new InvalidOperationException("S3 access key or secret key is not configured.");
        }
    }

    internal static (Uri RequestUri, string CanonicalUri) BuildRequestAndCanonicalUri(
        S3UploadSettingsDto settings,
        string objectKey)
    {
        if (!Uri.TryCreate(settings.Endpoint.Trim(), UriKind.Absolute, out var endpointUri))
        {
            throw new InvalidOperationException("S3 endpoint is invalid.");
        }

        var encodedKeySegments = objectKey
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(AwsUriEncodeSegment);
        var encodedKey = string.Join('/', encodedKeySegments);

        var baseSegments = endpointUri.AbsolutePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(static s => AwsUriEncodeSegment(Uri.UnescapeDataString(s)))
            .ToList();

        if (settings.ForcePathStyle)
        {
            baseSegments.Add(AwsUriEncodeSegment(settings.Bucket.Trim()));
            if (!string.IsNullOrEmpty(encodedKey))
            {
                baseSegments.Add(encodedKey);
            }

            var canonicalPath = "/" + string.Join('/', baseSegments);
            var origin = endpointUri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
            return (new Uri(origin + canonicalPath, UriKind.Absolute), canonicalPath);
        }

        if (!string.IsNullOrEmpty(encodedKey))
        {
            baseSegments.Add(encodedKey);
        }

        var vhostCanonicalPath = "/" + string.Join('/', baseSegments);
        var authorityHost = $"{settings.Bucket.Trim()}.{endpointUri.Host}";
        var authorityPort = endpointUri.IsDefaultPort ? string.Empty : $":{endpointUri.Port}";
        var vhostOrigin = $"{endpointUri.Scheme}://{authorityHost}{authorityPort}";
        return (new Uri(vhostOrigin + vhostCanonicalPath, UriKind.Absolute), vhostCanonicalPath);
    }

    internal static string AwsUriEncodeSegment(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var bytes = Encoding.UTF8.GetBytes(value);
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (var b in bytes)
        {
            if ((b >= 'A' && b <= 'Z') ||
                (b >= 'a' && b <= 'z') ||
                (b >= '0' && b <= '9') ||
                b is (byte)'-' or (byte)'_' or (byte)'.' or (byte)'~')
            {
                sb.Append((char)b);
            }
            else
            {
                sb.Append('%').Append(b.ToString("X2"));
            }
        }

        return sb.ToString();
    }

    private static string BuildObjectKey(string? prefix, string relativeRemotePath)
    {
        var parts = new[]
            {
                prefix?.Trim(),
                relativeRemotePath.Trim()
            }
            .Where(static item => !string.IsNullOrWhiteSpace(item))
            .Select(static item => item!.Trim('/'))
            .ToArray();

        return string.Join('/', parts);
    }

    private static async Task<string> ComputeFileHashAsync(string localPath, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(localPath);
        using var sha256 = SHA256.Create();
        var hash = await sha256.ComputeHashAsync(stream, cancellationToken);
        return ConvertToHex(hash);
    }

    private static string ComputeSha256Hex(string content)
    {
        using var sha256 = SHA256.Create();
        return ConvertToHex(sha256.ComputeHash(Encoding.UTF8.GetBytes(content)));
    }

    private static string ComputeAwsSignature(string secretKey, string dateStamp, string region, string stringToSign)
    {
        var secret = Encoding.UTF8.GetBytes("AWS4" + secretKey);
        var dateKey = ComputeHmac(secret, dateStamp);
        var regionKey = ComputeHmac(dateKey, region);
        var serviceKey = ComputeHmac(regionKey, "s3");
        var signingKey = ComputeHmac(serviceKey, "aws4_request");
        return ConvertToHex(ComputeHmac(signingKey, stringToSign));
    }

    private static byte[] ComputeHmac(byte[] key, string value)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(value));
    }

    private static string ConvertToHex(byte[] bytes) =>
        Convert.ToHexString(bytes).ToLowerInvariant();
}

internal sealed class OpenListRecordArtifactUploader : IRecordArtifactUploader
{
    private readonly OpenListUploadSettingsDto _settings;
    private readonly Func<HttpClient> _clientFactory;
    private readonly TimeSpan _timeout;

    public OpenListRecordArtifactUploader(
        OpenListUploadSettingsDto settings,
        Func<HttpClient> clientFactory,
        TimeSpan timeout)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clientFactory = clientFactory;
        _timeout = timeout;
    }

    public string ProviderName => "openlist";

    public async Task<string> UploadFileAsync(string localPath, string relativeRemotePath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_settings.BaseUrl))
        {
            throw new InvalidOperationException("OpenList base URL is not configured.");
        }

        var baseUrl = _settings.BaseUrl.Trim().TrimEnd('/');
        var remotePath = BuildRemotePath(_settings.BasePath, relativeRemotePath);
        var client = _clientFactory();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_timeout);
        var token = timeoutCts.Token;

        var authToken = await LoginAsync(client, baseUrl, token);
        await EnsureDirectoriesAsync(client, baseUrl, authToken, remotePath, token);
        return await PutFileAsync(client, baseUrl, authToken, remotePath, localPath, token);
    }

    private async Task<string> LoginAsync(HttpClient client, string baseUrl, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new { username = _settings.Username, password = _settings.Password });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync($"{baseUrl}/api/auth/login", content, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var code = root.TryGetProperty("code", out var codeElement) ? codeElement.GetInt32() : -1;
        if (code != 200)
        {
            var message = root.TryGetProperty("message", out var msgElement) ? msgElement.GetString() : body;
            throw new InvalidOperationException($"OpenList login failed with code {code}: {message}");
        }

        if (!root.TryGetProperty("data", out var dataElement) ||
            !dataElement.TryGetProperty("token", out var tokenElement) ||
            string.IsNullOrWhiteSpace(tokenElement.GetString()))
        {
            throw new InvalidOperationException("OpenList login response did not contain a token.");
        }

        return tokenElement.GetString()!;
    }

    private static async Task EnsureDirectoriesAsync(HttpClient client, string baseUrl, string token, string remotePath, CancellationToken cancellationToken)
    {
        var segments = remotePath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length <= 1)
        {
            return;
        }

        var accumulatedPath = string.Empty;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            accumulatedPath += "/" + segments[i];
            await MkdirAsync(client, baseUrl, token, accumulatedPath, cancellationToken);
        }
    }

    private static async Task MkdirAsync(HttpClient client, string baseUrl, string token, string path, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new { path });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/fs/mkdir")
        {
            Content = content
        };
        request.Headers.TryAddWithoutValidation("Authorization", token);

        using var response = await client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        using var doc = JsonDocument.Parse(body);
        var code = doc.RootElement.TryGetProperty("code", out var codeElement) ? codeElement.GetInt32() : -1;
        if (code != 200)
        {
            var message = doc.RootElement.TryGetProperty("message", out var msgElement) ? msgElement.GetString() : body;
            // AList returns code 500 with "already exists" or "exist" when directory already exists — that's acceptable
            if (message != null && message.Contains("exist", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            throw new InvalidOperationException($"OpenList mkdir failed with code {code} for path '{path}': {message}");
        }
    }

    private static async Task<string> PutFileAsync(HttpClient client, string baseUrl, string token, string remotePath, string localPath, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, $"{baseUrl}/api/fs/put");
        request.Headers.TryAddWithoutValidation("Authorization", token);
        request.Headers.TryAddWithoutValidation("File-Path", Uri.EscapeDataString(remotePath));
        await using var fileStream = File.OpenRead(localPath);
        request.Content = new StreamContent(fileStream);

        using var response = await client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        using var doc = JsonDocument.Parse(body);
        var code = doc.RootElement.TryGetProperty("code", out var codeElement) ? codeElement.GetInt32() : -1;
        if (code != 200)
        {
            var message = doc.RootElement.TryGetProperty("message", out var msgElement) ? msgElement.GetString() : body;
            throw new InvalidOperationException($"OpenList file upload failed with code {code}: {message}");
        }

        return $"{baseUrl}{remotePath}";
    }

    private static string BuildRemotePath(string? basePath, string relativeRemotePath)
    {
        var parts = new[]
            {
                basePath?.Trim(),
                relativeRemotePath.Trim()
            }
            .Where(static item => !string.IsNullOrWhiteSpace(item))
            .Select(static item => item!.Trim('/'))
            .ToArray();

        return "/" + string.Join('/', parts);
    }
}
