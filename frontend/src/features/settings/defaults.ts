import type {
  CleanupVideoFileCondition,
  OAuthSettings,
  PlatformProxySettings,
  SystemSettings
} from '@/types'
import { createDefaultPlatformRequestSettingsMap } from '@/types'

export type ScriptEventType = 'live_started' | 'live_ended' | 'segment_completed'

export type SettingsFormModel = SystemSettings & {
  douyinProxy: PlatformProxySettings
  bilibiliProxy: PlatformProxySettings
  huyaProxy: PlatformProxySettings
  douyinUserAgent: string
  douyinReferer: string
  douyinCookie: string
}

export type SettingSection =
  | 'recording'
  | 'upload'
  | 'automation'
  | 'notifications'
  | 'platform'
  | 'account'
  | 'sso'
  | 'api-keys'

export const SETTING_SECTIONS: SettingSection[] = [
  'recording',
  'upload',
  'automation',
  'notifications',
  'platform',
  'account',
  'sso',
  'api-keys'
]

export function normalizeSettingSection(value: unknown): SettingSection {
  const section = String(value || 'recording') as SettingSection
  return SETTING_SECTIONS.includes(section) ? section : 'recording'
}

export function createDefaultSsoSettings(): OAuthSettings {
  return {
    enabled: false,
    displayName: '单点登录',
    authority: '',
    clientId: '',
    clientSecret: '',
    scopes: 'openid profile email',
    authorizeUrl: '',
    tokenUrl: '',
    userInfoUrl: '',
    endSessionUrl: '',
    externalBaseUrl: '',
    groupsClaim: 'groups,roles,realm_access.roles',
    allowedGroups: [],
    subjectClaim: 'sub',
    usernameClaim: 'preferred_username',
    displayNameClaim: 'name',
    emailClaim: 'email',
    autoProvisionUsers: true,
    allowLocalPasswordLogin: true,
    deviceFlowEnabled: true,
    autoRedirect: false,
    clockSkewSeconds: 300
  }
}

export function createDefaultSettingsForm(): SettingsFormModel {
  return {
    ffmpegPath: 'ffmpeg',
    outputRoot: 'records',
    outputDirectoryTemplate: '{platform}/{yyyy}/{MM}/{dd}/{anchor}',
    outputFileNameTemplate: '{HHmmss}_{quality}_{anchor}_{title}_{roomId}{segmentSuffix}',
    defaultQuality: 'origin',
    defaultOutputFormat: 0,
    saveMode: 0,
    recordingTemplate: 0,
    segmentDurationMinutes: 30,
    maxConcurrentFfmpegTranscodeTasks: 1,
    mp4FinalizeTimeoutMinutes: 60,
    enableStorageGuard: true,
    pauseRecordingWhenFreeSpaceBelowMegabytes: 1024,
    resumeRecordingWhenFreeSpaceAboveMegabytes: 4096,
    storageGreenThresholdPercent: 30,
    storageRedThresholdPercent: 10,
    enableRetentionCleanup: false,
    retentionDays: 30,
    retentionDeleteFiles: false,
    retentionRequireUploadSuccess: false,
    retentionVideoFileCondition: 'any',
    retentionTaskStatuses: [],
    enableAutoReconnect: true,
    reconnectDelayMaxSeconds: 5,
    readWriteTimeoutMilliseconds: 15000000,
    enableDanmakuRecording: true,
    danmakuIncludeNonChatEvents: true,
    danmakuMinPollIntervalMilliseconds: 1000,
    danmakuRetryDelayMaxSeconds: 15,
    enableBackgroundPolling: true,
    autoStartRecordingOnLive: true,
    pollingIntervalSeconds: 60,
    useAliasForStorage: false,
    enableFileUpload: false,
    enableAutoUpload: false,
    deleteLocalFilesAfterUpload: false,
    uploadTarget: 0,
    platformRequestSettings: createDefaultPlatformRequestSettingsMap(),
    douyinProxy: {
      enabled: false,
      proxyUrl: ''
    },
    bilibiliProxy: {
      enabled: false,
      proxyUrl: ''
    },
    huyaProxy: {
      enabled: false,
      proxyUrl: ''
    },
    webDavUpload: {
      endpoint: '',
      basePath: '',
      username: '',
      password: ''
    },
    s3Upload: {
      endpoint: '',
      bucket: '',
      region: '',
      accessKey: '',
      secretKey: '',
      prefix: '',
      forcePathStyle: false
    },
    openListUpload: {
      baseUrl: '',
      username: '',
      password: '',
      basePath: '',
      sourcePath: '',
      destinationPath: ''
    },
    enableEventScripts: false,
    enableLiveStartedScript: false,
    liveStartedScriptMode: 'path',
    liveStartedScriptPath: '',
    liveStartedScriptContent: '',
    enableLiveEndedScript: false,
    liveEndedScriptMode: 'path',
    liveEndedScriptPath: '',
    liveEndedScriptContent: '',
    enableSegmentCompletedScript: false,
    segmentCompletedScriptMode: 'path',
    segmentCompletedScriptPath: '',
    segmentCompletedScriptContent: '',
    eventScriptTimeoutSeconds: 60,
    eventScriptRetryAttempts: 3,
    eventScriptRetryDelaySeconds: 10,
    enableEmailNotification: false,
    emailSmtpHost: '',
    emailSmtpPort: 587,
    emailUseSsl: true,
    emailUsername: '',
    emailPassword: '',
    emailFromAddress: '',
    emailFromDisplayName: 'Live Recorder',
    emailToAddresses: '',
    notifyOnLiveStarted: true,
    notifyOnException: true,
    emailLiveStartedSubjectTemplate: '[{{appName}}] 直播已开始：{{anchor}} {{title}}（{{roomId}}）',
    emailLiveStartedBodyTemplateHtml: `<div style="font-family: 'Segoe UI', 'PingFang SC', sans-serif; color: #1f2937; line-height: 1.7;">
  <h2 style="margin: 0 0 16px; color: #3e5f7c;">直播已开始</h2>
  <p>监控的直播间现已开播。</p>
  <ul>
    <li><strong>平台：</strong> {{platform}}</li>
    <li><strong>房间号：</strong> {{roomId}}</li>
    <li><strong>标题：</strong> {{title}}</li>
    <li><strong>主播：</strong> {{anchor}}</li>
    <li><strong>检测时间（北京时间）：</strong> {{detectedAtUtc}}</li>
  </ul>
  <p><strong>直播地址：</strong> <a href="{{sourceUrl}}">{{sourceUrl}}</a></p>
  <div style="margin-top: 16px;">
    <strong>事件脚本输出：</strong>
  </div>
  <div style="margin-top: 8px; padding: 12px 14px; border-radius: 8px; background: #f5f5f5; white-space: pre-wrap;">{{eventScriptOutput}}</div>
</div>`,
    emailExceptionSubjectTemplate: '[{{appName}}] 录制异常：{{source}}',
    emailExceptionBodyTemplateHtml: `<div style="font-family: 'Segoe UI', 'PingFang SC', sans-serif; color: #1f2937; line-height: 1.7;">
  <h2 style="margin: 0 0 16px; color: #8b5e3c;">检测到录制异常</h2>
  <p>{{summary}}</p>
  <ul>
    <li><strong>来源：</strong> {{source}}</li>
    <li><strong>直播间 ID：</strong> {{liveRoomId}}</li>
    <li><strong>平台房间号：</strong> {{roomId}}</li>
    <li><strong>录制任务 ID：</strong> {{recordTaskId}}</li>
    <li><strong>任务状态：</strong> {{taskStatus}}</li>
    <li><strong>发生时间（北京时间）：</strong> {{occurredAtUtc}}</li>
  </ul>
  <div style="margin-top: 16px; padding: 12px 14px; border-radius: 8px; background: #f5f5f5; white-space: pre-wrap;">{{detail}}</div>
</div>`,
    enableWebhookNotification: false,
    webhookUrl: '',
    webhookHeaders: '',
    webhookTimeoutSeconds: 15,
    notifyWebhookOnLiveStarted: true,
    notifyWebhookOnException: true,
    webhookBodyTemplate: '',
    douyinUserAgent: '',
    douyinReferer: 'https://live.douyin.com/',
    douyinCookie: ''
  }
}

export const OUTPUT_TEMPLATE_TOKENS = [
  '{platform}',
  '{roomId}',
  '{anchor}',
  '{title}',
  '{quality}',
  '{yyyy}',
  '{MM}',
  '{dd}',
  '{HHmmss}',
  '{date}',
  '{time}',
  '{fileStem}',
  '{segmentSuffix}'
]

export interface TemplateTokenGroup {
  label: string
  tokens: string[]
}

export const EMAIL_TEMPLATE_TOKEN_GROUPS: TemplateTokenGroup[] = [
  {
    label: '基础与直播间',
    tokens: [
      '{{appName}}',
      '{{platform}}',
      '{{roomId}}',
      '{{title}}',
      '{{anchor}}',
      '{{avatarUrl}}',
      '{{coverUrl}}',
      '{{sourceUrl}}',
      '{{eventScriptOutput}}'
    ]
  },
  {
    label: '时间拆解（北京时间）',
    tokens: [
      '{{year}}',
      '{{month}}',
      '{{day}}',
      '{{hour}}',
      '{{minute}}',
      '{{second}}',
      '{{date}}',
      '{{time}}',
      '{{dateTime}}',
      '{{weekday}}',
      '{{unixTimestamp}}',
      '{{detectedAtUtc}}',
      '{{occurredAtUtc}}'
    ]
  },
  {
    label: '异常与录制任务',
    tokens: ['{{source}}', '{{summary}}', '{{detail}}', '{{liveRoomId}}', '{{recordTaskId}}', '{{taskStatus}}']
  }
]

export const EMAIL_TEMPLATE_TOKENS = EMAIL_TEMPLATE_TOKEN_GROUPS.flatMap((group) => group.tokens)

export const WEBHOOK_TEMPLATE_TOKEN_GROUPS: TemplateTokenGroup[] = [
  {
    label: '基础与直播间',
    tokens: [
      '{{appName}}',
      '{{eventType}}',
      '{{summary}}',
      '{{detail}}',
      '{{source}}',
      '{{liveRoom.id}}',
      '{{liveRoom.platform}}',
      '{{liveRoom.roomId}}',
      '{{liveRoom.title}}',
      '{{liveRoom.anchorName}}',
      '{{liveRoom.avatarUrl}}',
      '{{liveRoom.coverUrl}}',
      '{{liveRoom.sourceUrl}}',
      '{{eventScriptOutput}}'
    ]
  },
  {
    label: '时间拆解（北京时间，也支持 {{sentAt.year}} 等嵌套写法）',
    tokens: [
      '{{year}}',
      '{{month}}',
      '{{day}}',
      '{{hour}}',
      '{{minute}}',
      '{{second}}',
      '{{date}}',
      '{{time}}',
      '{{dateTime}}',
      '{{weekday}}',
      '{{unixTimestamp}}',
      '{{sentAt.iso}}',
      '{{sentAtUtc}}'
    ]
  },
  {
    label: '录制任务与日报',
    tokens: [
      '{{recordTask.id}}',
      '{{recordTask.recordSessionId}}',
      '{{recordTask.status}}',
      '{{recordTask.segmentIndex}}',
      '{{recordTask.outputFilePath}}',
      '{{report.date}}',
      '{{report.summary.activeLiveRoomCount}}',
      '{{report.summary.sessionCount}}',
      '{{report.summary.segmentCount}}',
      '{{report.summary.totalDurationSeconds}}',
      '{{report.summary.warningCount}}',
      '{{report.summary.errorCount}}',
      '{{report.summary.totalDanmakuCount}}'
    ]
  }
]

export const WEBHOOK_TEMPLATE_TOKENS = WEBHOOK_TEMPLATE_TOKEN_GROUPS.flatMap((group) => group.tokens)

export const EVENT_SCRIPT_MODE_OPTIONS = [
  { label: '路径', value: 'path' },
  { label: '脚本文本', value: 'inline' }
]

export const UPLOAD_TARGET_OPTIONS = [
  { label: '不上传', value: 0 },
  { label: 'WebDAV', value: 1 },
  { label: 'S3', value: 2 },
  { label: 'OpenList', value: 3 }
]

export const RETENTION_VIDEO_FILE_OPTIONS: Array<{
  label: string
  value: CleanupVideoFileCondition
}> = [
  { label: '任意文件状态', value: 'any' },
  { label: '视频文件全部缺失', value: 'allMissing' },
  { label: '视频文件全部存在', value: 'allPresent' }
]
