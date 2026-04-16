using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Abstractions.Notifications;
using LiveRecorder.Application.Models.Settings;
using Microsoft.AspNetCore.Mvc;

namespace LiveRecorder.WebApi.Controllers;

[ApiController]
[Route("api/settings")]
public sealed class SettingsController : ControllerBase
{
    private readonly ISystemSettingsService _systemSettingsService;
    private readonly IEmailNotificationService _emailNotificationService;

    public SettingsController(
        ISystemSettingsService systemSettingsService,
        IEmailNotificationService emailNotificationService)
    {
        _systemSettingsService = systemSettingsService;
        _emailNotificationService = emailNotificationService;
    }

    [HttpGet]
    public async Task<ActionResult<SystemSettingsDto>> Get(CancellationToken cancellationToken) =>
        Ok(await _systemSettingsService.GetAsync(cancellationToken));

    [HttpPut]
    public async Task<ActionResult<SystemSettingsDto>> Update(
        [FromBody] UpdateSystemSettingsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await _systemSettingsService.UpdateAsync(request, cancellationToken));

    [HttpPost("test-email")]
    public async Task<IActionResult> SendTestEmail(
        [FromBody] SendTestEmailRequest request,
        CancellationToken cancellationToken)
    {
        await _emailNotificationService.SendTestAsync(request, cancellationToken);
        return NoContent();
    }
}
