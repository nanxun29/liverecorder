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
  logs: SystemLog[];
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
  douyinUserAgent: string;
  douyinReferer: string;
  douyinCookie: string;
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
