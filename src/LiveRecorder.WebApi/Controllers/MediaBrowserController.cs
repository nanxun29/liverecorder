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
        CancellationToken cancellationToken)
    {
        return Ok(await _mediaBrowserService.BrowseAsync(path, cancellationToken));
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
