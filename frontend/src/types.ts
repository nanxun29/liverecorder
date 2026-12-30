export interface AuthenticatedUser {
  userId: string;
  username: string;
  displayName: string;
  token: string;
  expiresAt: string;
}

export interface LoginResponse {
  token: string;
  expiresAt: string;
  user: AuthenticatedUser;
}

/** Public SSO information (never contains secrets). */
export interface OAuthProviderInfo {
  enabled: boolean;
  displayName: string;
  misconfigured: boolean;
  misconfiguredReason?: string | null;
  allowLocalPasswordLogin: boolean;
  deviceFlowEnabled: boolean;
  autoRedirect: boolean;
}

export interface OAuthSettings {
  enabled: boolean;
  displayName: string;
  authority: string;
  clientId: string;
  clientSecret: string;
  scopes: string;
  authorizeUrl: string;
  tokenUrl: string;
  userInfoUrl: string;
  endSessionUrl: string;
  externalBaseUrl: string;
  groupsClaim: string;
  allowedGroups: string[];
  subjectClaim: string;
  usernameClaim: string;
  displayNameClaim: string;
  emailClaim: string;
  autoProvisionUsers: boolean;
  allowLocalPasswordLogin: boolean;
  deviceFlowEnabled: boolean;
  autoRedirect: boolean;
  clockSkewSeconds: number;
}

export interface OAuthTestResult {
  success: boolean;
  message: string;
  issuer?: string | null;
  authorizeEndpoint?: string | null;
  tokenEndpoint?: string | null;
  userInfoEndpoint?: string | null;
  deviceAuthorizationEndpoint?: string | null;
  supportsIdToken: boolean;
  redirectUri?: string | null;
  warnings: string[];
}

export interface LiveRoom {
  id: string;
  platform: number;
  platformName: string;
  sourceUrl: string;
  roomId: string;
  normalizedUrl: string;
  title?: string;
  anchorName?: string;
  anchorId?: string;
  avatarUrl?: string;
  coverUrl?: string;
  remark?: string;
  isPinned: boolean;
  alias?: string;
  isPriority: boolean;
  pollingIntervalSecondsOverride?: number;
  originalLiveRoomUrl: string;
  overrides: LiveRoomSettingsOverrides;
  effectiveSettings: LiveRoomEffectiveSettings;
  isEnabled: boolean;
  availabilityStatus: number;
  currentRecordingState: number;
  lastAutoStartDecisionCode?: string;
  lastAutoStartDecisionSummary?: string;
  lastAutoStartDecisionDetail?: string;
  lastAutoStartDecisionAt?: string;
  lastCheckedAt?: string;
  createdAt: string;
  updatedAt: string;
}

export interface ImportLiveRoomsResult {
  totalCount: number;
  successCount: number;
  failedCount: number;
  createdCount: number;
  updatedCount: number;
  items: ImportLiveRoomItemResult[];
}

export interface ImportLiveRoomsRequest {
  content: string;
  platformOverride?: number | null;
  detectRoomMetadata: boolean;
  detectLiveStatus: boolean;
}

export interface ImportLiveRoomItemResult {
  lineNumber: number;
  rawLine: string;
  url?: string;
  anchorName?: string;
  success: boolean;
  created: boolean;
  errorMessage?: string;
  liveRoom?: LiveRoom;
}

export interface BatchLiveRoomsResult {
  requestedCount: number;
  successCount: number;
  failedCount: number;
  items: BatchLiveRoomItemResult[];
}

export interface BatchLiveRoomItemResult {
  liveRoomId: string;
  success: boolean;
  errorMessage?: string;
}

export interface LiveRoomSettingsOverrides {
  preferredQuality?: string | null;
  outputFormat?: number | null;
  saveMode?: number | null;
  recordingTemplate?: number | null;
  segmentDurationMinutes?: number | null;
  enableAutoReconnect?: boolean | null;
  reconnectDelayMaxSeconds?: number | null;
  readWriteTimeoutMilliseconds?: number | null;
  enableDanmakuRecording?: boolean | null;
  danmakuIncludeNonChatEvents?: boolean | null;
  danmakuMinPollIntervalMilliseconds?: number | null;
  danmakuRetryDelayMaxSeconds?: number | null;
}

export interface LiveRoomEffectiveSettings {
  preferredQuality: string;
  outputFormat: number;
  saveMode: number;
  recordingTemplate: number;
  segmentDurationMinutes: number;
  enableAutoReconnect: boolean;
  reconnectDelayMaxSeconds: number;
  readWriteTimeoutMilliseconds: number;
  enableDanmakuRecording: boolean;
  danmakuIncludeNonChatEvents: boolean;
  danmakuMinPollIntervalMilliseconds: number;
  danmakuRetryDelayMaxSeconds: number;
}

export interface UpdateLiveRoomMetadataRequest {
  remark?: string | null;
  isPinned: boolean;
  alias?: string | null;
  isPriority: boolean;
  pollingIntervalSecondsOverride?: number | null;
}

export interface RecordTask {
  id: string;
  liveRoomId: string;
  recordSessionId: string;
  segmentIndex: number;
  liveRoomTitle: string;
  platform: number;
  roomId: string;
  status: number;
  preferredQuality: string;
  outputFormat: number;
  streamUrl?: string;
  outputFilePath?: string;
  recorderProcessId?: number;
  errorMessage?: string;
  createdAt: string;
  startedAt?: string;
  endedAt?: string;
  durationSeconds?: number;
  isHiddenArtifactSource: boolean;
  mergedIntoRecordTaskId?: string;
  uploadStatus?: number;
  postProcessStage?: string;
  postProcessProgressPercent?: number;
  postProcessDetail?: string;
}

export interface RecordResult {
  id: string;
  filePath: string;
  fileSizeBytes?: number;
  durationSeconds?: number;
  danmakuFilePath?: string;
  danmakuMessageCount: number;
  finalStatus: number;
  errorMessage?: string;
  uploadStatus: number;
  lastUploadProvider?: string;
  remoteVideoPath?: string;
  remoteDanmakuPath?: string;
  lastUploadedAt?: string;
  uploadErrorMessage?: string;
  deletedLocalFilesAfterUpload: boolean;
  createdAt: string;
}

export interface RecordSession {
  id: string;
  liveRoomId: string;
  liveRoomTitle: string;
  anchorName?: string;
  platform: number;
  roomId: string;
  status: number;
  preferredQuality: string;
  outputFormat: number;
  saveMode: number;
  activeSegmentIndex: number;
  segmentCount: number;
  recorderProcessId?: number;
  errorMessage?: string;
  isRecovering: boolean;
  recoveryReason?: string;
  createdAt: string;
  startedAt?: string;
  endedAt?: string;
  totalFileSizeBytes: number;
  totalDanmakuMessageCount: number;
  uploadedSegmentCount: number;
  failedUploadSegmentCount: number;
  uploadingSegmentCount: number;
  tasks: RecordTask[];
}

export interface RecordSessionListResponse {
  items: RecordSession[];
  totalCount: number;
  skip: number;
  take: number;
  totalSessionCount: number;
  activeSessionCount: number;
  totalTaskCount: number;
  totalDanmakuCount: number;
}

export interface SystemLog {
  id: string;
  level: number;
  category: string;
  message: string;
  detail?: string;
  liveRoomId?: string;
  recordSessionId?: string;
  recordTaskId?: string;
  createdAt: string;
}

export interface RecordTaskDetail {
  task: RecordTask;
  result?: RecordResult;
  logs: SystemLog[];
}

export interface DeleteCompletedRecordTasksResult {
  deletedTaskIds: string[];
  deletedFilePaths: string[];
  deletedDanmakuPaths: string[];
  deletedSessionIds: string[];
  warnings: string[];
}

export type CleanupOperationKind = "selected" | "conditional" | "empty" | "retention";

export type CleanupOperationStatus = "queued" | "running" | "completed" | "failed" | "cancelled";

export type CleanupVideoFileCondition = "any" | "allMissing" | "allPresent";

export interface CleanupOperation {
  id: string;
  kind: CleanupOperationKind;
  status: CleanupOperationStatus;
  deleteFiles: boolean;
  createdAt: string;
  startedAt?: string;
  completedAt?: string;
  totalSessionCount: number;
  processedSessionCount: number;
  deletedSessionCount: number;
  deletedTaskCount: number;
  deletedResultCount: number;
  deletedLogCount: number;
  deletedFileCount: number;
  deletedDanmakuFileCount: number;
  warnings: string[];
  errorMessage?: string;
  cancelRequestedAt?: string | null;
  canCancel?: boolean;
}

export interface DeleteConditionalSessionsRequest {
  videoFileCondition: CleanupVideoFileCondition;
  taskStatuses: number[];
  deleteFiles: boolean;
}

export interface RecordArtifactUploadItemResult {
  recordTaskId: string;
  success: boolean;
  message: string;
  provider?: string;
  remoteVideoPath?: string;
  remoteDanmakuPath?: string;
  deletedLocalFilesAfterUpload: boolean;
  uploadStatus?: number;
  progressPercent?: number;
  attemptCount: number;
  nextAttemptAt?: string;
}

export interface RecordArtifactUploadBatchResult {
  requestedCount: number;
  successCount: number;
  failedCount: number;
  items: RecordArtifactUploadItemResult[];
}

export interface UploadTaskItem {
  recordTaskId: string;
  recordSessionId: string;
  liveRoomId: string;
  liveRoomTitle: string;
  platform: number;
  roomId: string;
  segmentIndex: number;
  outputFormat: string;
  filePath?: string;
  fileSizeBytes?: number;
  danmakuFilePath?: string;
  uploadStatus: number;
  lastUploadProvider?: string;
  remoteVideoPath?: string;
  remoteDanmakuPath?: string;
  lastUploadedAt?: string;
  uploadErrorMessage?: string;
  deletedLocalFilesAfterUpload: boolean;
  createdAt: string;
  uploadProgressPercent?: number;
  uploadAttemptCount: number;
  nextUploadAttemptAt?: string;
  currentUploadArtifact?: string;
  externalUploadTaskId?: string;
}

export interface UploadTaskListResponse {
  items: UploadTaskItem[];
  totalCount: number;
  notUploadedCount: number;
  failedArtifactCount: number;
  succeededCount: number;
  failedCount: number;
  queuedCount: number;
  uploadingCount: number;
  waitingRetryCount: number;
  matchingRetryableCount: number;
  queueHealth: UploadQueueHealth;
}

export interface UploadQueueHealth {
  state: "Healthy" | "RateLimited" | "AuthenticationBlocked" | "Disabled" | string;
  isPaused: boolean;
  reason?: string;
  retryAt?: string;
  lastErrorAt?: string;
}

export interface ManualSegmentCompletedTriggerResult {
  recordTaskId: string;
  success: boolean;
  message: string;
}

export interface RecordPreviewTicket {
  url: string;
  expiresAt: string;
}

export interface RecordSessionDetail {
  session: RecordSession;
  timeline: RecordSessionTimeline;
  logs: SystemLog[];
}

export interface RecordSessionTimeline {
  anchorAt: string;
  totalDurationSeconds: number;
  segments: RecordSessionTimelineSegment[];
  events: RecordSessionTimelineEvent[];
  heatBuckets: RecordSessionHeatBucket[];
}

export interface RecordSessionTimelineSegment {
  recordTaskId: string;
  segmentIndex: number;
  status: number;
  startedAt: string;
  endedAt: string;
  offsetSeconds: number;
  durationSeconds: number;
  label?: string;
  detail?: string;
}

export interface RecordSessionTimelineEvent {
  id: string;
  layer: string;
  title: string;
  detail?: string;
  recordTaskId?: string;
  segmentIndex?: number;
  level?: number;
  occurredAt: string;
  offsetSeconds: number;
}

export interface RecordSessionHeatBucket {
  recordTaskId: string;
  segmentIndex: number;
  bucketStartedAt: string;
  offsetSeconds: number;
  durationSeconds: number;
  messageCount: number;
}

export interface DailyReviewReport {
  date: string;
  utcOffsetMinutes: number;
  windowStartUtc: string;
  windowEndUtc: string;
  summary: DailyReviewSummary;
  rooms: DailyReviewRoom[];
  highlights: DailyReviewSessionHighlight[];
  moments: DailyReviewMoment[];
}

export interface DailyReviewSummary {
  activeLiveRoomCount: number;
  sessionCount: number;
  segmentCount: number;
  totalDurationSeconds: number;
  warningCount: number;
  errorCount: number;
  totalDanmakuCount: number;
}

export interface DailyReviewRoom {
  liveRoomId: string;
  platformName: string;
  roomId: string;
  title?: string;
  anchorName?: string;
  sessionCount: number;
  segmentCount: number;
  totalDurationSeconds: number;
  warningCount: number;
  errorCount: number;
  danmakuCount: number;
}

export interface DailyReviewSessionHighlight {
  key: string;
  label: string;
  recordSessionId: string;
  liveRoomId: string;
  platformName: string;
  roomId: string;
  liveRoomTitle: string;
  anchorName?: string;
  status: number;
  segmentCount: number;
  durationSeconds: number;
  danmakuCount: number;
  warningCount: number;
  errorCount: number;
  startedAt?: string;
  endedAt?: string;
  summary?: string;
}

export interface DailyReviewMoment {
  liveRoomId: string;
  recordSessionId: string;
  recordTaskId: string;
  segmentIndex: number;
  platformName: string;
  roomId: string;
  liveRoomTitle: string;
  anchorName?: string;
  bucketStartedAt: string;
  bucketEndedAt: string;
  danmakuCount: number;
}

export interface PushDailyReviewRequest {
  date?: string | null;
  utcOffsetMinutes: number;
  channels: string[];
}

export interface DailyReviewPushChannelResult {
  channel: string;
  success: boolean;
  message: string;
}

export interface DailyReviewPushResult {
  date: string;
  results: DailyReviewPushChannelResult[];
}

export interface SystemSettings {
  ffmpegPath: string;
  outputRoot: string;
  outputDirectoryTemplate: string;
  outputFileNameTemplate: string;
  defaultQuality: string;
  defaultOutputFormat: number;
  saveMode: number;
  recordingTemplate: number;
  segmentDurationMinutes: number;
  maxConcurrentFfmpegTranscodeTasks: number;
  mp4FinalizeTimeoutMinutes: number;
  enableStorageGuard: boolean;
  pauseRecordingWhenFreeSpaceBelowMegabytes: number;
  resumeRecordingWhenFreeSpaceAboveMegabytes: number;
  storageGreenThresholdPercent: number;
  storageRedThresholdPercent: number;
  enableRetentionCleanup: boolean;
  retentionDays: number;
  retentionDeleteFiles: boolean;
  retentionRequireUploadSuccess: boolean;
  retentionVideoFileCondition: CleanupVideoFileCondition;
  retentionTaskStatuses: number[];
  enableAutoReconnect: boolean;
  reconnectDelayMaxSeconds: number;
  readWriteTimeoutMilliseconds: number;
  enableDanmakuRecording: boolean;
  danmakuIncludeNonChatEvents: boolean;
  danmakuMinPollIntervalMilliseconds: number;
  danmakuRetryDelayMaxSeconds: number;
  enableBackgroundPolling: boolean;
  autoStartRecordingOnLive: boolean;
  pollingIntervalSeconds: number;
  useAliasForStorage: boolean;
  enableFileUpload: boolean;
  enableAutoUpload: boolean;
  deleteLocalFilesAfterUpload: boolean;
  uploadTarget: number;
  platformRequestSettings: Record<string, PlatformRequestSettings>;
  webDavUpload: WebDavUploadSettings;
  s3Upload: S3UploadSettings;
  openListUpload: OpenListUploadSettings;
  enableEventScripts: boolean;
  enableLiveStartedScript: boolean;
  liveStartedScriptMode: string;
  liveStartedScriptPath: string;
  liveStartedScriptContent: string;
  enableLiveEndedScript: boolean;
  liveEndedScriptMode: string;
  liveEndedScriptPath: string;
  liveEndedScriptContent: string;
  enableSegmentCompletedScript: boolean;
  segmentCompletedScriptMode: string;
  segmentCompletedScriptPath: string;
  segmentCompletedScriptContent: string;
  eventScriptTimeoutSeconds: number;
  eventScriptRetryAttempts: number;
  eventScriptRetryDelaySeconds: number;
  enableEmailNotification: boolean;
  emailSmtpHost: string;
  emailSmtpPort: number;
  emailUseSsl: boolean;
  emailUsername: string;
  emailPassword: string;
  emailFromAddress: string;
  emailFromDisplayName: string;
  emailToAddresses: string;
  notifyOnLiveStarted: boolean;
  notifyOnException: boolean;
  emailLiveStartedSubjectTemplate: string;
  emailLiveStartedBodyTemplateHtml: string;
  emailExceptionSubjectTemplate: string;
  emailExceptionBodyTemplateHtml: string;
  enableWebhookNotification: boolean;
  webhookUrl: string;
  webhookHeaders: string;
  webhookTimeoutSeconds: number;
  notifyWebhookOnLiveStarted: boolean;
  notifyWebhookOnException: boolean;
  webhookBodyTemplate: string;
}

export interface PlatformProxySettings {
  enabled: boolean;
  proxyUrl: string;
}

export interface PlatformRequestSettings {
  proxy: PlatformProxySettings;
  userAgent: string;
  referer: string;
  cookie: string;
}

export interface PlatformOption {
  key: string;
  value: number;
  label: string;
}

export const platformOptionList: PlatformOption[] = [
  { key: "douyin", value: 1, label: "抖音" },
  { key: "bilibili", value: 2, label: "哔哩哔哩" },
  { key: "huya", value: 3, label: "虎牙" },
  { key: "douyu", value: 4, label: "斗鱼" },
  { key: "kuaishou", value: 5, label: "快手" },
  { key: "tiktok", value: 6, label: "TikTok" },
  { key: "xiaohongshu", value: 7, label: "小红书" },
  { key: "youtube", value: 8, label: "YouTube" },
  { key: "twitch", value: 9, label: "Twitch" },
  { key: "pandatv", value: 10, label: "PandaTV" },
  { key: "migu", value: 11, label: "咪咕" }
];

export function createDefaultPlatformRequestSettingsMap(): Record<string, PlatformRequestSettings> {
  const userAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/132.0.0.0 Safari/537.36 Edg/132.0.0.0";
  const referers: Record<string, string> = {
    douyin: "https://live.douyin.com/",
    bilibili: "https://live.bilibili.com/",
    huya: "https://www.huya.com/",
    douyu: "https://www.douyu.com/",
    kuaishou: "https://live.kuaishou.com/",
    tiktok: "https://www.tiktok.com/",
    xiaohongshu: "https://www.xiaohongshu.com/",
    youtube: "https://www.youtube.com/",
    twitch: "https://www.twitch.tv/",
    pandatv: "https://www.pandalive.co.kr/",
    migu: "https://www.miguvideo.com/"
  };

  return platformOptionList.reduce<Record<string, PlatformRequestSettings>>((accumulator, platform) => {
    accumulator[platform.key] = {
      proxy: {
        enabled: false,
        proxyUrl: ""
      },
      userAgent,
      referer: referers[platform.key] ?? "",
      cookie: ""
    };
    return accumulator;
  }, {});
}

export interface WebDavUploadSettings {
  endpoint: string;
  basePath: string;
  username: string;
  password: string;
}

export interface S3UploadSettings {
  endpoint: string;
  bucket: string;
  region: string;
  accessKey: string;
  secretKey: string;
  prefix: string;
  forcePathStyle: boolean;
}

export interface OpenListUploadSettings {
  baseUrl: string;
  username: string;
  password: string;
  basePath: string;
  sourcePath: string;
  destinationPath: string;
}

export interface OpenListConnectionTestResult {
  success: boolean;
  version?: string;
  message: string;
  sourcePath?: OpenListPathCheck;
  destinationPath?: OpenListPathCheck;
}

export interface OpenListPathCheck {
  path: string;
  success: boolean;
  canWrite: boolean;
  message: string;
}

export interface OpenListDirectoryItem {
  name: string;
  path: string;
}

export interface OpenListDirectoryListResult {
  path: string;
  canWrite: boolean;
  directories: OpenListDirectoryItem[];
}

export interface EventScriptTestResult {
  success: boolean;
  message: string;
  detail?: string;
  customLogOutput?: string;
}

export interface WebhookTestResult {
  success: boolean;
  message: string;
  detail?: string;
}

export interface RecoveryOverview {
  storage: StorageGuardStatus;
  liveRooms: RecoverableLiveRoom[];
  finalizations: RecoverableFinalization[];
  mergedArtifacts: MergedArtifactRecord[];
}

export interface MergedArtifactRecord {
  sourceRecordTaskId: string;
  recordSessionId: string;
  mergedIntoRecordTaskId?: string;
  sourceVideoPath?: string;
  mergedVideoPath?: string;
  recoveryDirectory?: string;
  manifestPath?: string;
  sourceDurationSeconds?: number;
  createdAt: string;
}

export interface StorageGuardStatus {
  isEnabled: boolean;
  isAvailable: boolean;
  hasEnoughSpace: boolean;
  checkedPath: string;
  volumeRoot: string;
  totalBytes: number;
  usedBytes: number;
  availableBytes: number;
  requiredBytes: number;
  usagePercent: number;
  freePercent: number;
  greenThresholdPercent: number;
  redThresholdPercent: number;
  tier: string;
  message: string;
}

export interface RecoverableLiveRoom {
  liveRoomId: string;
  platformName: string;
  roomId: string;
  title?: string;
  anchorName?: string;
  lastAutoStartDecisionCode?: string;
  lastAutoStartDecisionSummary?: string;
  lastAutoStartDecisionDetail?: string;
  lastAutoStartDecisionAt?: string;
  lastCheckedAt?: string;
}

export interface RecoverableFinalization {
  recordTaskId: string;
  recordSessionId: string;
  liveRoomId: string;
  liveRoomTitle: string;
  roomId: string;
  platformName: string;
  segmentIndex: number;
  status: number;
  outputFilePath?: string;
  reason?: string;
  createdAt: string;
  endedAt?: string;
}

export interface RecoveryActionResult {
  requestedCount: number;
  successCount: number;
  failedCount: number;
  messages: string[];
}

export interface RecordingFailureListResponse {
  items: RecordingFailureItem[];
  totalCount: number;
}

export interface RecordingFailureItem {
  recordTaskId: string;
  recordSessionId: string;
  liveRoomId: string;
  liveRoomTitle: string;
  roomId: string;
  platformName: string;
  segmentIndex: number;
  failureKind: string;
  failureLabel: string;
  recommendedAction: string;
  errorMessage?: string;
  filePath?: string;
  fileSizeBytes?: number;
  durationSeconds?: number;
  fileExists: boolean;
  canAccept: boolean;
  canRepair: boolean;
  canRetryRoom: boolean;
  isRepairing: boolean;
  createdAt: string;
}

export interface TranscodeTaskItem {
  task: RecordTask;
  result?: RecordResult;
  sourceFilePath?: string;
  canManualTranscode: boolean;
}

export interface MediaBrowserBreadcrumb {
  label: string;
  relativePath: string;
}

export interface MediaBrowserItem {
  name: string;
  relativePath: string;
  type: string;
  sizeBytes?: number;
  modifiedAt?: string;
  canTranscode: boolean;
  canPreview: boolean;
}

export interface MediaBrowserResponse {
  currentPath: string;
  parentPath?: string | null;
  breadcrumbs: MediaBrowserBreadcrumb[];
  items: MediaBrowserItem[];
}

export interface TranscodeMediaFileResult {
  success: boolean;
  message: string;
  sourcePath?: string;
  outputPath?: string;
}

export const availabilityLabelMap: Record<number, string> = {
  0: "未知",
  1: "未开播",
  2: "直播中"
};

export const currentRecordingStateLabelMap: Record<number, string> = {
  0: "未开播",
  1: "直播中",
  2: "录制中"
};

export const taskStatusLabelMap: Record<number, string> = {
  0: "待处理",
  1: "启动中",
  2: "录制中",
  3: "停止中",
  4: "已完成",
  5: "失败",
  6: "已停止",
  7: "处理中"
};

export const sessionStatusLabelMap = taskStatusLabelMap;

export const logLevelLabelMap: Record<number, string> = {
  0: "跟踪",
  1: "信息",
  2: "警告",
  3: "错误"
};

export const outputFormatLabelMap: Record<number, string> = {
  0: "MP4",
  1: "TS"
};

export const saveModeLabelMap: Record<number, string> = {
  0: "单文件",
  1: "分段"
};

export const recordingTemplateLabelMap: Record<number, string> = {
  0: "直接封装",
  1: "均衡 MP4",
  2: "归档 TS"
};

export const qualityDisplayLabelMap: Record<string, string> = {
  origin: "原画",
  FULL_HD: "超清",
  HD: "高清",
  SD: "标清"
};

export const qualityOptionList = [
  { value: "origin", label: qualityDisplayLabelMap.origin },
  { value: "FULL_HD", label: qualityDisplayLabelMap.FULL_HD },
  { value: "HD", label: qualityDisplayLabelMap.HD },
  { value: "SD", label: qualityDisplayLabelMap.SD }
] as const;

export function formatQualityLabel(value?: string | null) {
  if (!value) {
    return "--";
  }

  return qualityDisplayLabelMap[value] ?? value;
}

export const autoStartDecisionLabelMap: Record<string, string> = {
  started: "已启动",
  skipped_disabled: "已停用",
  skipped_storage: "存储不足",
  skipped_active_session: "已有活动会话",
  skipped_offline: "房间未开播",
  skipped_debounce: "触发防抖中",
  failed_startup: "启动失败",
  poll_failed_transient: "巡检临时失败",
  poll_failed: "巡检失败"
};

export const autoStartDecisionSummaryMap: Record<string, string> = {
  started: "自动开录已成功启动。",
  skipped_disabled: "直播间已停用，本次自动开录已跳过。",
  skipped_storage: "存储空间不满足录制要求，本次自动开录已跳过。",
  skipped_active_session: "已有活动录制会话，本次自动开录已跳过。",
  skipped_offline: "直播间当前未开播，本次自动开录已跳过。",
  skipped_debounce: "仍处于防抖等待时间，本次自动开录已跳过。",
  failed_startup: "录制进程启动失败。",
  poll_failed_transient: "直播状态巡检暂时失败，系统将自动重试。",
  poll_failed: "直播状态巡检失败。"
};

export function formatAutoStartDecisionSummary(code?: string, fallback?: string) {
  return (code && autoStartDecisionSummaryMap[code]) || fallback || "暂无自动开录摘要";
}

export const platformLabelMap: Record<number, string> = {
  0: "未知",
  1: "抖音",
  2: "哔哩哔哩",
  3: "虎牙",
  4: "斗鱼",
  5: "快手",
  6: "TikTok",
  7: "小红书",
  8: "YouTube",
  9: "Twitch",
  10: "PandaTV",
  11: "咪咕"
};

export const uploadStatusLabelMap: Record<number, string> = {
  0: "待上传",
  1: "已上传",
  2: "上传失败",
  3: "上传中",
  4: "排队中",
  5: "等待重试"
};

export interface DanmakuEvent {
  offsetSeconds: number;
  type: string;
  content: string;
  user?: string;
  userId?: string;
  color?: string;
  fontSize?: number;
  mode?: number;
  timestampMs?: number;
  giftName?: string;
  count?: number;
  raw?: string;
}

export interface DanmakuResponse {
  recordTaskId: string;
  segmentIndex: number;
  platform?: string;
  roomId?: string;
  liveRoomId?: string;
  recordSessionId: string;
  startedAt?: string;
  events: DanmakuEvent[];
}

export interface SessionDanmakuResponse {
  recordSessionId: string;
  tasks: DanmakuResponse[];
}

// Dashboard types
export interface DashboardData {
  activeRecordingCount: number;
  liveRoomCount: number;
  offlineRoomCount: number;
  totalRoomCount: number;
  todayRecordingSeconds: number;
  todayDataBytes: number;
  todayDanmakuCount: number;
  activeSessionCount: number;
  recentErrorCount: number;
  currentErrorCount: number;
  storageStatus: DashboardStorageStatus;
  recentSessions: DashboardRecentSession[];
  topRooms: DashboardTopRoom[];
  pendingTranscodeCount: number;
  pendingUploadCount: number;
  queuedDataBytes: number;
  oldestTranscodeUpdatedAt?: string | null;
  oldestUploadProgressAt?: string | null;
  stalledUploadCount: number;
  uploadCleanupFailureCount: number;
}

export interface DashboardStorageStatus {
  isEnabled: boolean;
  isAvailable: boolean;
  hasEnoughSpace: boolean;
  message: string;
  checkedPath: string;
  volumeRoot: string;
  totalBytes: number;
  usedBytes: number;
  availableBytes: number;
  requiredBytes: number;
  tier: string;
  usagePercent: number;
  freePercent: number;
  greenThresholdPercent: number;
  redThresholdPercent: number;
}

export interface DashboardRecentSession {
  id: string;
  liveRoomId: string;
  liveRoomTitle: string;
  platformName: string;
  segmentCount: number;
  status: number;
  startedAt?: string;
  durationSeconds?: number;
}

export interface DashboardTopRoom {
  liveRoomId: string;
  title?: string;
  anchorName?: string;
  platformName: string;
  roomId: string;
  sessionCount: number;
  totalDurationSeconds: number;
}

// Video metadata types
export interface VideoMetadata {
  durationSeconds?: number;
  width?: number;
  height?: number;
  videoCodec?: string;
  audioCodec?: string;
  frameRate?: number;
  bitRate?: number;
}

// Session playlist types
export interface SessionPlaylistSegment {
  recordTaskId: string;
  segmentIndex: number;
  previewTicketUrl: string;
  durationSeconds?: number;
}

export interface SessionPlaylist {
  recordSessionId: string;
  liveRoomTitle: string;
  segments: SessionPlaylistSegment[];
}

// Bandwidth types
export interface BandwidthSummary {
  totalTrafficMB: number;
  averageBitrateKbps: number;
  peakBitrateKbps: number;
}

export interface BandwidthTimeline {
  points: BandwidthPoint[];
}

export interface BandwidthPoint {
  timestamp: string;
  bytesDownloaded: number;
  bitrateKbps?: number;
}

// API Keys (third-party AI & automation access)
export type ApiKeyScope = 1 | 2 | 3;

export const apiKeyScopeLabelMap: Record<ApiKeyScope, string> = {
  1: "只读",
  2: "操作",
  3: "管理员"
};

export interface ApiKeyItem {
  id: string;
  name: string;
  keyPrefix: string;
  scope: ApiKeyScope;
  isEnabled: boolean;
  expiresAt?: string | null;
  lastUsedAt?: string | null;
  lastUsedIp?: string | null;
  createdAt: string;
}

export interface CreateApiKeyRequest {
  name: string;
  scope: ApiKeyScope;
  expiresInDays?: number | null;
}

export interface CreateApiKeyResponse {
  apiKey: ApiKeyItem;
  plaintextKey: string;
}

export interface UpdateApiKeyRequest {
  name?: string;
  scope?: ApiKeyScope;
  isEnabled?: boolean;
}

export interface MediaTicket {
  ticket: string;
  url: string;
  expiresAt: string;
}

export interface OrphanArtifactItem {
  relativePath: string;
  category: string;
  sizeBytes: number;
  lastModifiedAt: string;
}

export interface OrphanArtifactCategorySummary {
  category: string;
  count: number;
  totalBytes: number;
}

export interface OrphanArtifactScanResult {
  outputRoot: string;
  scannedAt: string;
  totalFileCount: number;
  totalBytes: number;
  emptyDirectoryCount: number;
  categories: OrphanArtifactCategorySummary[];
  items: OrphanArtifactItem[];
  truncated: boolean;
}

export interface OrphanArtifactCleanupRequest {
  categories?: string[];
  relativePaths?: string[];
  pruneEmptyDirectories?: boolean;
}

export interface OrphanArtifactCleanupResult {
  deletedFileCount: number;
  freedBytes: number;
  deletedDirectoryCount: number;
  warnings: string[];
}
