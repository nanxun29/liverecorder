﻿<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive, ref } from "vue";
import { useRouter } from "vue-router";
import { ElMessage, ElNotification } from "element-plus";
import apiClient, {
  buildApiUrl,
  getApiErrorMessage,
  getBackendUnavailableMessage
} from "@/api/client";
import { markBackendAvailable, markBackendUnavailable } from "@/composables/useBackendStatus";
import { useViewport } from "@/composables/useViewport";
import type {
  DeleteCompletedRecordTasksResult,
  RecordArtifactUploadBatchResult,
  RecordArtifactUploadItemResult,
  RecordSession,
  RecordTask
} from "@/types";
import {
  formatQualityLabel,
  outputFormatLabelMap,
  saveModeLabelMap,
  sessionStatusLabelMap,
  taskStatusLabelMap
} from "@/types";

const router = useRouter();
const loading = ref(false);
const deleting = ref(false);
const stoppingSessionId = ref<string | null>(null);
const uploadingSessionId = ref<string | null>(null);
const uploadingTaskId = ref<string | null>(null);
const deleteDialogVisible = ref(false);
const deleteDialogMode = ref<"tasks" | "sessions" | "missing-sessions" | "mixed" | "empty-sessions">("tasks");
const deleteDialogTaskIds = ref<string[]>([]);
const deleteDialogSessionIds = ref<string[]>([]);

const conditionalDialogVisible = ref(false);
const conditionalFilter = reactive({
  checkFileExists: true as boolean | null,
  taskStatuses: [] as number[]
});
const conditionalTaskStatusOptions = Object.entries(taskStatusLabelMap)
  .map(([value, label]) => ({ value: Number(value), label }))
  .filter(o => o.value !== 1 && o.value !== 2 && o.value !== 3);
const sessions = ref<RecordSession[]>([]);
const loadError = ref("");
const activeSessionPanels = ref<string[]>([]);
const selectedSessionIds = ref<string[]>([]);
const selectedTaskMap = ref<Record<string, RecordTask>>({});
const realtimeConnected = ref(false);
const realtimeError = ref("");
const { isMobile } = useViewport();

let sessionsEventSource: EventSource | null = null;

const selectedTasks = computed(() => Object.values(selectedTaskMap.value));
const activeSessionCount = computed(() => sessions.value.filter((item) => isActiveStatus(item.status)).length);
const totalTaskCount = computed(() => sessions.value.reduce((sum, item) => sum + item.tasks.length, 0));
const totalDanmakuCount = computed(() => sessions.value.reduce((sum, item) => sum + item.totalDanmakuMessageCount, 0));
const selectedSessionCount = computed(() => selectedSessionIds.value.length);
const mixedSelectionLabel = computed(() => {
  const parts = [];
  if (selectedSessionCount.value > 0) {
    parts.push(`会话${selectedSessionCount.value}`);
  }
  if (selectedTasks.value.length > 0) {
    parts.push(`分片${selectedTasks.value.length}`);
  }
  return parts.length > 0 ? `（${parts.join("/")}）` : "";
});
const deleteDialogTaskCount = computed(() => deleteDialogTaskIds.value.length);
const deleteDialogSessionCount = computed(() => deleteDialogSessionIds.value.length);
const deleteDialogWidth = computed(() => (isMobile.value ? "min(100vw - 24px, 560px)" : "clamp(480px, 48vw, 560px)"));
const deleteDialogEyebrow = computed(() => {
  if (deleteDialogMode.value === "sessions" || deleteDialogMode.value === "mixed") {
    return "会话删除";
  }

  if (deleteDialogMode.value === "missing-sessions") {
    return "无文件清理";
  }

  if (deleteDialogMode.value === "empty-sessions") {
    return "空闲会话清理";
  }

  return "删除确认";
});
const deleteDialogTitle = computed(() => {
  if (deleteDialogMode.value === "mixed") {
    return "删除已选会话和分片";
  }

  if (deleteDialogMode.value === "sessions") {
    return "删除录制会话";
  }

  if (deleteDialogMode.value === "missing-sessions") {
    return "清理无实体文件会话";
  }

  if (deleteDialogMode.value === "empty-sessions") {
    return "清理无分片会话";
  }

  return "删除分片任务";
});
const deleteDialogLead = computed(() => {
  if (deleteDialogMode.value === "mixed") {
    return `将删除 ${deleteDialogSessionCount.value} 个会话和 ${deleteDialogTaskCount.value} 个分片任务。会话删除会先停止录制再清理，你也可以选择同时删除本地文件。`;
  }

  if (deleteDialogMode.value === "sessions") {
    return `将删除 ${deleteDialogSessionCount.value} 个录制会话。删除会先停止当前录制，再清理该会话下的分片记录；你也可以选择同时删除本地视频和弹幕 XML 文件。`;
  }

  if (deleteDialogMode.value === "missing-sessions") {
    return `将自动筛出所有无实体文件的录制会话并批量清理。你也可以选择同时尝试删除残留的本地文件。`;
  }

  if (deleteDialogMode.value === "empty-sessions") {
    return `将自动找出所有没有任何分片任务的录制会话并批量删除。你也可以选择同时删除可能残留的本地文件。`;
  }

  return `将删除 ${deleteDialogTaskCount.value} 个已选择分片任务。你可以只移除数据库记录，也可以同时清理本地视频和弹幕 XML 文件。`;
});
const deleteDialogNote = computed(() => {
  if (deleteDialogMode.value === "sessions") {
    return "活跃会话会先尝试优雅停止，超时后再强制结束 ffmpeg 进程。直播间仍保持启用时，后台巡检后续可能重新创建新会话。";
  }

  if (deleteDialogMode.value === "missing-sessions") {
    return "只有当会话下所有分片都找不到实体视频文件时，才会命中这类清理。只要仍有任意一个视频文件存在，该会话就不会被误删。";
  }

  if (deleteDialogMode.value === "empty-sessions") {
    return "仅清理没有任何关联分片的空会话，不影响有录制产物的会话。";
  }

  return "记录加文件会尝试删除视频文件和对应弹幕 XML。文件不存在时不会阻断删除，但会返回警告信息。";
});
function isActiveStatus(status: number) {
  return status === 1 || status === 2 || status === 3 || status === 7;
}

function isDeletableTask(task: RecordTask) {
  return !isActiveStatus(task.status);
}

function selectableTask(row: RecordTask) {
  return isDeletableTask(row);
}

function isSessionSelected(sessionId: string) {
  return selectedSessionIds.value.includes(sessionId);
}

function setSessionSelected(sessionId: string, selected: boolean) {
  if (selected) {
    if (!selectedSessionIds.value.includes(sessionId)) {
      selectedSessionIds.value = [...selectedSessionIds.value, sessionId];
    }

    return;
  }

  selectedSessionIds.value = selectedSessionIds.value.filter((value) => value !== sessionId);
}

function applySessionsSnapshot(
  data: RecordSession[],
  options?: {
    resetPanels?: boolean;
    resetSelection?: boolean;
  }
) {
  const nextSessionIds = new Set(data.map((item) => item.id));
  const nextTaskMap = new Map<string, RecordTask>();

  data.forEach((session) => {
    session.tasks.forEach((task) => {
      nextTaskMap.set(task.id, task);
    });
  });

  sessions.value = data;

  if (options?.resetPanels || activeSessionPanels.value.length === 0) {
    activeSessionPanels.value = data.slice(0, 4).map((item) => item.id);
  } else {
    activeSessionPanels.value = activeSessionPanels.value.filter((sessionId) => nextSessionIds.has(sessionId));
    if (activeSessionPanels.value.length === 0 && data.length > 0) {
      activeSessionPanels.value = data.slice(0, 4).map((item) => item.id);
    }
  }

  if (options?.resetSelection) {
    selectedSessionIds.value = [];
    selectedTaskMap.value = {};
    return;
  }

  selectedSessionIds.value = selectedSessionIds.value.filter((sessionId) => nextSessionIds.has(sessionId));

  selectedTaskMap.value = Object.fromEntries(
    Object.entries(selectedTaskMap.value)
      .map(([taskId]) => {
        const task = nextTaskMap.get(taskId);
        return task && isDeletableTask(task) ? [taskId, task] : null;
      })
      .filter((item): item is [string, RecordTask] => Boolean(item))
  );
}

async function loadSessions(options?: { resetPanels?: boolean; resetSelection?: boolean }) {
  loading.value = true;
  loadError.value = "";

  try {
    const { data } = await apiClient.get<RecordSession[]>("/record-sessions");
    applySessionsSnapshot(data, {
      resetPanels: options?.resetPanels ?? true,
      resetSelection: options?.resetSelection ?? true
    });
    markBackendAvailable();
  } catch (error) {
    loadError.value = getApiErrorMessage(error, "录制会话加载失败，请稍后重试。");
  } finally {
    loading.value = false;
  }
}

function connectRealtimeUpdates() {
  if (typeof window === "undefined" || typeof EventSource === "undefined") {
    realtimeError.value = "当前浏览器不支持实时更新，仍可手动刷新列表。";
    return;
  }

  const token = localStorage.getItem("live-recorder-token");
  if (!token) {
    realtimeError.value = "未检测到登录凭证，实时更新未启用。";
    return;
  }

  closeRealtimeUpdates();

  sessionsEventSource = new EventSource(
    buildApiUrl("/record-sessions/stream", {
      access_token: token
    })
  );

  sessionsEventSource.onopen = () => {
    realtimeConnected.value = true;
    realtimeError.value = "";
    loadError.value = "";
    markBackendAvailable();
  };

  sessionsEventSource.addEventListener("sessions", (event) => {
    try {
      const nextSessions = JSON.parse((event as MessageEvent<string>).data) as RecordSession[];
      applySessionsSnapshot(nextSessions, { resetPanels: false, resetSelection: false });
      realtimeConnected.value = true;
      realtimeError.value = "";
      loadError.value = "";
      markBackendAvailable();
    } catch {
      realtimeConnected.value = false;
      realtimeError.value = "实时更新数据解析失败，已保留手动刷新入口。";
    }
  });

  sessionsEventSource.onerror = () => {
    realtimeConnected.value = false;
    realtimeError.value = "实时更新连接中断，正在自动重连。";
    markBackendUnavailable(getBackendUnavailableMessage());
  };
}

function closeRealtimeUpdates() {
  if (!sessionsEventSource) {
    return;
  }

  sessionsEventSource.close();
  sessionsEventSource = null;
}

function handleSelectionChange(session: RecordSession, selection: RecordTask[]) {
  const nextMap = { ...selectedTaskMap.value };
  session.tasks.forEach((task) => {
    delete nextMap[task.id];
  });

  selection
    .filter((task) => isDeletableTask(task))
    .forEach((task) => {
      nextMap[task.id] = task;
    });

  selectedTaskMap.value = nextMap;
}

async function stopSession(session: RecordSession) {
  stoppingSessionId.value = session.id;

  try {
    await apiClient.post(`/record-sessions/${session.id}/stop`);
    ElMessage.success("已发送停止会话请求。");
    await loadSessions({ resetPanels: false, resetSelection: false });
  } finally {
    stoppingSessionId.value = null;
  }
}

async function uploadSession(session: RecordSession) {
  uploadingSessionId.value = session.id;

  try {
    const { data } = await apiClient.post<RecordArtifactUploadBatchResult>(`/record-sessions/${session.id}/upload`);
    ElMessage[data.failedCount === 0 ? "success" : "warning"](
      `会话上传完成：成功 ${data.successCount}，失败 ${data.failedCount}。`
    );
    await loadSessions({ resetPanels: false, resetSelection: false });
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "会话上传失败，请稍后重试。"));
  } finally {
    uploadingSessionId.value = null;
  }
}

async function uploadTask(task: RecordTask) {
  uploadingTaskId.value = task.id;

  try {
    const { data } = await apiClient.post<RecordArtifactUploadItemResult>(`/record-tasks/${task.id}/upload`);
    ElMessage[data.success ? "success" : "warning"](data.message);
    await loadSessions({ resetPanels: false, resetSelection: false });
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "分片上传失败，请稍后重试。"));
  } finally {
    uploadingTaskId.value = null;
  }
}

function openDetail(task: RecordTask) {
  router.push({ name: "record-task-detail", params: { id: task.id } });
}

function openSessionDetail(session: RecordSession) {
  router.push({ name: "record-session-detail", params: { id: session.id } });
}

function openMixedDeleteDialog() {
  if (selectedSessionCount.value === 0 && selectedTasks.value.length === 0) {
    ElMessage.warning("请先选择要删除的会话或分片。");
    return;
  }

  deleteDialogMode.value = "mixed";
  deleteDialogSessionIds.value = [...selectedSessionIds.value];
  deleteDialogTaskIds.value = selectedTasks.value.map(item => item.id);
  deleteDialogVisible.value = true;
}

function openConditionalDeleteDialog() {
  conditionalFilter.checkFileExists = true;
  conditionalFilter.taskStatuses = [];
  conditionalDialogVisible.value = true;
}

function openDeleteEmptySessionsDialog() {
  deleteDialogMode.value = "empty-sessions";
  deleteDialogSessionIds.value = [];
  deleteDialogTaskIds.value = [];
  deleteDialogVisible.value = true;
}

async function confirmConditionalDelete() {
  conditionalDialogVisible.value = false;
  await loadSessions({ resetPanels: false, resetSelection: false });

  deleteDialogMode.value = "missing-sessions";
  deleteDialogSessionIds.value = [];
  deleteDialogTaskIds.value = [];
  deleteDialogVisible.value = true;
}

function openDeleteTaskDialog(taskIds: string[]) {
  if (taskIds.length === 0) {
    ElMessage.warning("请选择可删除的分片任务。");
    return;
  }

  deleteDialogMode.value = "tasks";
  deleteDialogTaskIds.value = [...taskIds];
  deleteDialogSessionIds.value = [];
  deleteDialogVisible.value = true;
}

function openDeleteSessionDialog(sessionIds: string[]) {
  if (sessionIds.length === 0) {
    ElMessage.warning("请选择要删除的录制会话。");
    return;
  }

  deleteDialogMode.value = "sessions";
  deleteDialogSessionIds.value = [...sessionIds];
  deleteDialogTaskIds.value = [];
  deleteDialogVisible.value = true;
}

function openDeleteMissingSessionsDialog() {
  deleteDialogMode.value = "missing-sessions";
  deleteDialogSessionIds.value = [];
  deleteDialogTaskIds.value = [];
  deleteDialogVisible.value = true;
}

function closeDeleteDialog() {
  if (deleting.value) {
    return;
  }

  deleteDialogVisible.value = false;
  resetDeleteDialogState();
}

function resetDeleteDialogState() {
  deleteDialogMode.value = "tasks";
  deleteDialogTaskIds.value = [];
  deleteDialogSessionIds.value = [];
}

function applyDeleteResult(data: DeleteCompletedRecordTasksResult) {
  const deletedTaskIds = new Set(data.deletedTaskIds);
  const deletedSessionIds = new Set(data.deletedSessionIds);

  sessions.value = sessions.value
    .filter((session) => !deletedSessionIds.has(session.id))
    .map((session) => ({
      ...session,
      tasks: session.tasks.filter((task) => !deletedTaskIds.has(task.id))
    }));

  activeSessionPanels.value = activeSessionPanels.value.filter((sessionId) => !deletedSessionIds.has(sessionId));
  selectedSessionIds.value = selectedSessionIds.value.filter((sessionId) => !deletedSessionIds.has(sessionId));
  selectedTaskMap.value = Object.fromEntries(
    Object.entries(selectedTaskMap.value).filter(([taskId]) => !deletedTaskIds.has(taskId))
  );
}

async function confirmDelete(deleteFiles: boolean) {
  const deletingSessions = deleteDialogMode.value === "sessions" || deleteDialogMode.value === "mixed";
  const deletingMissingSessions = deleteDialogMode.value === "missing-sessions";
  const deletingEmptySessions = deleteDialogMode.value === "empty-sessions";
  const selectedIds = deletingSessions ? deleteDialogSessionIds.value : deleteDialogTaskIds.value;
  if (!deletingMissingSessions && !deletingEmptySessions && selectedIds.length === 0) {
    closeDeleteDialog();
    return;
  }

  deleting.value = true;

  try {
    const { data } = deletingEmptySessions
      ? await apiClient.post<DeleteCompletedRecordTasksResult>("/record-sessions/delete-empty?deleteFiles=" + deleteFiles)
      : deletingMissingSessions
        ? await apiClient.post<DeleteCompletedRecordTasksResult>("/record-sessions/delete-missing-files", {
            deleteFiles
          })
        : deletingSessions
          ? await apiClient.post<DeleteCompletedRecordTasksResult>("/record-sessions/delete", {
              sessionIds: deleteDialogSessionIds.value,
              deleteFiles
            })
          : await apiClient.post<DeleteCompletedRecordTasksResult>("/record-tasks/delete", {
              taskIds: deleteDialogTaskIds.value,
              deleteFiles
            });

    if ((deletingMissingSessions || deletingEmptySessions) && data.deletedSessionIds.length === 0) {
      ElMessage.info(deletingEmptySessions ? "没有找到无分片的空会话。" : "没有找到符合条件的无实体文件会话。");
    } else {
      ElMessage.success(
        deletingSessions || deletingMissingSessions || deletingEmptySessions
          ? `已删除 ${data.deletedSessionIds.length} 个录制会话。`
          : `已删除 ${data.deletedTaskIds.length} 个分片任务。`
      );
    }

    applyDeleteResult(data);

    if (data.warnings.length > 0) {
      ElNotification({
        title: "删除完成，但有提示",
        message: data.warnings.join("\n"),
        type: "warning",
        duration: 8000
      });
    }

    deleteDialogVisible.value = false;
    resetDeleteDialogState();
    await loadSessions({ resetPanels: false, resetSelection: false });
  } finally {
    deleting.value = false;
  }
}

function sessionTagType(status: number) {
  if (status === 2) {
    return "success";
  }

  if (status === 5) {
    return "danger";
  }

  if (status === 4 || status === 6) {
    return "info";
  }

  return "warning";
}

function taskTagType(status: number) {
  return sessionTagType(status);
}

function hasPostProcess(task: RecordTask) {
  return Boolean(task.postProcessStage);
}

function formatProgress(value?: number) {
  return typeof value === "number" && Number.isFinite(value) ? `${value.toFixed(0)}%` : "处理中";
}

function formatDate(value?: string) {
  return value ? new Date(value).toLocaleString() : "-";
}

function formatDuration(seconds?: number) {
  return typeof seconds === "number" ? `${seconds.toFixed(0)}s` : "-";
}

function formatFileSize(bytes?: number) {
  if (typeof bytes !== "number" || Number.isNaN(bytes)) {
    return "-";
  }

  if (bytes < 1024) {
    return `${bytes} B`;
  }

  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KB`;
  }

  if (bytes < 1024 * 1024 * 1024) {
    return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
  }

  return `${(bytes / 1024 / 1024 / 1024).toFixed(2)} GB`;
}

onMounted(async () => {
  await loadSessions();
  connectRealtimeUpdates();
});

onBeforeUnmount(() => {
  closeRealtimeUpdates();
});
</script>

<template>
  <div class="page-stack">
    <div class="page-header">
      <div>
        <div class="page-kicker">录制工作台</div>
        <h1 class="page-title">录制任务</h1>
        <p class="page-subtitle">
          按直播会话聚合展示分片任务，列表会自动接收状态、转码进度和分片变更；保留手动刷新入口用于兜底。
        </p>
      </div>

      <div class="page-toolbar">
        <el-button @click="router.push({ name: 'transcode-tasks' })">转码任务</el-button>
        <el-button @click="router.push({ name: 'media-browser' })">录制目录</el-button>
        <el-button @click="loadSessions()">刷新列表</el-button>
        <el-button
          type="danger"
          plain
          :disabled="selectedSessionCount === 0 && selectedTasks.length === 0"
          :loading="deleting"
          @click="openMixedDeleteDialog"
        >
          删除已选{{ mixedSelectionLabel }}
        </el-button>
      </div>
    </div>

    <el-alert
      v-if="realtimeError"
      class="page-stream-alert"
      type="warning"
      :closable="false"
      show-icon
      :title="realtimeError"
    />

    <el-alert v-if="loadError" class="page-error-alert" type="error" :closable="false" show-icon :title="loadError" />

    <div class="stats-grid">
      <div class="stat-card">
        <div class="stat-card__label">录制会话</div>
        <div class="stat-card__value">{{ sessions.length }}</div>
        <div class="stat-card__hint">按整场直播聚合分片任务</div>
      </div>
      <div class="stat-card">
        <div class="stat-card__label">活跃会话</div>
        <div class="stat-card__value">{{ activeSessionCount }}</div>
        <div class="stat-card__hint">Starting / Running / Stopping / Processing</div>
      </div>
      <div class="stat-card">
        <div class="stat-card__label">分片任务</div>
        <div class="stat-card__value">{{ totalTaskCount }}</div>
        <div class="stat-card__hint">包含单文件模式下的唯一任务</div>
      </div>
      <div class="stat-card">
        <div class="stat-card__label">弹幕事件</div>
        <div class="stat-card__value">{{ totalDanmakuCount }}</div>
        <div class="stat-card__hint">累计写入 XML 的事件总数</div>
      </div>
    </div>

    <el-card class="surface-card sessions-card" shadow="never">
      <div class="toolbar-row">
        <div>
          <h3 class="section-title">会话列表</h3>
          <p class="section-subtitle">
            会话层代表整场录制，分片层代表单个视频文件。停止入口作用于整个会话，详情入口作用于单个分片。
          </p>
        </div>
        <div class="toolbar-row__actions">
          <span class="batch-actions__count">已选 {{ selectedSessionCount }} 个</span>
          <el-button
            type="danger"
            plain
            :disabled="selectedSessionCount === 0"
            :loading="deleting"
            @click="openDeleteSessionDialog(selectedSessionIds)"
          >
            删除已选会话{{ selectedSessionCount > 0 ? `（${selectedSessionCount}）` : "" }}
          </el-button>
          <el-button plain :loading="deleting" @click="openConditionalDeleteDialog">
            按条件清理
          </el-button>
          <el-button plain :loading="deleting" @click="openDeleteEmptySessionsDialog">
            清理无分片会话
          </el-button>
        </div>
      </div>

      <el-empty v-if="!loading && sessions.length === 0" description="暂无录制会话" />

      <div v-else-if="isMobile" class="data-card-list session-card-list">
        <article v-for="session in sessions" :key="session.id" class="data-card session-card">
          <div class="data-card__header">
            <div>
              <div class="data-card__title">{{ session.liveRoomTitle }}</div>
              <div class="data-card__subtitle monospace">{{ session.roomId }}</div>
            </div>
            <el-tag :type="sessionTagType(session.status)">
              {{ sessionStatusLabelMap[session.status] }}
            </el-tag>
          </div>

          <div class="badge-row">
            <span class="info-pill">{{ saveModeLabelMap[session.saveMode] }}</span>
            <span class="info-pill">{{ outputFormatLabelMap[session.outputFormat] }}</span>
            <span class="info-pill">分片 {{ session.segmentCount }}</span>
            <span class="info-pill">{{ formatFileSize(session.totalFileSizeBytes) }}</span>
          </div>

          <div class="data-card__grid">
            <div>
              <dt>开始时间</dt>
              <dd>{{ formatDate(session.startedAt || session.createdAt) }}</dd>
            </div>
            <div>
              <dt>结束时间</dt>
              <dd>{{ formatDate(session.endedAt) }}</dd>
            </div>
            <div>
              <dt>活动分片</dt>
              <dd>{{ session.activeSegmentIndex || "-" }}</dd>
            </div>
            <div>
              <dt>弹幕事件</dt>
              <dd>{{ session.totalDanmakuMessageCount }}</dd>
            </div>
          </div>

          <div class="data-card__actions">
            <el-button size="small" @click.stop="openSessionDetail(session)">查看会话</el-button>
            <el-button size="small" :loading="uploadingSessionId === session.id" @click.stop="uploadSession(session)">
              上传会话
            </el-button>
            <el-button
              v-if="isActiveStatus(session.status)"
              size="small"
              type="danger"
              plain
              :loading="stoppingSessionId === session.id"
              @click.stop="stopSession(session)"
            >
              停止会话
            </el-button>
            <el-button size="small" type="danger" plain :loading="deleting" @click.stop="openDeleteSessionDialog([session.id])">
              删除会话
            </el-button>
          </div>

          <div class="session-card__tasks">
            <article v-for="task in session.tasks" :key="task.id" class="session-task-card">
              <div class="session-task-card__head">
                <div>
                  <strong class="monospace">#{{ task.segmentIndex }}</strong>
                  <div class="cell-subtitle">{{ formatDate(task.startedAt || task.createdAt) }}</div>
                </div>
                <el-tag :type="taskTagType(task.status)">{{ taskStatusLabelMap[task.status] }}</el-tag>
              </div>

              <div v-if="hasPostProcess(task)" class="session-task-card__progress">
                <div class="cell-subtitle">{{ task.postProcessStage }}</div>
                <el-progress
                  :percentage="Math.max(0, Math.min(100, task.postProcessProgressPercent ?? 0))"
                  :stroke-width="6"
                  :show-text="false"
                />
                <div class="task-status-cell__detail">
                  {{ task.postProcessDetail || formatProgress(task.postProcessProgressPercent) }}
                </div>
              </div>

              <div class="data-card__grid">
                <div>
                  <dt>清晰度</dt>
                  <dd>{{ formatQualityLabel(task.preferredQuality) }}</dd>
                </div>
                <div>
                  <dt>时长</dt>
                  <dd>{{ formatDuration(task.durationSeconds) }}</dd>
                </div>
                <div style="grid-column: 1 / -1;">
                  <dt>输出文件</dt>
                  <dd class="monospace">{{ task.outputFilePath || "-" }}</dd>
                </div>
              </div>

              <div class="data-card__actions">
                <el-button size="small" @click="openDetail(task)">详情</el-button>
                <el-button
                  v-if="isDeletableTask(task)"
                  size="small"
                  :loading="uploadingTaskId === task.id"
                  @click="uploadTask(task)"
                >
                  上传
                </el-button>
                <el-button
                  v-if="isDeletableTask(task)"
                  size="small"
                  type="danger"
                  plain
                  :loading="deleting"
                  @click="openDeleteTaskDialog([task.id])"
                >
                  删除
                </el-button>
              </div>
            </article>
          </div>
        </article>
      </div>

      <el-collapse v-else v-model="activeSessionPanels" class="session-collapse">
        <el-collapse-item
          v-for="session in sessions"
          :key="session.id"
          :name="session.id"
          class="session-panel"
        >
          <template #title>
            <div class="session-title">
              <div class="session-title__select" @click.stop>
                <el-checkbox
                  :model-value="isSessionSelected(session.id)"
                  @change="setSessionSelected(session.id, Boolean($event))"
                />
              </div>
              <div class="session-title__main">
                <div class="session-title__name">{{ session.liveRoomTitle }}</div>
                <div class="session-title__meta">
                  <span class="monospace">{{ session.roomId }}</span>
                  <span>会话 {{ session.id.slice(0, 8) }}</span>
                </div>
              </div>

              <div class="session-title__stats">
                <el-tag :type="sessionTagType(session.status)">
                  {{ sessionStatusLabelMap[session.status] }}
                </el-tag>
                <span>{{ saveModeLabelMap[session.saveMode] }}</span>
                <span>{{ outputFormatLabelMap[session.outputFormat] }}</span>
                <span>分片 {{ session.segmentCount }}</span>
                <span>{{ formatFileSize(session.totalFileSizeBytes) }}</span>
              </div>
            </div>
          </template>

          <div class="session-body">
            <div class="session-summary">
              <div class="session-summary__item">
                <span class="session-summary__label">开始时间</span>
                <span>{{ formatDate(session.startedAt || session.createdAt) }}</span>
              </div>
              <div class="session-summary__item">
                <span class="session-summary__label">结束时间</span>
                <span>{{ formatDate(session.endedAt) }}</span>
              </div>
              <div class="session-summary__item">
                <span class="session-summary__label">活跃分片</span>
                <span>{{ session.activeSegmentIndex || "-" }}</span>
              </div>
              <div class="session-summary__item">
                <span class="session-summary__label">弹幕事件</span>
                <span>{{ session.totalDanmakuMessageCount }}</span>
              </div>
            </div>

            <div class="session-actions">
              <el-button @click.stop="openSessionDetail(session)">
                查看会话
              </el-button>
              <el-button :loading="uploadingSessionId === session.id" @click.stop="uploadSession(session)">
                上传会话
              </el-button>
              <el-button
                v-if="isActiveStatus(session.status)"
                type="danger"
                plain
                :loading="stoppingSessionId === session.id"
                @click.stop="stopSession(session)"
              >
                停止会话
              </el-button>
              <el-button
                type="danger"
                plain
                :loading="deleting"
                @click.stop="openDeleteSessionDialog([session.id])"
              >
                删除会话
              </el-button>
            </div>

            <div class="tasks-table-shell">
              <el-table
                :data="session.tasks"
                row-key="id"
                class="premium-table nested-table"
                table-layout="auto"
                @selection-change="handleSelectionChange(session, $event)"
              >
                <el-table-column type="selection" width="48" :selectable="selectableTask" :reserve-selection="true" />

                <el-table-column label="分片" width="90">
                  <template #default="{ row }">
                    <span class="monospace">#{{ row.segmentIndex }}</span>
                  </template>
                </el-table-column>

                <el-table-column label="状态" width="220">
                  <template #default="{ row }">
                    <div class="task-status-cell">
                      <el-tag :type="taskTagType(row.status)">
                        {{ taskStatusLabelMap[row.status] }}
                      </el-tag>
                      <template v-if="hasPostProcess(row)">
                        <div class="task-status-cell__stage">{{ row.postProcessStage }}</div>
                        <el-progress
                          :percentage="Math.max(0, Math.min(100, row.postProcessProgressPercent ?? 0))"
                          :stroke-width="6"
                          :show-text="false"
                        />
                        <div class="task-status-cell__detail">
                          {{ row.postProcessDetail || formatProgress(row.postProcessProgressPercent) }}
                        </div>
                      </template>
                    </div>
                  </template>
                </el-table-column>

                <el-table-column label="清晰度" width="120">
                  <template #default="{ row }">
                    <span>{{ formatQualityLabel(row.preferredQuality) }}</span>
                  </template>
                </el-table-column>

                <el-table-column label="输出文件" min-width="320">
                  <template #default="{ row }">
                    <div class="monospace path-text">{{ row.outputFilePath || "-" }}</div>
                  </template>
                </el-table-column>

                <el-table-column label="开始时间" width="180">
                  <template #default="{ row }">
                    <div class="task-date-text">{{ formatDate(row.startedAt || row.createdAt) }}</div>
                  </template>
                </el-table-column>

                <el-table-column label="时长" width="100">
                  <template #default="{ row }">
                    {{ formatDuration(row.durationSeconds) }}
                  </template>
                </el-table-column>

                <el-table-column label="操作" width="220">
                  <template #default="{ row }">
                    <div class="task-actions-cell">
                      <el-button size="small" @click="openDetail(row)">详情</el-button>
                      <el-button
                        v-if="isDeletableTask(row)"
                        size="small"
                        :loading="uploadingTaskId === row.id"
                        @click="uploadTask(row)"
                      >
                        上传
                      </el-button>
                      <el-button
                        v-if="isActiveStatus(row.status) && session.activeSegmentIndex === row.segmentIndex"
                        size="small"
                        type="danger"
                        plain
                        :loading="stoppingSessionId === session.id"
                        @click="stopSession(session)"
                      >
                        停止
                      </el-button>
                      <el-button
                        v-if="isDeletableTask(row)"
                        size="small"
                        type="danger"
                        plain
                        :loading="deleting"
                        @click="openDeleteTaskDialog([row.id])"
                      >
                        删除
                      </el-button>
                    </div>
                  </template>
                </el-table-column>
              </el-table>
            </div>
          </div>
        </el-collapse-item>
      </el-collapse>
    </el-card>

    <el-dialog
      v-model="deleteDialogVisible"
      class="task-delete-dialog"
      :width="deleteDialogWidth"
      :show-close="!deleting"
      :close-on-click-modal="!deleting"
      :close-on-press-escape="!deleting"
      destroy-on-close
      @closed="resetDeleteDialogState"
    >
      <template #header>
        <div class="delete-dialog__header">
          <span class="delete-dialog__eyebrow">{{ deleteDialogEyebrow }}</span>
          <h3 class="delete-dialog__title">{{ deleteDialogTitle }}</h3>
        </div>
      </template>

      <div class="delete-dialog__body">
        <div class="delete-dialog__lead">
          {{ deleteDialogLead }}
        </div>

        <div class="delete-dialog__note">
          <div class="delete-dialog__note-title">风险说明</div>
          <p>{{ deleteDialogNote }}</p>
        </div>
      </div>

      <template #footer>
        <div class="dialog-footer dialog-footer--end">
          <el-button :disabled="deleting" @click="closeDeleteDialog">取消</el-button>
          <el-button plain :loading="deleting" @click="confirmDelete(false)">仅删记录</el-button>
          <el-button type="danger" :loading="deleting" @click="confirmDelete(true)">记录 + 文件</el-button>
        </div>
      </template>
    </el-dialog>

    <el-dialog
      v-model="conditionalDialogVisible"
      width="clamp(480px, 48vw, 560px)"
      :show-close="!deleting"
      :close-on-click-modal="!deleting"
      :close-on-press-escape="!deleting"
    >
      <template #header>
        <div class="delete-dialog__header">
          <span class="delete-dialog__eyebrow">按条件清理</span>
          <h3 class="delete-dialog__title">清理满足条件的无文件会话</h3>
        </div>
      </template>

      <div class="delete-dialog__body">
        <div class="delete-dialog__lead">
          筛选出所有分片视频文件不存在的会话。可额外按分片状态筛选。
        </div>

        <el-form label-position="top">
          <el-form-item label="检查文件存在">
            <el-switch
              v-model="conditionalFilter.checkFileExists"
              active-text="仅删除无实体文件的会话"
              inactive-text="不检查文件"
            />
          </el-form-item>

          <el-form-item label="按分片状态筛选（可多选，为空则不限）">
            <el-select
              v-model="conditionalFilter.taskStatuses"
              multiple
              placeholder="不限状态"
              style="width: 100%"
            >
              <el-option
                v-for="opt in conditionalTaskStatusOptions"
                :key="opt.value"
                :label="opt.label"
                :value="opt.value"
              />
            </el-select>
          </el-form-item>
        </el-form>

        <div class="delete-dialog__note">
          <div class="delete-dialog__note-title">提示</div>
          <p>仅当所有文件检查和不限时全部满足才会命中。此操作不可恢复，请确认后再执行。</p>
        </div>
      </div>

      <template #footer>
        <div class="dialog-footer dialog-footer--end">
          <el-button :disabled="deleting" @click="conditionalDialogVisible = false">取消</el-button>
          <el-button type="danger" :loading="deleting" @click="confirmConditionalDelete">执行清理</el-button>
        </div>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.page-stack {
  display: grid;
  gap: 24px;
}

.header-actions {
  align-self: center;
}

.page-error-alert,
.page-stream-alert {
  border-radius: 14px;
}

.tasks-table-shell {
  overflow-x: auto;
}

.sessions-card :deep(.el-card__body) {
  padding-top: 18px;
}

.toolbar-row {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 16px;
  margin-bottom: 18px;
  padding-bottom: 18px;
  border-bottom: 1px solid var(--border-subtle);
}

.toolbar-row__actions {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  flex-wrap: wrap;
  gap: 12px;
}

.session-collapse {
  display: grid;
  gap: 14px;
}

.session-panel {
  border: 1px solid var(--border-base);
  border-radius: 16px;
  overflow: hidden;
  background: var(--surface);
}

.session-panel :deep(.el-collapse-item__header) {
  height: auto;
  padding: 18px 20px;
  border-bottom: 1px solid var(--border-subtle);
  background: transparent;
}

.session-panel :deep(.el-collapse-item__wrap) {
  border-bottom: none;
  background: transparent;
}

.session-panel :deep(.el-collapse-item__content) {
  padding-bottom: 0;
}

.session-title {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  width: 100%;
}

.session-title__select {
  display: inline-flex;
  align-items: center;
  padding-right: 4px;
}

.session-title__main {
  min-width: 0;
  flex: 1;
}

.session-title__name {
  font-size: 16px;
  font-weight: 700;
  color: var(--text-primary);
}

.session-title__meta {
  display: flex;
  gap: 12px;
  margin-top: 6px;
  color: var(--text-muted);
  font-size: 12px;
}

.session-title__stats {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  justify-content: flex-end;
  gap: 10px;
  color: var(--text-secondary);
  font-size: 12px;
}

.session-body {
  display: grid;
  gap: 16px;
  padding: 18px 20px 20px;
  overflow-x: hidden;
}

.session-summary {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 12px;
}

.session-summary__item {
  display: grid;
  gap: 4px;
  padding: 12px 14px;
  border-radius: 12px;
  background: var(--surface-muted);
  border: 1px solid var(--border-subtle);
  color: var(--text-primary);
}

.session-summary__label {
  color: var(--text-muted);
  font-size: 12px;
}

.session-actions {
  display: flex;
  justify-content: flex-end;
  gap: 12px;
}

.session-card {
  gap: 16px;
}

.session-card__tasks {
  display: grid;
  gap: 10px;
}

.session-task-card {
  display: grid;
  gap: 12px;
  padding: 14px;
  border-radius: 8px;
  border: 1px solid var(--border-subtle);
  background: var(--surface);
}

.session-task-card__head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 12px;
}

.session-task-card__progress {
  display: grid;
  gap: 8px;
}

.nested-table {
  border-radius: 12px;
  min-width: 1220px;
}

.nested-table :deep(.el-table__cell) {
  vertical-align: top;
}

.nested-table :deep(.cell) {
  overflow: visible;
}

.path-text {
  font-size: 12px;
  color: var(--text-secondary);
  line-height: 1.6;
}

.task-date-text {
  white-space: nowrap;
  font-variant-numeric: tabular-nums;
}

.task-status-cell {
  display: grid;
  gap: 8px;
  min-width: 0;
}

.task-status-cell__stage {
  font-size: 12px;
  font-weight: 600;
  color: var(--text-primary);
}

.task-status-cell__detail {
  font-size: 12px;
  color: var(--text-secondary);
  line-height: 1.4;
}

.task-actions-cell {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: nowrap;
  white-space: nowrap;
}

.task-actions-cell :deep(.el-button) {
  margin: 0;
}

.delete-dialog__header {
  display: grid;
  gap: 8px;
}

.delete-dialog__eyebrow {
  font-size: 12px;
  font-weight: 700;
  letter-spacing: 0.08em;
  text-transform: uppercase;
  color: var(--text-muted);
}

.delete-dialog__title {
  margin: 0;
  font-size: 22px;
  font-weight: 700;
  letter-spacing: -0.03em;
  color: var(--text-primary);
}

.delete-dialog__body {
  display: grid;
  gap: 16px;
}

.delete-dialog__lead {
  color: var(--text-secondary);
  font-size: 14px;
  line-height: 1.75;
}

.delete-dialog__note {
  display: grid;
  gap: 8px;
  padding: 16px 18px;
  border-radius: 14px;
  border: 1px solid rgba(199, 81, 81, 0.18);
  background: rgba(199, 81, 81, 0.08);
}

.delete-dialog__note-title {
  font-size: 13px;
  font-weight: 700;
  color: var(--danger);
}

.delete-dialog__note p {
  margin: 0;
  color: var(--text-secondary);
  line-height: 1.7;
}

.dialog-footer {
  display: flex;
  align-items: center;
  gap: 12px;
}

.dialog-footer--end {
  justify-content: flex-end;
}

:deep(.task-delete-dialog) {
  border-radius: 18px;
}

:deep(.task-delete-dialog .el-dialog__header) {
  padding: 24px 24px 0;
}

:deep(.task-delete-dialog .el-dialog__body) {
  padding: 18px 24px 10px;
}

:deep(.task-delete-dialog .el-dialog__footer) {
  padding: 12px 24px 24px;
}

@media (max-width: 960px) {
  .header-actions {
    align-self: stretch;
    justify-content: stretch;
  }

  .header-actions :deep(.el-button) {
    flex: 1 1 0;
    margin: 0;
  }

  .session-title {
    display: grid;
  }

  .session-title__stats {
    justify-content: flex-start;
  }

  .session-summary {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }

  .session-actions {
    justify-content: stretch;
    flex-wrap: wrap;
  }

  .session-actions :deep(.el-button) {
    flex: 1 1 calc(50% - 6px);
    margin: 0;
  }
}

@media (max-width: 640px) {
  .header-actions :deep(.el-space__item) {
    width: 100%;
  }

  .header-actions :deep(.el-button) {
    width: 100%;
    margin: 0;
  }

  .session-summary {
    grid-template-columns: 1fr;
  }

  .dialog-footer {
    flex-wrap: wrap;
    justify-content: stretch;
  }

  .dialog-footer :deep(.el-button) {
    flex: 1 1 calc(50% - 6px);
    margin-left: 0;
  }
}
</style>
