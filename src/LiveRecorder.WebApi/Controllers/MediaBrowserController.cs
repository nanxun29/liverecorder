using LiveRecorder.Application.Models.Media;
using LiveRecorder.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/media")]
public sealed class MediaBrowserController : ControllerBase
{
    private readonly MediaBrowserService _mediaBrowserService;

    public MediaBrowserController(MediaBrowserService mediaBrowserService)
    {
        _mediaBrowserService = mediaBrowserService;
    }

    [HttpGet("browser")]
    public async Task<ActionResult<MediaBrowserResponseDto>> Browse(
        [FromQuery] string? path,
        [FromQuery] bool includeMetadata = false,
        CancellationToken cancellationToken = default)
    {
        return Ok(await _mediaBrowserService.BrowseAsync(path, includeMetadata, cancellationToken));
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
            ? PhysicalFile(filePath, contentType, fileName)
            : PhysicalFile(filePath, contentType, enableRangeProcessing: contentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase));
    }

    [HttpGet("thumbnail")]
    public async Task<IActionResult> GetThumbnail(
        [FromQuery] string path,
        CancellationToken cancellationToken = default)
    {
        var filePath = await _mediaBrowserService.ResolveFilePathAsync(path, cancellationToken);
        // Build thumbnail path: the same way FfmpegVideoMetadataService does
        var settingsOutputRoot = filePath;
        // We need the output root. Use the service to resolve it.
        // Simpler approach: serve the thumbnail from the .thumbnails dir relative to the file
        var dirName = Path.GetDirectoryName(filePath);
        if (string.IsNullOrWhiteSpace(dirName))
        {
            return NotFound();
        }

        // Walk up to find output root by looking for .thumbnails directory
        var currentDir = dirName;
        string? thumbDir = null;
        while (currentDir is not null && Directory.Exists(currentDir))
        {
            var candidate = Path.Combine(currentDir, ".thumbnails");
            if (Directory.Exists(candidate))
            {
                thumbDir = candidate;
                break;
            }

            var parent = Directory.GetParent(currentDir);
            currentDir = parent?.FullName;
        }

        if (string.IsNullOrWhiteSpace(thumbDir))
        {
            return NotFound();
        }

        // Find the thumbnail file matching the relative path pattern
        var relativePath = path.Replace('\\', '/').TrimStart('/').Replace('/', '_');
        var thumbPath = Path.Combine(thumbDir, $"{relativePath}.jpg");

        if (!System.IO.File.Exists(thumbPath))
        {
            return NotFound();
        }

        return PhysicalFile(thumbPath, "image/jpeg");
    }

    [HttpPost("transcode-file")]
    public async Task<ActionResult<TranscodeMediaFileResultDto>> TranscodeFile(
        [FromBody] TranscodeMediaFileRequest request,
        CancellationToken cancellationToken)
    {
        return Ok(await _mediaBrowserService.TranscodeFileAsync(request, cancellationToken));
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
