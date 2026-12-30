using System.Security.Cryptography;
using LiveRecorder.Application.Models.Auth;
using LiveRecorder.Application.Models.Media;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Application.Services;
using LiveRecorder.Infrastructure.Services.Operations;
using LiveRecorder.Infrastructure.Services.Operations.Handlers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/media")]
public sealed class MediaBrowserController : ControllerBase
{
    private static readonly TimeSpan MediaTicketLifetime = TimeSpan.FromMinutes(30);
    private readonly MediaBrowserService _mediaBrowserService;
    private readonly OperationJobCoordinator _operationJobCoordinator;
    private readonly IMemoryCache _memoryCache;

    public MediaBrowserController(
        MediaBrowserService mediaBrowserService,
        OperationJobCoordinator operationJobCoordinator,
        IMemoryCache memoryCache)
    {
        _mediaBrowserService = mediaBrowserService;
        _operationJobCoordinator = operationJobCoordinator;
        _memoryCache = memoryCache;
    }

    /// <summary>
    /// Directory listing. Intentionally never generates metadata or thumbnails: those are fetched per
    /// row via <see cref="GetMetadata"/>, so a big folder cannot freeze the request.
    /// </summary>
    [HttpGet("browser")]
    public async Task<ActionResult<MediaBrowserResponseDto>> Browse(
        [FromQuery] string? path,
        CancellationToken cancellationToken = default)
    {
        return Ok(await _mediaBrowserService.BrowseAsync(path, includeMetadata: false, cancellationToken));
    }

    /// <summary>Metadata + thumbnail for a single media file (lazy, cancellable).</summary>
    [HttpGet("metadata")]
    public async Task<ActionResult<MediaFileMetadataDto>> GetMetadata(
        [FromQuery] string path,
        CancellationToken cancellationToken = default)
    {
        return Ok(await _mediaBrowserService.GetFileMetadataAsync(path, cancellationToken));
    }

    /// <summary>Issues a short-lived signed ticket so video preview and file downloads stream directly via the browser with HTTP Range support.</summary>
    [HttpPost("ticket")]
    public async Task<ActionResult<MediaTicketDto>> CreateTicket(
        [FromBody] CreateMediaTicketRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var filePath = await _mediaBrowserService.ResolveFilePathAsync(request.RelativePath, cancellationToken);
        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var expiresAt = DateTimeOffset.UtcNow.Add(MediaTicketLifetime);

        _memoryCache.Set(
            GetMediaTicketCacheKey(ticket),
            new MediaTicketPayload(filePath, request.Download),
            new MemoryCacheEntryOptions
            {
                AbsoluteExpiration = expiresAt,
                SlidingExpiration = TimeSpan.FromMinutes(15)
            });

        return Ok(new MediaTicketDto
        {
            Ticket = ticket,
            Url = $"/api/media/stream/{ticket}",
            ExpiresAt = expiresAt
        });
    }

    [AllowAnonymous]
    [HttpGet("stream/{ticket}")]
    public IActionResult StreamByTicket(string ticket)
    {
        if (string.IsNullOrWhiteSpace(ticket) ||
            !_memoryCache.TryGetValue(GetMediaTicketCacheKey(ticket), out MediaTicketPayload? payload) ||
            payload is null ||
            !System.IO.File.Exists(payload.FilePath))
        {
            return NotFound();
        }

        var contentType = ResolveContentType(payload.FilePath);
        var fileName = Path.GetFileName(payload.FilePath);
        return payload.Download
            ? PhysicalFile(payload.FilePath, contentType, fileName, enableRangeProcessing: true)
            : PhysicalFile(payload.FilePath, contentType, enableRangeProcessing: true);
    }

    [HttpGet("file")]
    public async Task<IActionResult> GetFile(
        [FromQuery] string path,
        [FromQuery] bool download = false,
        CancellationToken cancellationToken = default)
    {
        var filePath = await _mediaBrowserService.ResolveFilePathAsync(path, cancellationToken);
        var contentType = ResolveContentType(filePath);
        var fileName = Path.GetFileName(filePath);
        return download
            ? PhysicalFile(filePath, contentType, fileName, enableRangeProcessing: true)
            : PhysicalFile(filePath, contentType, enableRangeProcessing: contentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase));
    }

    [HttpGet("thumbnail")]
    public async Task<IActionResult> GetThumbnail(
        [FromQuery] string path,
        CancellationToken cancellationToken = default)
    {
        var thumbPath = await _mediaBrowserService.ResolveThumbnailPathAsync(path, cancellationToken);
        if (string.IsNullOrWhiteSpace(thumbPath))
        {
            return NotFound();
        }

        return PhysicalFile(thumbPath, "image/jpeg");
    }

    private static string GetMediaTicketCacheKey(string ticket) => $"media-browser-ticket:{ticket}";

    private sealed record MediaTicketPayload(string FilePath, bool Download);

    /// <summary>
    /// Starts a .ts → .mp4 transcode as a cancellable background operation. The ffmpeg run used to be
    /// fired and forgotten with no handle, progress or cancel.
    /// </summary>
    [HttpPost("transcode-file")]
    public async Task<ActionResult<OperationJobDto>> TranscodeFile(
        [FromBody] TranscodeMediaFileRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var normalizedPath = MediaBrowserService.NormalizeRelativePath(request.RelativePath);
        var pathHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(normalizedPath)))[..32];

        var job = await _operationJobCoordinator.EnqueueAsync(
            OperationJobKinds.MediaTranscodeFile,
            new MediaTranscodeFileOperationPayload { RelativePath = request.RelativePath },
            concurrencyKey: $"{OperationJobKinds.MediaTranscodeFile}:{pathHash}",
            requestedByUserId: HttpContext.Items["CurrentUser"] is AuthenticatedUser user ? user.UserId : null,
            cancellationToken);
        return Accepted(job);
    }

    private static string ResolveContentType(string filePath)
    {
        return Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".mp4" => "video/mp4",
            ".ts" => "video/mp2t",
            ".xml" => "application/xml",
            ".json" => "application/json",
            ".txt" => "text/plain; charset=utf-8",
            _ => "application/octet-stream"
        };
    }
}
