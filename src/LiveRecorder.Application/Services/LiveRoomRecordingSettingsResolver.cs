using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Models.LiveRooms;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Domain.Entities;

namespace LiveRecorder.Application.Services;

public sealed class LiveRoomRecordingSettingsResolver
{
    private readonly ISystemSettingsService _systemSettingsService;

    public LiveRoomRecordingSettingsResolver(ISystemSettingsService systemSettingsService)
    {
        _systemSettingsService = systemSettingsService;
    }

    public async Task<RecordingExecutionSettings> ResolveAsync(LiveRoom liveRoom, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(liveRoom);

        var systemSettings = await _systemSettingsService.GetAsync(cancellationToken);
        return Resolve(liveRoom, systemSettings);
    }

    public RecordingExecutionSettings Resolve(LiveRoom liveRoom, SystemSettingsDto systemSettings)
    {
        ArgumentNullException.ThrowIfNull(liveRoom);
        ArgumentNullException.ThrowIfNull(systemSettings);

        return new RecordingExecutionSettings(
            PreferredQuality: string.IsNullOrWhiteSpace(liveRoom.PreferredQualityOverride)
                ? systemSettings.DefaultQuality
                : liveRoom.PreferredQualityOverride.Trim(),
            OutputFormat: liveRoom.OutputFormatOverride ?? systemSettings.DefaultOutputFormat,
            SaveMode: liveRoom.SaveModeOverride ?? systemSettings.SaveMode,
            RecordingTemplate: liveRoom.RecordingTemplateOverride ?? systemSettings.RecordingTemplate,
            SegmentDurationMinutes: liveRoom.SegmentDurationMinutesOverride ?? systemSettings.SegmentDurationMinutes,
            EnableAutoReconnect: liveRoom.EnableAutoReconnectOverride ?? systemSettings.EnableAutoReconnect,
            ReconnectDelayMaxSeconds: liveRoom.ReconnectDelayMaxSecondsOverride ?? systemSettings.ReconnectDelayMaxSeconds,
            ReadWriteTimeoutMilliseconds: liveRoom.ReadWriteTimeoutMillisecondsOverride ?? systemSettings.ReadWriteTimeoutMilliseconds,
            EnableDanmakuRecording: liveRoom.EnableDanmakuRecordingOverride ?? systemSettings.EnableDanmakuRecording,
            DanmakuIncludeNonChatEvents: liveRoom.DanmakuIncludeNonChatEventsOverride ?? systemSettings.DanmakuIncludeNonChatEvents,
            DanmakuMinPollIntervalMilliseconds: liveRoom.DanmakuMinPollIntervalMillisecondsOverride ?? systemSettings.DanmakuMinPollIntervalMilliseconds,
            DanmakuRetryDelayMaxSeconds: liveRoom.DanmakuRetryDelayMaxSecondsOverride ?? systemSettings.DanmakuRetryDelayMaxSeconds);
    }

    public LiveRoomSettingsOverridesDto BuildOverridesDto(LiveRoom liveRoom)
    {
        ArgumentNullException.ThrowIfNull(liveRoom);

        return new LiveRoomSettingsOverridesDto
        {
            PreferredQuality = liveRoom.PreferredQualityOverride,
            OutputFormat = liveRoom.OutputFormatOverride,
            SaveMode = liveRoom.SaveModeOverride,
            RecordingTemplate = liveRoom.RecordingTemplateOverride,
            SegmentDurationMinutes = liveRoom.SegmentDurationMinutesOverride,
            EnableAutoReconnect = liveRoom.EnableAutoReconnectOverride,
            ReconnectDelayMaxSeconds = liveRoom.ReconnectDelayMaxSecondsOverride,
            ReadWriteTimeoutMilliseconds = liveRoom.ReadWriteTimeoutMillisecondsOverride,
            EnableDanmakuRecording = liveRoom.EnableDanmakuRecordingOverride,
            DanmakuIncludeNonChatEvents = liveRoom.DanmakuIncludeNonChatEventsOverride,
            DanmakuMinPollIntervalMilliseconds = liveRoom.DanmakuMinPollIntervalMillisecondsOverride,
            DanmakuRetryDelayMaxSeconds = liveRoom.DanmakuRetryDelayMaxSecondsOverride
        };
    }

    public LiveRoomEffectiveSettingsDto BuildEffectiveDto(RecordingExecutionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return new LiveRoomEffectiveSettingsDto
        {
            PreferredQuality = settings.PreferredQuality,
            OutputFormat = settings.OutputFormat,
            SaveMode = settings.SaveMode,
            RecordingTemplate = settings.RecordingTemplate,
            SegmentDurationMinutes = settings.SegmentDurationMinutes,
            EnableAutoReconnect = settings.EnableAutoReconnect,
            ReconnectDelayMaxSeconds = settings.ReconnectDelayMaxSeconds,
            ReadWriteTimeoutMilliseconds = settings.ReadWriteTimeoutMilliseconds,
            EnableDanmakuRecording = settings.EnableDanmakuRecording,
            DanmakuIncludeNonChatEvents = settings.DanmakuIncludeNonChatEvents,
            DanmakuMinPollIntervalMilliseconds = settings.DanmakuMinPollIntervalMilliseconds,
            DanmakuRetryDelayMaxSeconds = settings.DanmakuRetryDelayMaxSeconds
        };
    }
}
