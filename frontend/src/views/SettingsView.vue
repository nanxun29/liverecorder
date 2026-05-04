<script setup lang="ts">
import { computed, onMounted, reactive, ref } from "vue";
import { ElMessage } from "element-plus";
import apiClient, { getApiErrorMessage } from "@/api/client";
import type {
  EventScriptTestResult,
  RetentionCleanupResult,
  SystemSettings,
  WebhookTestResult
} from "@/types";
import { outputFormatLabelMap, qualityOptionList, recordingTemplateLabelMap, saveModeLabelMap } from "@/types";
import { useAuthStore } from "@/stores/auth";
import { useViewport } from "@/composables/useViewport";
import { useUiPreferences } from "@/composables/useUiPreferences";

type ScriptEventType = "live_started" | "live_ended" | "segment_completed";

const authStore = useAuthStore();
const { isMobile } = useViewport();
const { sidebarCollapsed } = useUiPreferences();

const loading = ref(false);
const saving = ref(false);
const changingPassword = ref(false);
const testingEmail = ref(false);
const testingWebhook = ref(false);
const runningRetentionCleanup = ref(false);
const exportingSettings = ref(false);
const importingSettings = ref(false);
const settingsImportInput = ref<HTMLInputElement | null>(null);
const scriptTesting = reactive<Record<ScriptEventType, boolean>>({
  live_started: false,
  live_ended: false,
  segment_completed: false
});
const scriptTestResults = reactive<Record<ScriptEventType, EventScriptTestResult | null>>({
  live_started: null,
  live_ended: null,
  segment_completed: null
});
const webhookTestResult = ref<WebhookTestResult | null>(null);
const retentionCleanupResult = ref<RetentionCleanupResult | null>(null);
const loadError = ref("");
const activeSettingTab = ref("recording");
const qualitySupportHint = "抖音和 Bilibili 支持按画质选流；虎牙暂未实现。若目标档位不可用，平台会自动回退到最接近的可用画质。";
const qualityOptions = qualityOptionList;

const savebarStyle = computed(() => {
  if (isMobile.value) {
    return {
      left: "16px",
      right: "16px",
      bottom: "12px"
    };
  }

  return {
    left: sidebarCollapsed.value ? "120px" : "304px",
    right: "28px",
    bottom: "18px"
  };
});

const form = reactive<SystemSettings>({
  ffmpegPath: "ffmpeg",
  outputRoot: "records",
  outputDirectoryTemplate: "{platform}/{yyyy}/{MM}/{dd}/{anchor}",
  outputFileNameTemplate: "{HHmmss}_{quality}_{anchor}_{title}_{roomId}{segmentSuffix}",
  defaultQuality: "origin",
  defaultOutputFormat: 0,
  saveMode: 0,
  recordingTemplate: 0,
  segmentDurationMinutes: 30,
  maxConcurrentFfmpegTranscodeTasks: 1,
  mp4FinalizeTimeoutMinutes: 60,
  enableStorageGuard: true,
  pauseRecordingWhenFreeSpaceBelowMegabytes: 1024,
  resumeRecordingWhenFreeSpaceAboveMegabytes: 4096,
  enableRetentionCleanup: false,
  retentionDays: 30,
  retentionDeleteFiles: false,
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
  douyinProxy: {
    enabled: false,
    proxyUrl: ""
  },
  bilibiliProxy: {
    enabled: false,
    proxyUrl: ""
  },
  huyaProxy: {
    enabled: false,
    proxyUrl: ""
  },
  webDavUpload: {
    endpoint: "",
    basePath: "",
    username: "",
    password: ""
  },
  s3Upload: {
    endpoint: "",
    bucket: "",
    region: "",
    accessKey: "",
    secretKey: "",
    prefix: "",
    forcePathStyle: false
  },
  enableEventScripts: false,
  enableLiveStartedScript: false,
  liveStartedScriptMode: "path",
  liveStartedScriptPath: "",
  liveStartedScriptContent: "",
  enableLiveEndedScript: false,
  liveEndedScriptMode: "path",
  liveEndedScriptPath: "",
  liveEndedScriptContent: "",
  enableSegmentCompletedScript: false,
  segmentCompletedScriptMode: "path",
  segmentCompletedScriptPath: "",
  segmentCompletedScriptContent: "",
  eventScriptTimeoutSeconds: 60,
  enableEmailNotification: false,
  emailSmtpHost: "",
  emailSmtpPort: 587,
  emailUseSsl: true,
  emailUsername: "",
  emailPassword: "",
  emailFromAddress: "",
  emailFromDisplayName: "Live Recorder",
  emailToAddresses: "",
  notifyOnLiveStarted: true,
  notifyOnException: true,
  emailLiveStartedSubjectTemplate: "[{{appName}}] Live started: {{anchor}} {{title}} ({{roomId}})",
  emailLiveStartedBodyTemplateHtml: `<div style="font-family: 'Segoe UI', 'PingFang SC', sans-serif; color: #1f2937; line-height: 1.7;">
  <h2 style="margin: 0 0 16px; color: #3e5f7c;">Live started</h2>
  <p>The monitored live room is now online.</p>
  <ul>
    <li><strong>Platform:</strong> {{platform}}</li>
    <li><strong>Room ID:</strong> {{roomId}}</li>
    <li><strong>Title:</strong> {{title}}</li>
    <li><strong>Anchor:</strong> {{anchor}}</li>
    <li><strong>Detected At (Beijing Time):</strong> {{detectedAtUtc}}</li>
  </ul>
  <p><strong>Source URL:</strong> <a href="{{sourceUrl}}">{{sourceUrl}}</a></p>
</div>`,
  emailExceptionSubjectTemplate: "[{{appName}}] Exception: {{source}}",
  emailExceptionBodyTemplateHtml: `<div style="font-family: 'Segoe UI', 'PingFang SC', sans-serif; color: #1f2937; line-height: 1.7;">
  <h2 style="margin: 0 0 16px; color: #8b5e3c;">Exception detected</h2>
  <p>{{summary}}</p>
  <ul>
    <li><strong>Source:</strong> {{source}}</li>
    <li><strong>Live Room ID:</strong> {{liveRoomId}}</li>
    <li><strong>Room ID:</strong> {{roomId}}</li>
    <li><strong>Record Task ID:</strong> {{recordTaskId}}</li>
    <li><strong>Task Status:</strong> {{taskStatus}}</li>
    <li><strong>Occurred At (Beijing Time):</strong> {{occurredAtUtc}}</li>
  </ul>
  <div style="margin-top: 16px; padding: 12px 14px; border-radius: 8px; background: #f5f5f5; white-space: pre-wrap;">{{detail}}</div>
</div>`,
  enableWebhookNotification: false,
  webhookUrl: "",
  webhookHeaders: "",
  webhookTimeoutSeconds: 15,
  notifyWebhookOnLiveStarted: true,
  notifyWebhookOnException: true,
  webhookBodyTemplate: "",
  douyinUserAgent: "",
  douyinReferer: "https://live.douyin.com/",
  douyinCookie: ""
});

const outputTemplateTokens = [
  "{platform}",
  "{roomId}",
  "{anchor}",
  "{title}",
  "{quality}",
  "{yyyy}",
  "{MM}",
  "{dd}",
  "{HHmmss}",
  "{date}",
  "{time}",
  "{fileStem}",
  "{segmentSuffix}"
];

const emailTemplateTokens = [
  "{{appName}}",
  "{{platform}}",
  "{{roomId}}",
  "{{title}}",
  "{{anchor}}",
  "{{sourceUrl}}",
  "{{detectedAtUtc}}",
  "{{source}}",
  "{{summary}}",
  "{{detail}}",
  "{{liveRoomId}}",
  "{{recordTaskId}}",
  "{{taskStatus}}",
  "{{occurredAtUtc}}"
];

const webhookTemplateTokens = [
  "{{appName}}",
  "{{eventType}}",
  "{{sentAtUtc}}",
  "{{summary}}",
  "{{detail}}",
  "{{source}}",
  "{{liveRoom.id}}",
  "{{liveRoom.platform}}",
  "{{liveRoom.roomId}}",
  "{{liveRoom.title}}",
  "{{liveRoom.anchorName}}",
  "{{liveRoom.sourceUrl}}",
  "{{recordTask.id}}",
  "{{recordTask.recordSessionId}}",
  "{{recordTask.status}}",
  "{{recordTask.segmentIndex}}",
  "{{recordTask.outputFilePath}}",
  "{{report.date}}",
  "{{report.summary.activeLiveRoomCount}}",
  "{{report.summary.sessionCount}}",
  "{{report.summary.segmentCount}}",
  "{{report.summary.totalDurationSeconds}}",
  "{{report.summary.warningCount}}",
  "{{report.summary.errorCount}}",
  "{{report.summary.totalDanmakuCount}}"
];

const eventScriptEnvironmentExamples = [
  { name: "LIVE_RECORDER_EVENT", example: "segment_completed", scope: "全部事件" },
  { name: "LIVE_RECORDER_PLATFORM", example: "Douyin", scope: "全部事件" },
  { name: "LIVE_RECORDER_LIVE_ROOM_ID", example: "6f73a2f2-1d4c-4e7a-a9b1-3d29d54ed901", scope: "全部事件" },
  { name: "LIVE_RECORDER_ROOM_ID", example: "676493068539", scope: "全部事件" },
  { name: "LIVE_RECORDER_TITLE", example: "今晚划水聊天", scope: "全部事件" },
  { name: "LIVE_RECORDER_ANCHOR", example: "布莱克🌊", scope: "全部事件" },
  { name: "LIVE_RECORDER_SOURCE_URL", example: "https://live.douyin.com/676493068539", scope: "全部事件" },
  { name: "LIVE_RECORDER_OCCURRED_AT_UTC", example: "2026-04-25T20:34:56.7890000+08:00", scope: "全部事件" },
  {
    name: "LIVE_RECORDER_SCRIPT_LOG_PATH",
    example: "/tmp/live-recorder-script-log-7a13c2c5e5cd4f2d8ec2c3b2d5f3f1aa.txt",
    scope: "全部事件"
  },
  { name: "LIVE_RECORDER_RECORD_SESSION_ID", example: "8e2e9c64-b8f6-4d15-b6cb-1d4ce0adab77", scope: "仅分片完成" },
  { name: "LIVE_RECORDER_RECORD_TASK_ID", example: "2a4810a2-7ef4-4a22-90d4-0211b90cc54c", scope: "仅分片完成" },
  { name: "LIVE_RECORDER_SEGMENT_INDEX", example: "1", scope: "仅分片完成" },
  {
    name: "LIVE_RECORDER_SEGMENT_FILE_PATH",
    example: "/app/records/Douyin/布莱克🌊/2026-04-25/203000_今晚划水聊天__00001.mp4",
    scope: "仅分片完成"
  },
  {
    name: "LIVE_RECORDER_DANMAKU_FILE_PATH",
    example: "/app/records/Douyin/布莱克🌊/2026-04-25/203000_今晚划水聊天__00001.xml",
    scope: "仅分片完成"
  },
  { name: "LIVE_RECORDER_DURATION_SECONDS", example: "2185.1", scope: "仅分片完成" },
  { name: "LIVE_RECORDER_FILE_SIZE_BYTES", example: "734003200", scope: "仅分片完成" },
  { name: "LIVE_RECORDER_TASK_STATUS", example: "Completed", scope: "仅分片完成" },
  { name: "LIVE_RECORDER_SESSION_STATUS", example: "Running", scope: "仅分片完成" }
];

const eventScriptModeOptions = [
  { label: "路径", value: "path" },
  { label: "脚本文本", value: "inline" }
];

const uploadTargetOptions = [
  { label: "不上传", value: 0 },
  { label: "WebDAV", value: 1 },
  { label: "S3", value: 2 }
];

const canSendTestEmail = computed(() =>
  Boolean(form.emailSmtpHost.trim() && form.emailFromAddress.trim() && form.emailToAddresses.trim())
);

const canSendTestWebhook = computed(() => Boolean(form.webhookUrl.trim()));

const segmentedExamplePath = computed(() => {
  const extension = form.defaultOutputFormat === 1 ? "ts" : "mp4";
  return `Douyin/2026/04/15/主播名/221530_origin_主播名_直播标题_123456789_00001.${extension}`;
});

const nestedSegmentedExamplePath = computed(() => {
  const extension = form.defaultOutputFormat === 1 ? "ts" : "mp4";
  return `Douyin/origin/2026/04/15/主播名/221530_origin_主播名_直播标题_123456789/221530_origin_主播名_直播标题_123456789_00001.${extension}`;
});

async function loadSettings() {
  loading.value = true;
  loadError.value = "";

  try {
    const { data } = await apiClient.get<SystemSettings>("/settings");
    Object.assign(form, data);
  } catch (error) {
    loadError.value = getApiErrorMessage(error, "系统设置加载失败，请稍后重试。");
  } finally {
    loading.value = false;
  }
}

const pwdForm = reactive({
  currentPassword: "",
  newPassword: "",
  confirmPassword: ""
});

const pwdRules = {
  currentPassword: [{ required: true, message: "请输入当前密码", trigger: "blur" }],
  newPassword: [
    { required: true, message: "请输入新密码", trigger: "blur" },
    { min: 6, message: "新密码长度不能少于 6 位", trigger: "blur" }
  ],
  confirmPassword: [
    { required: true, message: "请再次输入新密码", trigger: "blur" },
    {
      validator: (_rule: unknown, value: string, callback: (error?: Error) => void) => {
        if (value !== pwdForm.newPassword) {
          callback(new Error("两次输入的密码不一致"));
        } else {
          callback();
        }
      },
      trigger: "blur"
    }
  ]
};

const pwdFormRef = ref<InstanceType<typeof import("element-plus").ElForm> | null>(null);

async function changePassword() {
  const valid = await pwdFormRef.value?.validate().catch(() => false);
  if (!valid) return;

  changingPassword.value = true;
  try {
    await authStore.changePassword(pwdForm.currentPassword, pwdForm.newPassword);
    ElMessage.success("密码已修改，请妥善保管新密码。");
    pwdForm.currentPassword = "";
    pwdForm.newPassword = "";
    pwdForm.confirmPassword = "";
    pwdFormRef.value?.resetFields();
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "密码修改失败，请稍后重试。"));
  } finally {
    changingPassword.value = false;
  }
}

async function saveSettings() {
  saving.value = true;

  try {
    const { data } = await apiClient.put<SystemSettings>("/settings", form);
    Object.assign(form, data);
    ElMessage.success("设置已保存");
  } finally {
    saving.value = false;
  }
}

async function sendTestEmail() {
  testingEmail.value = true;

  try {
    await apiClient.post("/settings/test-email", {
      emailSmtpHost: form.emailSmtpHost,
      emailSmtpPort: form.emailSmtpPort,
      emailUseSsl: form.emailUseSsl,
      emailUsername: form.emailUsername,
      emailPassword: form.emailPassword,
      emailFromAddress: form.emailFromAddress,
      emailFromDisplayName: form.emailFromDisplayName,
      emailToAddresses: form.emailToAddresses,
      emailLiveStartedSubjectTemplate: form.emailLiveStartedSubjectTemplate,
      emailLiveStartedBodyTemplateHtml: form.emailLiveStartedBodyTemplateHtml,
      emailExceptionSubjectTemplate: form.emailExceptionSubjectTemplate,
      emailExceptionBodyTemplateHtml: form.emailExceptionBodyTemplateHtml
    });

    ElMessage.success("测试邮件已发送，请检查收件箱");
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "测试邮件发送失败"));
  } finally {
    testingEmail.value = false;
  }
}

async function testEventScript(eventType: ScriptEventType) {
  scriptTesting[eventType] = true;

  try {
    const { data } = await apiClient.post<EventScriptTestResult>("/settings/test-event-script", buildScriptTestRequest(eventType));
    scriptTestResults[eventType] = data;
    ElMessage[data.success ? "success" : "warning"](data.message);
  } catch (error) {
    const result: EventScriptTestResult = {
      success: false,
      message: getApiErrorMessage(error, "事件脚本测试失败")
    };
    scriptTestResults[eventType] = result;
    ElMessage.error(result.message);
  } finally {
    scriptTesting[eventType] = false;
  }
}

async function testWebhook() {
  testingWebhook.value = true;

  try {
    const { data } = await apiClient.post<WebhookTestResult>("/settings/test-webhook", {
      webhookUrl: form.webhookUrl,
      webhookHeaders: form.webhookHeaders,
      webhookTimeoutSeconds: form.webhookTimeoutSeconds,
      webhookBodyTemplate: form.webhookBodyTemplate
    });
    webhookTestResult.value = data;
    ElMessage[data.success ? "success" : "warning"](data.message);
  } catch (error) {
    const result: WebhookTestResult = {
      success: false,
      message: getApiErrorMessage(error, "Webhook 测试失败")
    };
    webhookTestResult.value = result;
    ElMessage.error(result.message);
  } finally {
    testingWebhook.value = false;
  }
}

async function runRetentionCleanup() {
  runningRetentionCleanup.value = true;

  try {
    const { data } = await apiClient.post<RetentionCleanupResult>("/settings/retention/run-now");
    retentionCleanupResult.value = data;
    ElMessage.success("保留清理已执行");
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "保留清理执行失败"));
  } finally {
    runningRetentionCleanup.value = false;
  }
}

async function exportSettingsBackup() {
  exportingSettings.value = true;

  try {
    const { data, headers } = await apiClient.get<Blob>("/settings/export", {
      responseType: "blob"
    });
    const blob = data instanceof Blob ? data : new Blob([data], { type: "application/json;charset=utf-8" });
    const downloadUrl = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = downloadUrl;
    link.download = parseDownloadFileName(headers["content-disposition"]) ?? `live-recorder-settings-${Date.now()}.json`;
    document.body.appendChild(link);
    link.click();
    link.remove();
    URL.revokeObjectURL(downloadUrl);
    ElMessage.success("系统设置备份已导出。");
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "系统设置导出失败"));
  } finally {
    exportingSettings.value = false;
  }
}

function triggerImportSettings() {
  settingsImportInput.value?.click();
}

async function importSettingsBackup(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  input.value = "";

  if (!file) {
    return;
  }

  importingSettings.value = true;

  try {
    const payload = JSON.parse(await file.text());
    const { data } = await apiClient.post<SystemSettings>("/settings/import", payload);
    Object.assign(form, data);
    ElMessage.success("系统设置已从备份导入。");
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "系统设置导入失败"));
  } finally {
    importingSettings.value = false;
  }
}

function buildScriptTestRequest(eventType: ScriptEventType) {
  if (eventType === "live_started") {
    return {
      eventType,
      scriptMode: form.liveStartedScriptMode,
      scriptPath: form.liveStartedScriptPath,
      scriptContent: form.liveStartedScriptContent,
      timeoutSeconds: form.eventScriptTimeoutSeconds
    };
  }

  if (eventType === "live_ended") {
    return {
      eventType,
      scriptMode: form.liveEndedScriptMode,
      scriptPath: form.liveEndedScriptPath,
      scriptContent: form.liveEndedScriptContent,
      timeoutSeconds: form.eventScriptTimeoutSeconds
    };
  }

  return {
    eventType,
    scriptMode: form.segmentCompletedScriptMode,
    scriptPath: form.segmentCompletedScriptPath,
    scriptContent: form.segmentCompletedScriptContent,
    timeoutSeconds: form.eventScriptTimeoutSeconds
  };
}

function canTestScript(eventType: ScriptEventType) {
  if (eventType === "live_started") {
    return form.liveStartedScriptMode === "inline"
      ? Boolean(form.liveStartedScriptContent.trim())
      : Boolean(form.liveStartedScriptPath.trim());
  }

  if (eventType === "live_ended") {
    return form.liveEndedScriptMode === "inline"
      ? Boolean(form.liveEndedScriptContent.trim())
      : Boolean(form.liveEndedScriptPath.trim());
  }

  return form.segmentCompletedScriptMode === "inline"
    ? Boolean(form.segmentCompletedScriptContent.trim())
    : Boolean(form.segmentCompletedScriptPath.trim());
}

function scriptTestStateType(result?: EventScriptTestResult | null) {
  return result?.success ? "success" : "warning";
}

function parseDownloadFileName(contentDisposition?: string) {
  if (!contentDisposition) {
    return null;
  }

  const utf8Match = contentDisposition.match(/filename\*=UTF-8''([^;]+)/i);
  if (utf8Match?.[1]) {
    return decodeURIComponent(utf8Match[1]);
  }

  const plainMatch = contentDisposition.match(/filename=\"?([^\"]+)\"?/i);
  return plainMatch?.[1] ?? null;
}

onMounted(loadSettings);
</script>

<template>
  <div class="page-stack">
    <div class="page-header">
      <div>
        <h1 class="page-title">系统设置</h1>
        <p class="page-subtitle">
          录制、巡检、脚本、Webhook、邮件和保留清理都集中在这里。脚本测试、Webhook 测试和邮件测试都会直接使用当前表单值，不要求先保存。
        </p>
      </div>

      <div class="page-toolbar">
        <el-button :loading="exportingSettings" @click="exportSettingsBackup">导出配置</el-button>
        <el-button :loading="importingSettings" @click="triggerImportSettings">导入配置</el-button>
        <el-button type="primary" :loading="saving" @click="saveSettings">保存设置</el-button>
      </div>
    </div>

    <input
      ref="settingsImportInput"
      type="file"
      accept="application/json,.json"
      class="settings-import-input"
      @change="importSettingsBackup"
    />

    <el-alert v-if="loadError" class="page-error-alert" type="error" :closable="false" show-icon :title="loadError" />

    <div class="settings-grid" v-loading="loading">
      <el-tabs v-model="activeSettingTab" type="border-card" class="settings-tabs">
        <el-tab-pane label="录制" name="recording">
      <el-card class="surface-card settings-card" shadow="never">
        <h3 class="section-title">录制基础</h3>
        <p class="section-subtitle">默认清晰度、输出格式、分段时长、ffmpeg 模板和网络容错参数统一维护在这里。</p>

        <el-form label-position="top">
          <el-row :gutter="16">
            <el-col :span="12">
              <el-form-item label="ffmpeg 路径">
                <el-input v-model="form.ffmpegPath" />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="输出根目录">
                <el-input v-model="form.outputRoot" />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="默认清晰度">
                <el-select v-model="form.defaultQuality">
                  <el-option
                    v-for="option in qualityOptions"
                    :key="option.value"
                    :label="option.label"
                    :value="option.value"
                  />
                </el-select>
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="输出格式">
                <el-select v-model="form.defaultOutputFormat">
                  <el-option
                    v-for="(label, value) in outputFormatLabelMap"
                    :key="value"
                    :label="label"
                    :value="Number(value)"
                  />
                </el-select>
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="保存模式">
                <el-select v-model="form.saveMode">
                  <el-option
                    v-for="(label, value) in saveModeLabelMap"
                    :key="value"
                    :label="label"
                    :value="Number(value)"
                  />
                </el-select>
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="录制模板">
                <el-select v-model="form.recordingTemplate">
                  <el-option
                    v-for="(label, value) in recordingTemplateLabelMap"
                    :key="value"
                    :label="label"
                    :value="Number(value)"
                  />
                </el-select>
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="分段时长（分钟）">
                <el-input-number v-model="form.segmentDurationMinutes" :min="1" :max="720" />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="并发转码任务数">
                <el-input-number v-model="form.maxConcurrentFfmpegTranscodeTasks" :min="1" :max="16" />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="MP4 转码超时（分钟）">
                <el-input-number v-model="form.mp4FinalizeTimeoutMinutes" :min="1" :max="1440" />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="最大重连延迟（秒）">
                <el-input-number v-model="form.reconnectDelayMaxSeconds" :min="1" :max="300" />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="读写超时（毫秒）">
                <el-input-number v-model="form.readWriteTimeoutMilliseconds" :min="1000" :max="60000000" />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="启用 ffmpeg 自动重连">
                <el-switch v-model="form.enableAutoReconnect" />
              </el-form-item>
            </el-col>
          </el-row>
        </el-form>

        <div class="helper-panel">
          {{ qualitySupportHint }}
        </div>
      </el-card>

      <el-card class="surface-card settings-card" shadow="never">
        <h3 class="section-title">存储保护</h3>
        <p class="section-subtitle">低于暂停阈值时暂停录制和 MP4 转码，高于恢复阈值后后台会继续处理。</p>

        <el-form label-position="top">
          <el-row :gutter="16">
            <el-col :span="12">
              <el-form-item label="启用存储保护">
                <el-switch v-model="form.enableStorageGuard" />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="低于此空间暂停（MB）">
                <el-input-number
                  v-model="form.pauseRecordingWhenFreeSpaceBelowMegabytes"
                  :min="0"
                  :max="1048576"
                  :disabled="!form.enableStorageGuard"
                />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="高于此空间恢复（MB）">
                <el-input-number
                  v-model="form.resumeRecordingWhenFreeSpaceAboveMegabytes"
                  :min="0"
                  :max="1048576"
                  :disabled="!form.enableStorageGuard"
                />
              </el-form-item>
            </el-col>
          </el-row>
        </el-form>

        <div class="helper-panel">
          恢复阈值建议高于暂停阈值，避免磁盘空间在临界值附近反复抖动。MP4 转码会额外占用中间 TS 文件空间。
        </div>
      </el-card>

      <el-card class="surface-card settings-card" shadow="never">
        <h3 class="section-title">保留清理</h3>
        <p class="section-subtitle">统一按天数清理非活动会话、任务、结果和系统日志。可选同时删除视频与弹幕文件。</p>

        <el-form label-position="top">
          <el-row :gutter="16">
            <el-col :span="8">
              <el-form-item label="启用自动清理">
                <el-switch v-model="form.enableRetentionCleanup" />
              </el-form-item>
            </el-col>
            <el-col :span="8">
              <el-form-item label="保留天数">
                <el-input-number v-model="form.retentionDays" :min="1" :max="3650" />
              </el-form-item>
            </el-col>
            <el-col :span="8">
              <el-form-item label="删除磁盘文件">
                <el-switch v-model="form.retentionDeleteFiles" />
              </el-form-item>
            </el-col>
          </el-row>
        </el-form>

        <div class="action-strip">
          <div class="helper-text">立即执行会直接使用当前表单里的保留天数和是否删文件配置，不要求先保存。</div>
          <el-button :loading="runningRetentionCleanup" @click="runRetentionCleanup">立即执行一次清理</el-button>
        </div>

        <div v-if="retentionCleanupResult" class="test-result" :class="retentionCleanupResult.warnings.length ? 'test-result--warning' : 'test-result--success'">
          <div class="test-result__title">最近一次清理结果</div>
          <div class="test-result__meta">
            sessions={{ retentionCleanupResult.deletedSessionCount }} ·
            tasks={{ retentionCleanupResult.deletedTaskCount }} ·
            results={{ retentionCleanupResult.deletedResultCount }} ·
            logs={{ retentionCleanupResult.deletedLogCount }} ·
            files={{ retentionCleanupResult.deletedFileCount }} ·
            danmaku={{ retentionCleanupResult.deletedDanmakuFileCount }}
          </div>
          <ul v-if="retentionCleanupResult.warnings.length" class="test-result__list">
            <li v-for="warning in retentionCleanupResult.warnings" :key="warning">{{ warning }}</li>
          </ul>
        </div>
      </el-card>

      <el-card class="surface-card settings-card" shadow="never">
        <h3 class="section-title">弹幕录制</h3>
        <p class="section-subtitle">控制是否并行录制弹幕 XML、是否保留非聊天事件，以及轮询与重试节奏。</p>

        <el-form label-position="top">
          <el-row :gutter="16">
            <el-col :span="12">
              <el-form-item label="启用弹幕录制">
                <el-switch v-model="form.enableDanmakuRecording" />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="记录非聊天事件">
                <el-switch v-model="form.danmakuIncludeNonChatEvents" :disabled="!form.enableDanmakuRecording" />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="最小轮询间隔（毫秒）">
                <el-input-number
                  v-model="form.danmakuMinPollIntervalMilliseconds"
                  :min="100"
                  :max="60000"
                  :disabled="!form.enableDanmakuRecording"
                />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="最大重试退避（秒）">
                <el-input-number
                  v-model="form.danmakuRetryDelayMaxSeconds"
                  :min="1"
                  :max="300"
                  :disabled="!form.enableDanmakuRecording"
                />
              </el-form-item>
            </el-col>
          </el-row>
        </el-form>
      </el-card>

      <el-card class="surface-card settings-card settings-grid__full" shadow="never">
        <h3 class="section-title">路径模板</h3>
        <p class="section-subtitle">目录和文件名都支持变量。分段模式下是否额外拆目录，完全由模板自己决定。</p>

        <el-form label-position="top">
          <el-form-item label="目录模板">
            <el-input
              v-model="form.outputDirectoryTemplate"
              type="textarea"
              :rows="3"
              placeholder="{platform}/{yyyy}/{MM}/{dd}/{anchor}"
            />
          </el-form-item>

          <el-form-item label="文件名模板">
            <el-input
              v-model="form.outputFileNameTemplate"
              type="textarea"
              :rows="3"
              placeholder="{HHmmss}_{quality}_{anchor}_{title}_{roomId}{segmentSuffix}"
            />
          </el-form-item>
        </el-form>

        <div class="example-box">
          <div class="example-box__label">示例输出</div>
          <div class="monospace example-box__value">默认分段：{{ segmentedExamplePath }}</div>
          <div class="monospace example-box__value">目录模板含 {fileStem}：{{ nestedSegmentedExamplePath }}</div>
        </div>

        <div class="helper-panel">
          <code>{fileStem}</code> 只用于目录模板，表示按文件模板渲染后的基础名；<code>{segmentSuffix}</code> 只用于文件名模板，分段模式下会展开成 <code>_00001</code> 这类后缀，单文件模式下为空。
        </div>

        <div class="helper-panel">
          目录模板和文件名模板中的时间变量统一按北京时间（UTC+8）渲染，示例路径也按北京时间展示。
        </div>

        <div class="helper-panel">
          <code>{quality}</code> 输出稳定画质键，例如 <code>origin</code>、<code>FULL_HD</code>、<code>HD</code>、<code>SD</code>，适合放进目录名或文件名里做脚本处理。
        </div>

        <div class="token-list">
          <span v-for="token in outputTemplateTokens" :key="token" class="token-chip">{{ token }}</span>
        </div>
      </el-card>

        </el-tab-pane>
        <el-tab-pane label="巡检与上传" name="polling">

      <el-card class="surface-card settings-card" shadow="never">
        <h3 class="section-title">后台巡检</h3>
        <p class="section-subtitle">控制是否定时检查直播状态，并在发现开播后自动创建录制任务。</p>

        <el-form label-position="top">
          <el-row :gutter="16">
            <el-col :span="12">
              <el-form-item label="启用后台巡检">
                <el-switch v-model="form.enableBackgroundPolling" />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="检测到开播后自动录制">
                <el-switch v-model="form.autoStartRecordingOnLive" />
              </el-form-item>
            </el-col>
            <el-col :span="12">
              <el-form-item label="巡检间隔（秒）">
                <el-input-number v-model="form.pollingIntervalSeconds" :min="10" :max="3600" />
              </el-form-item>
            </el-col>
          </el-row>
        </el-form>
      </el-card>

      <el-card class="surface-card settings-card settings-grid__full" shadow="never">
        <h3 class="section-title">上传与归档</h3>
        <p class="section-subtitle">自动或手动把视频和对应弹幕 XML 上传到单一目标端，并按开关决定是否在成功后删除本地文件。</p>

        <el-form label-position="top">
          <el-row :gutter="16">
            <el-col :span="6">
              <el-form-item label="启用上传">
                <el-switch v-model="form.enableFileUpload" />
              </el-form-item>
            </el-col>
            <el-col :span="6">
              <el-form-item label="自动上传">
                <el-switch v-model="form.enableAutoUpload" :disabled="!form.enableFileUpload" />
              </el-form-item>
            </el-col>
            <el-col :span="6">
              <el-form-item label="上传后删本地">
                <el-switch v-model="form.deleteLocalFilesAfterUpload" :disabled="!form.enableFileUpload" />
              </el-form-item>
            </el-col>
            <el-col :span="6">
              <el-form-item label="别名用于目录">
                <el-switch v-model="form.useAliasForStorage" />
              </el-form-item>
            </el-col>
            <el-col :span="8">
              <el-form-item label="上传目标">
                <el-select v-model="form.uploadTarget" :disabled="!form.enableFileUpload">
                  <el-option
                    v-for="option in uploadTargetOptions"
                    :key="option.value"
                    :label="option.label"
                    :value="option.value"
                  />
                </el-select>
              </el-form-item>
            </el-col>
          </el-row>
        </el-form>

        <div v-if="form.enableFileUpload && form.uploadTarget === 1" class="template-section">
          <div class="template-section__header">
            <div>
              <h4 class="template-section__title">WebDAV 目标</h4>
              <p class="template-section__subtitle">按录制相对路径创建远端目录并上传视频与弹幕文件。</p>
            </div>
          </div>

          <el-form label-position="top">
            <el-row :gutter="16">
              <el-col :span="12">
                <el-form-item label="Endpoint">
                  <el-input v-model="form.webDavUpload.endpoint" placeholder="https://dav.example.com" />
                </el-form-item>
              </el-col>
              <el-col :span="12">
                <el-form-item label="基础路径">
                  <el-input v-model="form.webDavUpload.basePath" placeholder="/live-recorder" />
                </el-form-item>
              </el-col>
              <el-col :span="12">
                <el-form-item label="用户名">
                  <el-input v-model="form.webDavUpload.username" />
                </el-form-item>
              </el-col>
              <el-col :span="12">
                <el-form-item label="密码">
                  <el-input v-model="form.webDavUpload.password" type="password" show-password />
                </el-form-item>
              </el-col>
            </el-row>
          </el-form>
        </div>

        <div v-if="form.enableFileUpload && form.uploadTarget === 2" class="template-section">
          <div class="template-section__header">
            <div>
              <h4 class="template-section__title">S3 目标</h4>
              <p class="template-section__subtitle">支持自定义 Endpoint、Bucket、Region 和路径前缀，适合对象存储兼容服务。</p>
            </div>
          </div>

          <el-form label-position="top">
            <el-row :gutter="16">
              <el-col :span="12">
                <el-form-item label="Endpoint">
                  <el-input v-model="form.s3Upload.endpoint" placeholder="https://s3.example.com" />
                </el-form-item>
              </el-col>
              <el-col :span="12">
                <el-form-item label="Bucket">
                  <el-input v-model="form.s3Upload.bucket" />
                </el-form-item>
              </el-col>
              <el-col :span="12">
                <el-form-item label="Region">
                  <el-input v-model="form.s3Upload.region" placeholder="auto / us-east-1" />
                </el-form-item>
              </el-col>
              <el-col :span="12">
                <el-form-item label="前缀">
                  <el-input v-model="form.s3Upload.prefix" placeholder="live-recorder/" />
                </el-form-item>
              </el-col>
              <el-col :span="12">
                <el-form-item label="Access Key">
                  <el-input v-model="form.s3Upload.accessKey" />
                </el-form-item>
              </el-col>
              <el-col :span="12">
                <el-form-item label="Secret Key">
                  <el-input v-model="form.s3Upload.secretKey" type="password" show-password />
                </el-form-item>
              </el-col>
              <el-col :span="12">
                <el-form-item label="Force Path Style">
                  <el-switch v-model="form.s3Upload.forcePathStyle" />
                </el-form-item>
              </el-col>
            </el-row>
          </el-form>
        </div>

        <div class="helper-panel">
          自动上传固定处理“视频文件 + 对应弹幕 XML”。只有两者都上传成功并且你打开“上传后删本地”时，系统才会清理本地文件。
        </div>
      </el-card>

      <el-card class="surface-card settings-card settings-grid__full" shadow="never">
        <h3 class="section-title">平台代理</h3>
        <p class="section-subtitle">代理仅作用于平台状态查询、取流和平台侧请求，不影响邮件、Webhook 和文件上传。</p>

        <div class="event-script-grid">
          <div class="event-script-section">
            <div class="event-script-section__header">
              <div>
                <h4 class="event-script-section__title">Douyin</h4>
                <p class="event-script-section__subtitle">适合单独给抖音状态查询和取流请求走代理。</p>
              </div>
              <el-switch v-model="form.douyinProxy.enabled" />
            </div>
            <el-form-item label="代理地址">
              <el-input v-model="form.douyinProxy.proxyUrl" placeholder="http://127.0.0.1:7890" />
            </el-form-item>
          </div>

          <div class="event-script-section">
            <div class="event-script-section__header">
              <div>
                <h4 class="event-script-section__title">Bilibili</h4>
                <p class="event-script-section__subtitle">适合单独给 Bilibili 平台请求启用或关闭代理。</p>
              </div>
              <el-switch v-model="form.bilibiliProxy.enabled" />
            </div>
            <el-form-item label="代理地址">
              <el-input v-model="form.bilibiliProxy.proxyUrl" placeholder="http://127.0.0.1:7890" />
            </el-form-item>
          </div>

          <div class="event-script-section event-script-section--full">
            <div class="event-script-section__header">
              <div>
                <h4 class="event-script-section__title">Huya</h4>
                <p class="event-script-section__subtitle">虎牙平台单独配置，不会和其它平台共用代理状态。</p>
              </div>
              <el-switch v-model="form.huyaProxy.enabled" />
            </div>
            <el-form-item label="代理地址">
              <el-input v-model="form.huyaProxy.proxyUrl" placeholder="http://127.0.0.1:7890" />
            </el-form-item>
          </div>
        </div>
      </el-card>

        </el-tab-pane>
        <el-tab-pane label="事件脚本" name="scripts">

      <el-card class="surface-card settings-card settings-grid__full" shadow="never">
        <h3 class="section-title">事件脚本</h3>
        <p class="section-subtitle">
          开播、下播、分片完成时都可以执行脚本。脚本支持路径模式和直接填写文本模式；测试按钮会直接用当前表单值执行，不要求先保存。
        </p>

        <el-form label-position="top">
          <el-row :gutter="16">
            <el-col :span="8">
              <el-form-item label="启用事件脚本">
                <el-switch v-model="form.enableEventScripts" />
              </el-form-item>
            </el-col>
            <el-col :span="8">
              <el-form-item label="脚本超时（秒）">
                <el-input-number v-model="form.eventScriptTimeoutSeconds" :min="1" :max="3600" />
              </el-form-item>
            </el-col>
          </el-row>
        </el-form>

        <div class="event-script-grid">
          <div class="event-script-section">
            <div class="event-script-section__header">
              <div>
                <h4 class="event-script-section__title">开播</h4>
                <p class="event-script-section__subtitle">房间首次进入在线状态时触发。</p>
              </div>
              <div class="event-script-section__actions">
                <el-switch v-model="form.enableLiveStartedScript" inline-prompt active-text="开" inactive-text="关" />
                <el-radio-group v-model="form.liveStartedScriptMode" size="small">
                  <el-radio-button
                    v-for="option in eventScriptModeOptions"
                    :key="`live-started-${option.value}`"
                    :label="option.value"
                  >
                    {{ option.label }}
                  </el-radio-button>
                </el-radio-group>
                <el-button
                  size="small"
                  type="primary"
                  :loading="scriptTesting.live_started"
                  :disabled="!canTestScript('live_started')"
                  @click="testEventScript('live_started')"
                >
                  测试脚本
                </el-button>
              </div>
            </div>
            <el-form-item v-if="form.liveStartedScriptMode === 'path'" label="脚本路径">
              <el-input v-model="form.liveStartedScriptPath" placeholder="/app/scripts/live-started.sh" />
            </el-form-item>
            <el-form-item v-else label="脚本文本">
              <el-input
                v-model="form.liveStartedScriptContent"
                type="textarea"
                :rows="6"
                placeholder='echo "started: $LIVE_RECORDER_ROOM_ID"'
              />
            </el-form-item>
            <div
              v-if="scriptTestResults.live_started"
              class="test-result"
              :class="`test-result--${scriptTestStateType(scriptTestResults.live_started)}`"
            >
              <div class="test-result__title">{{ scriptTestResults.live_started?.message }}</div>
              <div v-if="scriptTestResults.live_started?.detail" class="test-result__detail">
                {{ scriptTestResults.live_started?.detail }}
              </div>
              <div v-if="scriptTestResults.live_started?.customLogOutput" class="test-result__detail">
                自定义日志输出：{{ scriptTestResults.live_started?.customLogOutput }}
              </div>
            </div>
          </div>

          <div class="event-script-section">
            <div class="event-script-section__header">
              <div>
                <h4 class="event-script-section__title">下播</h4>
                <p class="event-script-section__subtitle">房间从在线切回离线时触发。</p>
              </div>
              <div class="event-script-section__actions">
                <el-switch v-model="form.enableLiveEndedScript" inline-prompt active-text="开" inactive-text="关" />
                <el-radio-group v-model="form.liveEndedScriptMode" size="small">
                  <el-radio-button
                    v-for="option in eventScriptModeOptions"
                    :key="`live-ended-${option.value}`"
                    :label="option.value"
                  >
                    {{ option.label }}
                  </el-radio-button>
                </el-radio-group>
                <el-button
                  size="small"
                  type="primary"
                  :loading="scriptTesting.live_ended"
                  :disabled="!canTestScript('live_ended')"
                  @click="testEventScript('live_ended')"
                >
                  测试脚本
                </el-button>
              </div>
            </div>
            <el-form-item v-if="form.liveEndedScriptMode === 'path'" label="脚本路径">
              <el-input v-model="form.liveEndedScriptPath" placeholder="/app/scripts/live-ended.sh" />
            </el-form-item>
            <el-form-item v-else label="脚本文本">
              <el-input
                v-model="form.liveEndedScriptContent"
                type="textarea"
                :rows="6"
                placeholder='echo "ended: $LIVE_RECORDER_ROOM_ID"'
              />
            </el-form-item>
            <div
              v-if="scriptTestResults.live_ended"
              class="test-result"
              :class="`test-result--${scriptTestStateType(scriptTestResults.live_ended)}`"
            >
              <div class="test-result__title">{{ scriptTestResults.live_ended?.message }}</div>
              <div v-if="scriptTestResults.live_ended?.detail" class="test-result__detail">
                {{ scriptTestResults.live_ended?.detail }}
              </div>
              <div v-if="scriptTestResults.live_ended?.customLogOutput" class="test-result__detail">
                自定义日志输出：{{ scriptTestResults.live_ended?.customLogOutput }}
              </div>
            </div>
          </div>

          <div class="event-script-section event-script-section--full">
            <div class="event-script-section__header">
              <div>
                <h4 class="event-script-section__title">分片完成</h4>
                <p class="event-script-section__subtitle">MP4 转码完成并且分片状态变成 completed 后触发。</p>
              </div>
              <div class="event-script-section__actions">
                <el-switch v-model="form.enableSegmentCompletedScript" inline-prompt active-text="开" inactive-text="关" />
                <el-radio-group v-model="form.segmentCompletedScriptMode" size="small">
                  <el-radio-button
                    v-for="option in eventScriptModeOptions"
                    :key="`segment-completed-${option.value}`"
                    :label="option.value"
                  >
                    {{ option.label }}
                  </el-radio-button>
                </el-radio-group>
                <el-button
                  size="small"
                  type="primary"
                  :loading="scriptTesting.segment_completed"
                  :disabled="!canTestScript('segment_completed')"
                  @click="testEventScript('segment_completed')"
                >
                  测试脚本
                </el-button>
              </div>
            </div>
            <el-form-item v-if="form.segmentCompletedScriptMode === 'path'" label="脚本路径">
              <el-input v-model="form.segmentCompletedScriptPath" placeholder="/app/scripts/segment-completed.sh" />
            </el-form-item>
            <el-form-item v-else label="脚本文本">
              <el-input
                v-model="form.segmentCompletedScriptContent"
                type="textarea"
                :rows="8"
                placeholder='printf "segment completed: %s\n" "$LIVE_RECORDER_SEGMENT_FILE_PATH" > "$LIVE_RECORDER_SCRIPT_LOG_PATH"'
              />
            </el-form-item>
            <div
              v-if="scriptTestResults.segment_completed"
              class="test-result"
              :class="`test-result--${scriptTestStateType(scriptTestResults.segment_completed)}`"
            >
              <div class="test-result__title">{{ scriptTestResults.segment_completed?.message }}</div>
              <div v-if="scriptTestResults.segment_completed?.detail" class="test-result__detail">
                {{ scriptTestResults.segment_completed?.detail }}
              </div>
              <div v-if="scriptTestResults.segment_completed?.customLogOutput" class="test-result__detail">
                自定义日志输出：{{ scriptTestResults.segment_completed?.customLogOutput }}
              </div>
            </div>
          </div>
        </div>

        <div class="helper-panel">
          <div class="event-script-help__intro">
            开播 / 下播脚本会带“全部事件”里的变量；分片完成脚本会额外带分片路径、弹幕路径、时长、文件大小、任务状态这些值。取不到时会传空字符串。
          </div>
          <div class="event-script-help__intro">
            脚本文本模式在 Linux / Docker 中通过 <code>/bin/sh -c</code> 执行，在 Windows 中通过 <code>PowerShell -Command</code> 执行。
          </div>
          <div class="event-script-help__intro">
            如果脚本想把自定义内容写进系统日志，请把文本写入 <code>LIVE_RECORDER_SCRIPT_LOG_PATH</code> 指向的临时文件。
          </div>

          <div class="event-script-help__intro">
            虽然变量名仍然保留 <code>LIVE_RECORDER_OCCURRED_AT_UTC</code>，但实际传入的时间值已经统一改成北京时间（UTC+8）。
          </div>

          <div class="event-script-help__intro">
            官方 Docker 镜像默认内置 <code>curl</code> 和 <code>jq</code>；如果你使用宿主机直跑或自定义镜像，实际可用命令以运行环境为准。
          </div>

          <div class="event-script-example">
            <div class="event-script-example__label">环境变量示例值</div>
            <div class="event-script-example__grid">
              <div v-for="item in eventScriptEnvironmentExamples" :key="item.name" class="event-script-example__row">
                <code>{{ item.name }}</code>
                <code class="event-script-example__value">{{ item.example }}</code>
                <span class="event-script-example__scope">{{ item.scope }}</span>
              </div>
            </div>
          </div>

          <div class="event-script-help__usage">
            <div><strong>Bash:</strong> <code>printf 'segment completed: %s\n' "$LIVE_RECORDER_SEGMENT_FILE_PATH" &gt; "$LIVE_RECORDER_SCRIPT_LOG_PATH"</code></div>
            <div><strong>PowerShell:</strong> <code>Set-Content -Path $env:LIVE_RECORDER_SCRIPT_LOG_PATH -Value "segment completed: $env:LIVE_RECORDER_SEGMENT_FILE_PATH"</code></div>
          </div>
        </div>
      </el-card>

        </el-tab-pane>
        <el-tab-pane label="通知" name="notifications">

      <el-card class="surface-card settings-card settings-grid__full" shadow="never">
        <h3 class="section-title">Webhook 通知</h3>
        <p class="section-subtitle">固定 JSON POST 形式，支持自定义请求头。当前只发送开播和异常两类事件。</p>

        <el-form label-position="top">
          <el-row :gutter="16">
            <el-col :span="6">
              <el-form-item label="启用 Webhook">
                <el-switch v-model="form.enableWebhookNotification" />
              </el-form-item>
            </el-col>
            <el-col :span="6">
              <el-form-item label="开播通知">
                <el-switch v-model="form.notifyWebhookOnLiveStarted" />
              </el-form-item>
            </el-col>
            <el-col :span="6">
              <el-form-item label="异常通知">
                <el-switch v-model="form.notifyWebhookOnException" />
              </el-form-item>
            </el-col>
            <el-col :span="6">
              <el-form-item label="超时（秒）">
                <el-input-number v-model="form.webhookTimeoutSeconds" :min="1" :max="300" />
              </el-form-item>
            </el-col>

            <el-col :span="24">
              <el-form-item label="Webhook URL">
                <el-input v-model="form.webhookUrl" placeholder="https://example.com/live-recorder/webhook" />
              </el-form-item>
            </el-col>

            <el-col :span="24">
              <el-form-item label="自定义请求头">
                <el-input
                  v-model="form.webhookHeaders"
                  type="textarea"
                  :rows="4"
                  placeholder="Authorization: Bearer xxx&#10;X-Signature: your-signature"
                />
              </el-form-item>
            </el-col>
            <el-col :span="24">
              <el-form-item label="自定义 JSON Body 模板">
                <el-input
                  v-model="form.webhookBodyTemplate"
                  type="textarea"
                  :rows="8"
                  placeholder="{&#10;  &quot;event&quot;: &quot;{{eventType}}&quot;,&#10;  &quot;summary&quot;: &quot;{{summary}}&quot;,&#10;  &quot;roomId&quot;: &quot;{{liveRoom.roomId}}&quot;&#10;}"
                />
              </el-form-item>
            </el-col>
          </el-row>
        </el-form>
        <div class="template-help">
          <div class="template-help__label">Webhook 变量</div>
          <div class="token-list">
            <span v-for="token in webhookTemplateTokens" :key="token" class="token-chip">{{ token }}</span>
          </div>
        </div>

        <div class="action-strip">
          <div class="helper-text">测试会发送一份样例 live_started 负载，直接使用当前表单里的 URL、请求头和超时配置。</div>
          <el-button :loading="testingWebhook" :disabled="!canSendTestWebhook" @click="testWebhook">测试 Webhook</el-button>
        </div>

        <div v-if="webhookTestResult" class="test-result" :class="webhookTestResult.success ? 'test-result--success' : 'test-result--warning'">
          <div class="test-result__title">{{ webhookTestResult.message }}</div>
          <div v-if="webhookTestResult.detail" class="test-result__detail">{{ webhookTestResult.detail }}</div>
        </div>
      </el-card>

      <el-card class="surface-card settings-card settings-grid__full" shadow="never">
        <h3 class="section-title">邮件通知</h3>
        <p class="section-subtitle">支持 SMTP、开播提醒和异常提醒 HTML 模板。测试发送会直接使用当前表单中的 SMTP 与模板。</p>

        <el-form label-position="top">
          <el-row :gutter="16">
            <el-col :span="6">
              <el-form-item label="启用邮件通知">
                <el-switch v-model="form.enableEmailNotification" />
              </el-form-item>
            </el-col>
            <el-col :span="6">
              <el-form-item label="启用 SSL">
                <el-switch v-model="form.emailUseSsl" />
              </el-form-item>
            </el-col>
            <el-col :span="6">
              <el-form-item label="开播提醒">
                <el-switch v-model="form.notifyOnLiveStarted" />
              </el-form-item>
            </el-col>
            <el-col :span="6">
              <el-form-item label="异常提醒">
                <el-switch v-model="form.notifyOnException" />
              </el-form-item>
            </el-col>

            <el-col :span="8">
              <el-form-item label="SMTP Host">
                <el-input v-model="form.emailSmtpHost" placeholder="smtp.example.com" />
              </el-form-item>
            </el-col>
            <el-col :span="8">
              <el-form-item label="SMTP Port">
                <el-input-number v-model="form.emailSmtpPort" :min="1" :max="65535" />
              </el-form-item>
            </el-col>
            <el-col :span="8">
              <el-form-item label="发件人名称">
                <el-input v-model="form.emailFromDisplayName" />
              </el-form-item>
            </el-col>

            <el-col :span="8">
              <el-form-item label="SMTP 用户名">
                <el-input v-model="form.emailUsername" />
              </el-form-item>
            </el-col>
            <el-col :span="8">
              <el-form-item label="SMTP 密码">
                <el-input v-model="form.emailPassword" type="password" show-password />
              </el-form-item>
            </el-col>
            <el-col :span="8">
              <el-form-item label="发件地址">
                <el-input v-model="form.emailFromAddress" placeholder="noreply@example.com" />
              </el-form-item>
            </el-col>

            <el-col :span="24">
              <el-form-item label="收件人列表">
                <el-input
                  v-model="form.emailToAddresses"
                  type="textarea"
                  :rows="3"
                  placeholder="多个地址可用逗号、分号或换行分隔"
                />
              </el-form-item>
            </el-col>

            <el-col :span="24">
              <div class="template-section">
                <div class="template-section__header">
                  <div>
                    <h4 class="template-section__title">开播提醒模板</h4>
                    <p class="template-section__subtitle">主题模板输出纯文本，正文模板支持 HTML。</p>
                  </div>
                </div>

                <el-form-item label="主题模板">
                  <el-input v-model="form.emailLiveStartedSubjectTemplate" />
                </el-form-item>

                <el-form-item label="HTML 正文模板">
                  <el-input v-model="form.emailLiveStartedBodyTemplateHtml" type="textarea" :rows="10" />
                </el-form-item>
              </div>
            </el-col>

            <el-col :span="24">
              <div class="template-section">
                <div class="template-section__header">
                  <div>
                    <h4 class="template-section__title">异常提醒模板</h4>
                    <p class="template-section__subtitle">异常邮件会把来源、摘要、详情和任务上下文按变量注入到 HTML 中。</p>
                  </div>
                </div>

                <el-form-item label="主题模板">
                  <el-input v-model="form.emailExceptionSubjectTemplate" />
                </el-form-item>

                <el-form-item label="HTML 正文模板">
                  <el-input v-model="form.emailExceptionBodyTemplateHtml" type="textarea" :rows="12" />
                </el-form-item>
              </div>
            </el-col>
          </el-row>
        </el-form>

        <div class="template-help">
          <div class="template-help__label">可用占位符</div>
          <div class="token-list">
            <span v-for="token in emailTemplateTokens" :key="token" class="token-chip">{{ token }}</span>
          </div>
        </div>

        <div class="helper-panel">
          邮件模板里的 <code v-pre>{{detectedAtUtc}}</code> 和 <code v-pre>{{occurredAtUtc}}</code> 字段名保持不变，但实际渲染值已经统一改成北京时间（UTC+8）。
        </div>

        <div class="action-strip">
          <div class="helper-text">测试发送不会自动保存配置，邮件里会同时渲染“开播提醒示例”和“异常提醒示例”。</div>
          <el-button :loading="testingEmail" :disabled="!canSendTestEmail" @click="sendTestEmail">测试邮件</el-button>
        </div>
      </el-card>

        </el-tab-pane>
        <el-tab-pane label="安全与平台" name="security">

      <el-card class="surface-card settings-card settings-grid__full" shadow="never">
        <h3 class="section-title">管理员密码</h3>
        <p class="section-subtitle">修改当前登录账户的密码，修改后立即生效。</p>

        <el-form
          ref="pwdFormRef"
          :model="pwdForm"
          :rules="pwdRules"
          label-position="top"
          style="max-width: 480px;"
        >
          <el-form-item label="当前密码" prop="currentPassword">
            <el-input v-model="pwdForm.currentPassword" type="password" show-password />
          </el-form-item>
          <el-form-item label="新密码" prop="newPassword">
            <el-input v-model="pwdForm.newPassword" type="password" show-password />
          </el-form-item>
          <el-form-item label="确认新密码" prop="confirmPassword">
            <el-input v-model="pwdForm.confirmPassword" type="password" show-password />
          </el-form-item>
          <el-button type="primary" :loading="changingPassword" @click="changePassword">修改密码</el-button>
        </el-form>
      </el-card>

      <el-card class="surface-card settings-card settings-grid__full" shadow="never">
        <h3 class="section-title">Douyin 请求头</h3>
        <p class="section-subtitle">这些伪装参数会同时用于 Douyin API 请求和 ffmpeg 输入拉流，适合处理直播流读取校验问题。</p>

        <el-form label-position="top">
          <el-form-item label="Douyin User-Agent">
            <el-input v-model="form.douyinUserAgent" type="textarea" :rows="3" />
          </el-form-item>

          <el-form-item label="Douyin Referer">
            <el-input v-model="form.douyinReferer" />
          </el-form-item>

          <el-form-item label="Douyin Cookie">
            <el-input
              v-model="form.douyinCookie"
              type="textarea"
              :rows="4"
              placeholder="可粘贴 ttwid、msToken 等 Cookie"
            />
          </el-form-item>
        </el-form>
      </el-card>
        </el-tab-pane>
      </el-tabs>
    </div>

    <div class="settings-savebar" :style="savebarStyle">
      <div class="settings-savebar__content">
        <div class="settings-savebar__copy">
          <div class="settings-savebar__title">当前修改不会自动保存</div>
          <div class="settings-savebar__subtitle">滚动到页面任何位置都可以直接保存当前设置。</div>
        </div>
        <el-button type="primary" :loading="saving" @click="saveSettings">保存设置</el-button>
      </div>
    </div>
  </div>
</template>

<style scoped>
.page-stack {
  display: grid;
  gap: 24px;
  padding-bottom: 132px;
}

.page-error-alert {
  border-radius: 14px;
}

.page-toolbar :deep(.el-button--primary) {
  display: none;
}

.settings-import-input {
  display: none;
}

.settings-grid {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  align-items: start;
  gap: 18px;
}

.settings-grid__full {
  grid-column: auto;
}

.settings-tabs :deep(.el-tabs__header) {
  margin: 0;
  border: 1px solid var(--border-subtle);
  border-bottom: 0;
  border-radius: 12px 12px 0 0;
  background: linear-gradient(180deg, var(--surface-raised), var(--surface-muted));
  box-shadow: var(--shadow-soft);
}

.settings-tabs :deep(.el-tabs__nav-wrap) {
  padding-inline: 16px;
}

.settings-tabs :deep(.el-tabs__nav-wrap::after) {
  background: var(--border-subtle);
}

.settings-tabs :deep(.el-tabs__nav) {
  border: 0 !important;
  background: transparent;
}

.settings-tabs :deep(.el-tabs__item) {
  height: 48px;
  color: var(--text-secondary);
  border: 0 !important;
  transition:
    color 0.18s ease,
    background-color 0.18s ease;
}

.settings-tabs :deep(.el-tabs__item:hover) {
  color: var(--text-primary);
}

.settings-tabs :deep(.el-tabs__item.is-active) {
  color: var(--text-primary);
  background: var(--surface);
  box-shadow: inset 0 -2px 0 var(--accent);
}

.settings-tabs :deep(.el-tabs__content) {
  padding: 18px;
  border: 1px solid var(--border-subtle);
  border-top: 0;
  border-radius: 0 0 12px 12px;
  background: linear-gradient(180deg, var(--surface-raised), var(--surface));
  box-shadow: var(--shadow-soft);
}

.settings-card :deep(.el-card__body) {
  padding-top: 20px;
}

.settings-card :deep(.el-form) {
  max-width: 1120px;
}

.settings-card :deep(.el-input-number) {
  width: 100%;
}

.helper-panel {
  margin-top: 14px;
  padding: 14px 16px;
  border-radius: 12px;
  background: var(--surface-muted);
  border: 1px solid var(--border-subtle);
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.7;
}

.action-strip {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  margin-top: 16px;
  padding-top: 16px;
  border-top: 1px solid var(--border-subtle);
}

.helper-text {
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.7;
}

.example-box {
  display: grid;
  gap: 10px;
  padding: 16px 18px;
  border-radius: 12px;
  background: linear-gradient(180deg, var(--surface-muted), var(--surface));
  border: 1px solid var(--border-subtle);
}

.example-box__label {
  font-size: 12px;
  color: var(--text-muted);
  text-transform: uppercase;
  letter-spacing: 0.06em;
}

.example-box__value {
  font-size: 12px;
  line-height: 1.7;
  color: var(--text-primary);
}

.event-script-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 16px;
}

.event-script-section {
  padding: 16px;
  border-radius: 10px;
  border: 1px solid var(--border-subtle);
  background: var(--surface);
}

.event-script-section--full {
  grid-column: 1 / -1;
}

.event-script-section__header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 16px;
  margin-bottom: 12px;
}

.event-script-section__actions {
  display: grid;
  gap: 10px;
  justify-items: end;
}

.event-script-section__title {
  margin: 0;
  font-size: 14px;
  font-weight: 700;
  color: var(--text-primary);
}

.event-script-section__subtitle {
  margin: 6px 0 0;
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.6;
}

.event-script-help__intro {
  margin-bottom: 12px;
}

.event-script-example {
  display: grid;
  gap: 10px;
  margin-top: 12px;
  padding: 14px;
  border-radius: 10px;
  background: var(--surface);
  border: 1px solid var(--border-subtle);
}

.event-script-example__label {
  font-size: 12px;
  font-weight: 700;
  color: var(--text-muted);
  letter-spacing: 0.06em;
  text-transform: uppercase;
}

.event-script-example__grid {
  display: grid;
  gap: 8px;
}

.event-script-example__row {
  display: grid;
  grid-template-columns: minmax(220px, 1.2fr) minmax(0, 1.8fr) auto;
  gap: 12px;
  align-items: start;
  font-size: 12px;
}

.event-script-example__value {
  overflow-wrap: anywhere;
  color: var(--text-primary);
}

.event-script-example__scope {
  color: var(--text-muted);
  white-space: nowrap;
}

.event-script-help__usage {
  display: grid;
  gap: 6px;
  margin-top: 12px;
}

.template-section {
  padding: 18px 18px 4px;
  border-radius: 12px;
  border: 1px solid var(--border-subtle);
  background: linear-gradient(180deg, var(--surface-muted), var(--surface));
}

.template-section__header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  margin-bottom: 12px;
}

.template-section__title {
  margin: 0;
  font-size: 15px;
  font-weight: 700;
  letter-spacing: -0.02em;
  color: var(--text-primary);
}

.template-section__subtitle {
  margin: 6px 0 0;
  font-size: 13px;
  line-height: 1.7;
  color: var(--text-secondary);
}

.template-help {
  margin-top: 8px;
  padding: 16px 18px;
  border-radius: 12px;
  border: 1px solid var(--border-subtle);
  background: var(--surface-muted);
}

.template-help__label {
  margin-bottom: 10px;
  font-size: 12px;
  font-weight: 700;
  color: var(--text-muted);
  letter-spacing: 0.06em;
  text-transform: uppercase;
}

.token-list {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  margin-top: 12px;
}

.token-chip {
  display: inline-flex;
  align-items: center;
  padding: 6px 10px;
  border-radius: 999px;
  background: var(--surface);
  border: 1px solid var(--border-subtle);
  color: var(--text-primary);
  font-size: 12px;
}

.test-result {
  display: grid;
  gap: 6px;
  margin-top: 14px;
  padding: 12px 14px;
  border-radius: 12px;
  border: 1px solid var(--border-subtle);
}

.test-result--success {
  background: rgba(240, 253, 244, 0.9);
  border-color: rgba(34, 197, 94, 0.18);
}

.test-result--warning {
  background: rgba(255, 247, 237, 0.92);
  border-color: rgba(245, 158, 11, 0.18);
}

:global(html[data-theme="dark"]) .test-result--success {
  background: rgba(14, 43, 28, 0.88);
  border-color: rgba(34, 197, 94, 0.28);
}

:global(html[data-theme="dark"]) .test-result--warning {
  background: rgba(58, 34, 10, 0.88);
  border-color: rgba(245, 158, 11, 0.28);
}

.settings-savebar {
  position: fixed;
  z-index: 60;
  pointer-events: none;
  transition:
    left 0.2s ease,
    right 0.2s ease,
    bottom 0.2s ease;
}

.settings-savebar__content {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  padding: 14px 18px;
  border-radius: 14px;
  border: 1px solid var(--border-base);
  background:
    linear-gradient(180deg, rgba(255, 255, 255, 0.1), rgba(255, 255, 255, 0)),
    var(--surface-raised);
  box-shadow: var(--shadow-float);
  backdrop-filter: blur(18px);
  pointer-events: auto;
}

.settings-savebar__copy {
  min-width: 0;
}

.settings-savebar__title {
  color: var(--text-primary);
  font-size: 14px;
  font-weight: 700;
}

.settings-savebar__subtitle {
  margin-top: 4px;
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.6;
}

.test-result__title {
  font-size: 14px;
  font-weight: 700;
  color: var(--text-primary);
}

.test-result__meta,
.test-result__detail {
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.7;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
}

.test-result__list {
  margin: 0;
  padding-left: 18px;
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.7;
}

@media (max-width: 960px) {
  .event-script-grid {
    grid-template-columns: 1fr;
  }

  .event-script-section--full {
    grid-column: auto;
  }

  .event-script-section__header,
  .action-strip {
    flex-direction: column;
    align-items: flex-start;
  }

  .action-strip :deep(.el-button) {
    width: 100%;
  }

  .settings-savebar__content {
    flex-direction: column;
    align-items: stretch;
  }

  .settings-savebar__content :deep(.el-button) {
    width: 100%;
  }
}

@media (max-width: 768px) {
  .page-stack {
    padding-bottom: 112px;
  }

  .settings-tabs :deep(.el-tabs__nav-wrap) {
    padding-inline: 10px;
  }

  .settings-tabs :deep(.el-tabs__content) {
    padding: 14px;
  }

  .settings-card :deep(.el-col) {
    flex: 0 0 100%;
    max-width: 100%;
  }

  .settings-card :deep(.el-form) {
    max-width: none;
  }

  .event-script-example__row {
    grid-template-columns: 1fr;
    gap: 4px;
  }

  .event-script-example__scope {
    white-space: normal;
  }

  .template-section {
    padding: 16px 16px 2px;
  }

  .settings-savebar__content {
    padding: 12px 14px;
    border-radius: 12px;
  }
}
</style>
