using LiveRecorder.Application.Abstractions.Recording;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("media/record-tasks")]
public sealed class MediaController : ControllerBase
{
    private readonly IRecordMediaService _recordMediaService;

    public MediaController(IRecordMediaService recordMediaService)
    {
        _recordMediaService = recordMediaService;
    }

    [HttpGet("{ticket}")]
    public async Task<IActionResult> GetRecordTaskMedia(string ticket, CancellationToken cancellationToken)
    {
        var mediaFile = await _recordMediaService.ResolvePreviewAsync(ticket, cancellationToken);
        if (mediaFile is null)
        {
            return NotFound();
        }

        var stream = System.IO.File.OpenRead(mediaFile.FilePath);
        return new FileStreamResult(stream, mediaFile.ContentType)
        {
            EnableRangeProcessing = true
        };
    }
}
