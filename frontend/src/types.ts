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
  overrides: LiveRoomSettingsOverrides;
  effectiveSettings: LiveRoomEffectiveSettings;
  isEnabled: boolean;
  availabilityStatus: number;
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
  createdAt: string;
}

export interface RecordSession {
  id: string;
  liveRoomId: string;
  liveRoomTitle: string;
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
  createdAt: string;
  startedAt?: string;
  endedAt?: string;
  totalFileSizeBytes: number;
  totalDanmakuMessageCount: number;
  tasks: RecordTask[];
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
  enableRetentionCleanup: boolean;
  retentionDays: number;
  retentionDeleteFiles: boolean;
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
  enableEventScripts: boolean;
  liveStartedScriptMode: string;
  liveStartedScriptPath: string;
  liveStartedScriptContent: string;
  liveEndedScriptMode: string;
  liveEndedScriptPath: string;
  liveEndedScriptContent: string;
  segmentCompletedScriptMode: string;
  segmentCompletedScriptPath: string;
  segmentCompletedScriptContent: string;
  eventScriptTimeoutSeconds: number;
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
  douyinUserAgent: string;
  douyinReferer: string;
  douyinCookie: string;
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

export interface RetentionCleanupResult {
  deletedSessionCount: number;
  deletedTaskCount: number;
  deletedResultCount: number;
  deletedLogCount: number;
  deletedFileCount: number;
  deletedDanmakuFileCount: number;
  warnings: string[];
}

export interface RecoveryOverview {
  storage: StorageGuardStatus;
  liveRooms: RecoverableLiveRoom[];
  finalizations: RecoverableFinalization[];
}

export interface StorageGuardStatus {
  isEnabled: boolean;
  hasEnoughSpace: boolean;
  checkedPath: string;
  availableBytes: number;
  requiredBytes: number;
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

export const availabilityLabelMap: Record<number, string> = {
  0: "Unknown",
  1: "Offline",
  2: "Live"
};

export const taskStatusLabelMap: Record<number, string> = {
  0: "Pending",
  1: "Starting",
  2: "Running",
  3: "Stopping",
  4: "Completed",
  5: "Failed",
  6: "Stopped",
  7: "Processing"
};

export const sessionStatusLabelMap = taskStatusLabelMap;

export const logLevelLabelMap: Record<number, string> = {
  0: "Trace",
  1: "Info",
  2: "Warning",
  3: "Error"
};

export const outputFormatLabelMap: Record<number, string> = {
  0: "MP4",
  1: "TS"
};

export const saveModeLabelMap: Record<number, string> = {
  0: "Single File",
  1: "Segmented"
};

export const recordingTemplateLabelMap: Record<number, string> = {
  0: "Stream Copy",
  1: "Balanced MP4",
  2: "Archive TS"
};

export const autoStartDecisionLabelMap: Record<string, string> = {
  started: "Started",
  skipped_disabled: "Disabled",
  skipped_storage: "Low Storage",
  skipped_active_session: "Active Session",
  skipped_offline: "Offline",
  failed_startup: "Startup Failed"
};

export const platformLabelMap: Record<number, string> = {
  0: "Unknown",
  1: "Douyin",
  2: "Bilibili",
  3: "Huya"
};
