<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import { useRouter } from "vue-router";
import { ElMessage, ElNotification } from "element-plus";
import { ArrowLeft, ArrowRight, Bell, Connection, VideoCamera } from "@element-plus/icons-vue";
import apiClient, {
  buildApiUrl,
  getApiErrorMessage,
  getBackendUnavailableMessage
} from "@/api/client";
import type { OperationJob } from "@/api/operations";
import OperationProgressCard from "@/components/operation/OperationProgressCard.vue";
import EmptyState from "@/components/ui/EmptyState.vue";
import MetricCard from "@/components/ui/MetricCard.vue";
import StatusBadge from "@/components/ui/StatusBadge.vue";
import { markBackendAvailable, markBackendUnavailable } from "@/composables/useBackendStatus";
import { useViewport } from "@/composables/useViewport";
import { useOperationsStore } from "@/stores/operations";
import type {
  CleanupOperation,
  CleanupVideoFileCondition,
  DeleteConditionalSessionsRequest,
  RecordSession,
  RecordSessionListResponse,
  RecordTask
} from "@/types";
import {
  formatQualityLabel,
  outputFormatLabelMap,
  saveModeLabelMap,
  sessionStatusLabelMap,
  taskStatusLabelMap,
  uploadStatusLabelMap
} from "@/types";

const router = useRouter();
const operationsStore = useOperationsStore();
const cleanupOperationStorageKey = "live-recorder-record-tasks-cleanup-operation-id";
const loading = ref(false);
const deleting = ref(false);
const stoppingSessionId = ref<string | null>(null);
const uploadingSessionId = ref<string | null>(null);
const uploadingTaskId = ref<string | null>(null);
const triggeringSegmentCompletedTaskId = ref<string | null>(null);
const cleanupOperation = ref<CleanupOperation | null>(null);
const deleteDialogVisible = ref(false);
const deleteDialogMode = ref<"tasks" | "sessions" | "conditional-sessions" | "mixed" | "empty-sessions" | "missing-file-tasks">("tasks");
const deleteDialogTaskIds = ref<string[]>([]);
const deleteDialogSessionIds = ref<string[]>([]);

const conditionalDialogVisible = ref(false);
const conditionalFilter = reactive({
  videoFileCondition: "allMissing" as CleanupVideoFileCondition,
  taskStatuses: [] as number[]
});
const conditionalVideoFileOptions = [
  { label: "不限文件状态", value: "any" as CleanupVideoFileCondition },
  { label: "全部视频文件不存在", value: "allMissing" as CleanupVideoFileCondition },
  { label: "全部视频文件存在", value: "allPresent" as CleanupVideoFileCondition }
];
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
const sessionSearch = ref("");
const sessionState = ref("all");
const currentPage = ref(1);
const pageSize = computed(() => isMobile.value ? 12 : 20);
const totalCount = ref(0);
const totalSessionCount = ref(0);
const activeSessionCount = ref(0);
const totalTaskCount = ref(0);
const totalDanmakuCount = ref(0);
const totalPages = computed(() => Math.max(1, Math.ceil(totalCount.value / pageSize.value)));

let sessionsEventSource: EventSource | null = null;
let cleanupPollTimer: number | null = null;
let searchTimer: number | null = null;
let activeRequest: AbortController | null = null;
let requestSerial = 0;
let appMain: HTMLElement | null = null;

const selectedTasks = computed(() => Object.values(selectedTaskMap.value));
const filteredSessions = computed(() => sessions.value);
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
const cleanupStatusLabelMap: Record<CleanupOperation["status"], string> = {
  queued: "排队中",
  running: "执行中",
  completed: "已完成",
  failed: "已失败",
  cancelled: "已取消"
};
const cleanupOperationStatusLabel = computed(() =>
  cleanupOperation.value ? cleanupStatusLabelMap[cleanupOperation.value.status] : ""
);
const cleanupOperationFinished = computed(() =>
  cleanupOperation.value?.status === "completed" || cleanupOperation.value?.status === "failed"
);
const cleanupOperationTagType = computed(() => {
  if (!cleanupOperation.value) {
    return "info";
  }

  if (cleanupOperation.value.status === "failed") {
    return "danger";
  }

  if (cleanupOperation.value.status === "completed" && cleanupOperation.value.warnings.length === 0) {
    return "success";
  }

  if (cleanupOperation.value.warnings.length > 0) {
    return "warning";
  }

  return "info";
});
const cleanupOperationProgressText = computed(() => {
  if (!cleanupOperation.value) {
    return "";
  }

  if (cleanupOperation.value.totalSessionCount === 0) {
    return cleanupOperation.value.status === "queued" ? "等待分析候选会话" : "0 / 0";
  }

  return `${cleanupOperation.value.processedSessionCount} / ${cleanupOperation.value.totalSessionCount}`;
});
const cleanupOperationSummary = computed(() => {
  if (!cleanupOperation.value) {
    return "";
  }

  return [
    `会话 ${cleanupOperation.value.deletedSessionCount}`,
    `分片 ${cleanupOperation.value.deletedTaskCount}`,
    `结果 ${cleanupOperation.value.deletedResultCount}`,
    `日志 ${cleanupOperation.value.deletedLogCount}`,
    `视频 ${cleanupOperation.value.deletedFileCount}`,
    `弹幕 ${cleanupOperation.value.deletedDanmakuFileCount}`
  ].join(" · ");
});
const cleanupOperationWarningsPreview = computed(() => cleanupOperation.value?.warnings.slice(0, 6) ?? []);
const conditionalFilterSummary = computed(() => {
  const parts = [
    conditionalFilter.videoFileCondition === "allMissing"
      ? "全部视频文件不存在"
      : conditionalFilter.videoFileCondition === "allPresent"
        ? "全部视频文件存在"
        : "不限文件状态"
  ];

  if (conditionalFilter.taskStatuses.length > 0) {
    parts.push(`全部分片状态属于 ${conditionalFilter.taskStatuses.length} 个已选状态`);
  }

  return parts.join("，");
});
const deleteDialogEyebrow = computed(() => {
  if (deleteDialogMode.value === "sessions" || deleteDialogMode.value === "mixed") {
    return "会话删除";
  }

  if (deleteDialogMode.value === "conditional-sessions") {
    return "条件清理";
  }

  if (deleteDialogMode.value === "empty-sessions") {
    return "空闲会话清理";
  }

  if (deleteDialogMode.value === "missing-file-tasks") {
    return "无文件分片清理";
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

  if (deleteDialogMode.value === "conditional-sessions") {
    return "清理命中条件的会话";
  }

  if (deleteDialogMode.value === "empty-sessions") {
    return "清理无分片会话";
  }

  if (deleteDialogMode.value === "missing-file-tasks") {
    return "清理无文件分片";
  }

  return "删除分片任务";
});
const deleteDialogLead = computed(() => {
  if (deleteDialogMode.value === "mixed") {
    return `将删除 ${deleteDialogSessionCount.value} 个会话和 ${deleteDialogTaskCount.value} 个分片任务。分片任务会立即删除，会话则会创建后台清理任务继续执行，你也可以选择同时删除本地文件。`;
  }

  if (deleteDialogMode.value === "sessions") {
    return `将删除 ${deleteDialogSessionCount.value} 个录制会话。删除会先停止当前录制，再清理该会话下的分片记录；你也可以选择同时删除本地视频和弹幕 XML 文件。`;
  }

  if (deleteDialogMode.value === "conditional-sessions") {
    return `将按“${conditionalFilterSummary.value}”筛选命中的录制会话并批量清理。只有当会话下所有分片都满足这些条件时，才会进入后台删除任务。`;
  }

  if (deleteDialogMode.value === "empty-sessions") {
    return `将自动找出所有没有任何分片任务的录制会话并批量删除。你也可以选择同时删除可能残留的本地文件。`;
  }

  if (deleteDialogMode.value === "missing-file-tasks") {
    return `将自动找出所有视频文件已丢失的分片任务并批量删除（不限会话，只删命中的分片本身）。删除后若某个会话下不再有任何分片，会话也会一并清理；你也可以选择同时清理残留的弹幕 XML 文件。`;
  }

  return `将删除 ${deleteDialogTaskCount.value} 个已选择分片任务。你可以只移除数据库记录，也可以同时清理本地视频和弹幕 XML 文件。`;
});
const deleteDialogNote = computed(() => {
  if (deleteDialogMode.value === "sessions") {
    return "活跃会话会先尝试优雅停止，超时后再强制结束 ffmpeg 进程。直播间仍保持启用时，后台巡检后续可能重新创建新会话。";
  }

  if (deleteDialogMode.value === "conditional-sessions") {
    return "命中规则固定为“会话下所有分片都满足条件”。空会话不会参与这类条件判断，而是继续通过“清理无分片会话”单独处理。";
  }

  if (deleteDialogMode.value === "empty-sessions") {
    return "仅清理没有任何关联分片的空会话，不影响有录制产物的会话。";
  }

  if (deleteDialogMode.value === "missing-file-tasks") {
    return "以分片为单位判定：仅当分片的视频文件在磁盘上不存在时才会删除。正在录制或处理中的分片会自动跳过，有视频文件的分片不受影响。";
  }

  return "记录加文件会尝试删除视频文件和对应弹幕 XML。文件不存在时不会阻断删除，但会返回警告信息。";
});
function isActiveStatus(status: number) {
  return status === 1 || status === 2 || status === 3 || status === 7;
}

function isDeletableTask(task: RecordTask) {
  return !isActiveStatus(task.status);
}

function canTriggerSegmentCompleted(task: RecordTask) {
  return !isActiveStatus(task.status) && Boolean(task.outputFilePath);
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
  const previousById = new Map(sessions.value.map((item) => [item.id, item]));
  const mergedData = data.map((item) => {
    const previous = previousById.get(item.id);
    return previous && JSON.stringify(previous) === JSON.stringify(item) ? previous : item;
  });
  const nextSessionIds = new Set(mergedData.map((item) => item.id));
  const nextTaskMap = new Map<string, RecordTask>();

  mergedData.forEach((session) => {
    session.tasks.forEach((task) => {
      nextTaskMap.set(task.id, task);
    });
  });

  sessions.value = mergedData;

  if (options?.resetPanels || activeSessionPanels.value.length === 0) {
    activeSessionPanels.value = mergedData.slice(0, 4).map((item) => item.id);
  } else {
    activeSessionPanels.value = activeSessionPanels.value.filter((sessionId) => nextSessionIds.has(sessionId));
    if (activeSessionPanels.value.length === 0 && mergedData.length > 0) {
      activeSessionPanels.value = mergedData.slice(0, 4).map((item) => item.id);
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

async function loadSessions(options: {
  resetPanels?: boolean;
  resetSelection?: boolean;
  background?: boolean;
  preserveScroll?: boolean;
  cancelPrevious?: boolean;
} = {}) {
  if (activeRequest && !options.cancelPrevious) {
    return;
  }

  activeRequest?.abort();
  const controller = new AbortController();
  activeRequest = controller;
  const serial = ++requestSerial;
  const background = options.background === true;
  const scrollTop = appMain?.scrollTop ?? 0;
  if (!background) {
    loading.value = true;
    loadError.value = "";
  }

  try {
    const params: Record<string, string | number> = {
      skip: (currentPage.value - 1) * pageSize.value,
      take: pageSize.value,
      state: sessionState.value
    };
    const search = sessionSearch.value.trim();
    if (search) {
      params.search = search;
    }

    const { data } = await apiClient.get<RecordSessionListResponse>("/record-sessions/page", {
      params,
      signal: controller.signal
    });
    if (serial !== requestSerial) {
      return;
    }

    const maxPage = Math.max(1, Math.ceil(data.totalCount / pageSize.value));
    if (currentPage.value > maxPage) {
      currentPage.value = maxPage;
      queueMicrotask(() => void loadSessions({ ...options, cancelPrevious: true }));
      return;
    }

    applySessionsSnapshot(data.items, {
      resetPanels: options?.resetPanels ?? true,
      resetSelection: options?.resetSelection ?? true
    });
    totalCount.value = data.totalCount;
    totalSessionCount.value = data.totalSessionCount;
    activeSessionCount.value = data.activeSessionCount;
    totalTaskCount.value = data.totalTaskCount;
    totalDanmakuCount.value = data.totalDanmakuCount;
    markBackendAvailable();
    await nextTick();
    if (options.preserveScroll && appMain) {
      appMain.scrollTop = scrollTop;
    }
  } catch (error) {
    if (controller.signal.aborted) {
      return;
    }
    loadError.value = getApiErrorMessage(error, "录制会话加载失败，请稍后重试。");
  } finally {
    if (serial === requestSerial) {
      activeRequest = null;
      loading.value = false;
    }
  }
}

function handlePageChange(page: number) {
  currentPage.value = page;
  void loadSessions({ cancelPrevious: true, resetPanels: true, resetSelection: true }).then(() => {
    document.querySelector(".sessions-card")?.scrollIntoView({ block: "start" });
  });
}

function scheduleSearchReload() {
  if (searchTimer !== null) {
    window.clearTimeout(searchTimer);
  }

  searchTimer = window.setTimeout(() => {
    currentPage.value = 1;
    void loadSessions({ cancelPrevious: true, resetPanels: true, resetSelection: true });
  }, 300);
}

function connectRealtimeUpdates() {
  if (typeof window === "undefined" || typeof EventSource === "undefined") {
    realtimeError.value = "当前浏览器不支持实时更新，仍可手动刷新列表。";
    return;
  }

  if (document.visibilityState !== "visible") {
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

  sessionsEventSource.addEventListener("refresh", () => {
    void loadSessions({
      background: true,
      preserveScroll: true,
      resetPanels: false,
      resetSelection: false
    });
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

function handleVisibilityChange() {
  if (document.visibilityState === "visible") {
    void loadSessions({
      background: true,
      preserveScroll: true,
      resetPanels: false,
      resetSelection: false
    }).finally(connectRealtimeUpdates);
    return;
  }

  closeRealtimeUpdates();
}

function persistCleanupOperationId(id: string | null) {
  if (typeof window === "undefined") {
    return;
  }

  if (id) {
    window.sessionStorage.setItem(cleanupOperationStorageKey, id);
    return;
  }

  window.sessionStorage.removeItem(cleanupOperationStorageKey);
}

function stopCleanupPolling() {
  if (cleanupPollTimer !== null && typeof window !== "undefined") {
    window.clearTimeout(cleanupPollTimer);
  }

  cleanupPollTimer = null;
}

function scheduleCleanupPolling(operationId: string) {
  stopCleanupPolling();

  if (typeof window === "undefined") {
    return;
  }

  cleanupPollTimer = window.setTimeout(() => {
    void refreshCleanupOperation(operationId, { silent: true });
  }, 2000);
}

function clearTrackedCleanupOperation() {
  cleanupOperation.value = null;
  persistCleanupOperationId(null);
  stopCleanupPolling();
}

async function refreshCleanupOperation(operationId: string, options?: { silent?: boolean }) {
  try {
    const { data } = await apiClient.get<CleanupOperation>(`/cleanup-operations/${operationId}`);
    cleanupOperation.value = data;
    persistCleanupOperationId(data.id);

    if (data.status === "queued" || data.status === "running") {
      scheduleCleanupPolling(data.id);
      return;
    }

    stopCleanupPolling();
    await loadSessions({ resetPanels: false, resetSelection: false });
  } catch (error) {
    stopCleanupPolling();

    if (!options?.silent) {
      ElMessage.error(getApiErrorMessage(error, "清理任务状态加载失败，请稍后重试。"));
    }
  }
}

async function startCleanupTracking(operation: CleanupOperation) {
  cleanupOperation.value = operation;
  persistCleanupOperationId(operation.id);

  if (operation.status === "queued" || operation.status === "running") {
    scheduleCleanupPolling(operation.id);
    return;
  }

  stopCleanupPolling();
}

async function restoreCleanupTracking() {
  if (typeof window === "undefined") {
    return;
  }

  const operationId = window.sessionStorage.getItem(cleanupOperationStorageKey);
  if (!operationId) {
    return;
  }

  await refreshCleanupOperation(operationId, { silent: true });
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
    const { data } = await apiClient.post<OperationJob>(`/record-sessions/${session.id}/upload`);
    operationsStore.track(data, () => {
      void loadSessions({ resetPanels: false, resetSelection: false });
    });
    ElMessage.success("会话上传已提交为后台任务，可在进度卡片中查看或取消。");
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "会话上传失败，请稍后重试。"));
  } finally {
    uploadingSessionId.value = null;
  }
}

async function uploadTask(task: RecordTask) {
  uploadingTaskId.value = task.id;

  try {
    const { data } = await apiClient.post<OperationJob>(`/record-tasks/${task.id}/upload`);
    operationsStore.track(data, () => {
      void loadSessions({ resetPanels: false, resetSelection: false });
    });
    ElMessage.success("分片上传已提交为后台任务。");
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "分片上传失败，请稍后重试。"));
  } finally {
    uploadingTaskId.value = null;
  }
}

async function triggerSegmentCompleted(task: RecordTask) {
  triggeringSegmentCompletedTaskId.value = task.id;

  try {
    const { data } = await apiClient.post<OperationJob>(
      `/record-tasks/${task.id}/trigger-segment-completed`
    );
    operationsStore.track(data);
    ElMessage.success("已提交后台执行分片完成事件脚本。");
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "手动触发分片完成事件失败，请稍后重试。"));
  } finally {
    triggeringSegmentCompletedTaskId.value = null;
  }
}

async function cancelCleanupOperation(id: string) {
  try {
    const { data } = await apiClient.post<CleanupOperation>(`/cleanup-operations/${id}/cancel`);
    cleanupOperation.value = data;
    ElMessage.info("已发送取消请求，清理任务会在当前批次结束时停止。");
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "取消失败，请稍后重试。"));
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
  conditionalFilter.videoFileCondition = "allMissing";
  conditionalFilter.taskStatuses = [];
  conditionalDialogVisible.value = true;
}

function openDeleteEmptySessionsDialog() {
  deleteDialogMode.value = "empty-sessions";
  deleteDialogSessionIds.value = [];
  deleteDialogTaskIds.value = [];
  deleteDialogVisible.value = true;
}

function openDeleteMissingFileTasksDialog() {
  deleteDialogMode.value = "missing-file-tasks";
  deleteDialogSessionIds.value = [];
  deleteDialogTaskIds.value = [];
  deleteDialogVisible.value = true;
}

async function confirmConditionalDelete() {
  conditionalDialogVisible.value = false;
  deleteDialogMode.value = "conditional-sessions";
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

async function confirmDelete(deleteFiles: boolean) {
  const currentMode = deleteDialogMode.value;
  const deletingSessions = currentMode === "sessions";
  const deletingConditionalSessions = currentMode === "conditional-sessions";
  const deletingEmptySessions = currentMode === "empty-sessions";
  const deletingMissingFileTasks = currentMode === "missing-file-tasks";
  const deletingMixed = currentMode === "mixed";
  const hasSelection = deletingMixed
    ? deleteDialogSessionIds.value.length > 0 || deleteDialogTaskIds.value.length > 0
    : deletingSessions
      ? deleteDialogSessionIds.value.length > 0
      : deleteDialogTaskIds.value.length > 0;

  if (!deletingConditionalSessions && !deletingEmptySessions && !deletingMissingFileTasks && !hasSelection) {
    closeDeleteDialog();
    return;
  }

  deleting.value = true;

  try {
    let createdCleanupOperation: CleanupOperation | null = null;
    let createdTaskJob: OperationJob | null = null;

    if (currentMode === "tasks") {
      const { data } = await apiClient.post<OperationJob>("/record-tasks/delete", {
        taskIds: deleteDialogTaskIds.value,
        deleteFiles
      });
      createdTaskJob = data;
    } else if (deletingSessions) {
      const { data } = await apiClient.post<CleanupOperation>("/record-sessions/delete", {
        sessionIds: deleteDialogSessionIds.value,
        deleteFiles
      });
      createdCleanupOperation = data;
    } else if (deletingConditionalSessions) {
      const request: DeleteConditionalSessionsRequest = {
        videoFileCondition: conditionalFilter.videoFileCondition,
        taskStatuses: [...conditionalFilter.taskStatuses],
        deleteFiles
      };
      const { data } = await apiClient.post<CleanupOperation>("/record-sessions/delete-conditional", request);
      createdCleanupOperation = data;
    } else if (deletingEmptySessions) {
      const { data } = await apiClient.post<CleanupOperation>("/record-sessions/delete-empty", {
        deleteFiles
      });
      createdCleanupOperation = data;
    } else if (deletingMissingFileTasks) {
      const { data } = await apiClient.post<OperationJob>("/record-tasks/delete-missing-files", {
        deleteFiles
      });
      createdTaskJob = data;
    } else if (deletingMixed) {
      if (deleteDialogTaskIds.value.length > 0) {
        const { data } = await apiClient.post<OperationJob>("/record-tasks/delete", {
          taskIds: deleteDialogTaskIds.value,
          deleteFiles
        });
        createdTaskJob = data;
      }

      if (deleteDialogSessionIds.value.length > 0) {
        const { data } = await apiClient.post<CleanupOperation>("/record-sessions/delete", {
          sessionIds: deleteDialogSessionIds.value,
          deleteFiles
        });
        createdCleanupOperation = data;
      }
    }

    if (createdTaskJob) {
      operationsStore.track(createdTaskJob, (job) => {
        const result = job.result as { deletedTaskCount?: number } | undefined;
        if (job.status === "succeeded") {
          ElMessage.success(`后台删除完成：已删除分片 ${result?.deletedTaskCount ?? 0} 个。`);
        }

        selectedTaskMap.value = {};
        void loadSessions({ resetPanels: false, resetSelection: false });
      });
    }

    if (createdCleanupOperation) {
      await startCleanupTracking(createdCleanupOperation);
    }

    deleteDialogVisible.value = false;
    resetDeleteDialogState();

    if (currentMode === "missing-file-tasks") {
      ElMessage.success(
        createdTaskJob
          ? "已提交后台清理任务：无文件的录制分片会在后台被移除，可在进度卡片中取消。"
          : "未发现可清理的无文件分片。"
      );
      return;
    }

    if (currentMode === "tasks") {
      ElMessage.success(
        createdTaskJob
          ? "已提交后台删除任务：删除与文件清理在后台执行，可在进度卡片中取消或查看进度。"
          : "已删除分片任务。"
      );
      return;
    }

    if (currentMode === "mixed") {
      ElMessage.success("已启动会话后台清理；已选分片任务会按当前选项立即删除。");
      await loadSessions({ resetPanels: false, resetSelection: false });
      return;
    }

    ElMessage.success("后台清理任务已创建，页面会自动轮询进度。");
  } finally {
    deleting.value = false;
  }
}

const operationJobTitles: Record<string, string> = {
  "recordTasks.delete": "后台删除分片",
  "recordTasks.deleteMissingFiles": "后台清理无文件分片",
  "recordTasks.transcode": "手动转码",
  "recordTasks.eventScript": "分片完成事件脚本"
};

function operationJobTitle(kind: string) {
  return operationJobTitles[kind] ?? kind;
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

watch(sessionSearch, scheduleSearchReload);
watch(sessionState, () => {
  currentPage.value = 1;
  void loadSessions({ cancelPrevious: true, resetPanels: true, resetSelection: true });
});
watch(pageSize, () => {
  currentPage.value = 1;
  void loadSessions({ cancelPrevious: true, resetPanels: true, resetSelection: true });
});

onMounted(async () => {
  appMain = document.querySelector<HTMLElement>(".app-main");
  document.addEventListener("visibilitychange", handleVisibilityChange);
  await loadSessions({ cancelPrevious: true });
  await restoreCleanupTracking();
  await operationsStore.resumeTracked();
  connectRealtimeUpdates();
});

onBeforeUnmount(() => {
  closeRealtimeUpdates();
  stopCleanupPolling();
  activeRequest?.abort();
  document.removeEventListener("visibilitychange", handleVisibilityChange);
  if (searchTimer !== null) {
    window.clearTimeout(searchTimer);
  }
});
</script>

<template>
  <div class="page-stack">
    <div class="page-header">
      <div>
        <div class="page-kicker">录制工作台</div>
        <h1 class="page-title">录制任务</h1>
        <p class="page-subtitle">
          按直播会话聚合展示真实录制任务，自动接收状态、转码进度和分片变化，适合观察开播检测到归档上传的完整链路。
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

    <el-card v-if="cleanupOperation" class="surface-card cleanup-status-card" shadow="never">
      <div class="cleanup-status-card__header">
        <div>
          <div class="cleanup-status-card__eyebrow">后台清理任务</div>
          <div class="cleanup-status-card__title">当前任务状态：{{ cleanupOperationStatusLabel }}</div>
        </div>
        <div class="cleanup-status-card__actions">
          <StatusBadge :label="cleanupOperationStatusLabel" :status="cleanupOperation?.status" context="cleanup" />
          <el-button
            v-if="cleanupOperation?.canCancel"
            type="danger"
            plain
            size="small"
            @click="cancelCleanupOperation(cleanupOperation.id)"
          >
            取消清理
          </el-button>
          <el-button v-if="cleanupOperationFinished" text @click="clearTrackedCleanupOperation">收起</el-button>
        </div>
      </div>

      <div class="cleanup-status-card__meta">
        <span>已处理 {{ cleanupOperationProgressText }}</span>
        <span>{{ cleanupOperationSummary }}</span>
      </div>

      <div v-if="cleanupOperation.errorMessage" class="cleanup-status-card__error">
        {{ cleanupOperation.errorMessage }}
      </div>

      <ul v-if="cleanupOperationWarningsPreview.length > 0" class="cleanup-status-card__warnings">
        <li v-for="warning in cleanupOperationWarningsPreview" :key="warning">{{ warning }}</li>
      </ul>
    </el-card>

    <div v-if="operationsStore.recentTrackedJobs.length > 0" class="operation-jobs-stack">
      <OperationProgressCard
        v-for="job in operationsStore.recentTrackedJobs"
        :key="job.id"
        :job="job"
        :title="operationJobTitle(job.kind)"
        dismissible
        @cancel="operationsStore.cancel"
        @dismiss="operationsStore.dismiss"
      />
    </div>

    <div class="record-ops-grid">
      <div class="stats-grid">
        <MetricCard label="录制会话" :value="totalSessionCount" description="按整场直播聚合的录制会话数" :icon="VideoCamera" />
        <MetricCard label="活跃会话" :value="activeSessionCount" description="启动中、录制中、停止中、处理中" :icon="Connection" />
        <MetricCard label="分片任务" :value="totalTaskCount" description="包含单文件模式下的唯一任务" :icon="Bell" />
        <MetricCard label="弹幕事件" :value="totalDanmakuCount" description="累计写入 XML 的事件总数" :icon="Bell" />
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
          <el-dropdown trigger="click">
            <el-button plain :loading="deleting">清理工具</el-button>
            <template #dropdown><el-dropdown-menu>
              <el-dropdown-item @click="openConditionalDeleteDialog">按条件清理</el-dropdown-item>
              <el-dropdown-item @click="openDeleteEmptySessionsDialog">清理无分片会话</el-dropdown-item>
              <el-dropdown-item @click="openDeleteMissingFileTasksDialog">清理无文件分片</el-dropdown-item>
            </el-dropdown-menu></template>
          </el-dropdown>
        </div>
      </div>

      <div class="list-filterbar">
        <el-input v-model="sessionSearch" clearable placeholder="搜索直播间、Room ID、会话、任务或文件路径" />
        <el-select v-model="sessionState" aria-label="录制会话状态筛选">
          <el-option label="全部状态" value="all" />
          <el-option label="进行中" value="active" />
          <el-option label="已完成" value="completed" />
          <el-option label="失败" value="failed" />
          <el-option label="已停止" value="stopped" />
        </el-select>
        <span class="list-filterbar__count">当前页 {{ filteredSessions.length }} / 共 {{ totalCount }}</span>
      </div>

      <EmptyState
        v-if="!loading && filteredSessions.length === 0"
        :title="totalSessionCount === 0 ? '暂无录制任务' : '没有匹配的录制会话'"
        :description="totalSessionCount === 0 ? '录制开始后，会话会显示在这里。' : '请调整搜索词或状态筛选。'"
        action-text="刷新列表"
        @action="loadSessions()"
      />

      <div v-else-if="isMobile" class="data-card-list session-card-list">
        <article v-for="session in filteredSessions" :key="session.id" class="data-card session-card">
          <div class="data-card__header">
            <div>
              <div class="data-card__title">{{ session.liveRoomTitle }}</div>
              <div class="session-card__anchor">主播 · {{ session.anchorName || "未知主播" }}</div>
              <div class="data-card__subtitle monospace">Room ID · {{ session.roomId }}</div>
            </div>
            <StatusBadge :label="session.isRecovering ? '恢复中' : sessionStatusLabelMap[session.status]" :status="session.status" context="session" />
          </div>

          <div class="badge-row">
            <span v-if="session.isRecovering" class="info-pill">自动重试中</span>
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
            <el-button size="small" type="primary" @click.stop="openSessionDetail(session)">查看</el-button>
            <el-dropdown trigger="click" @click.stop>
              <el-button size="small">更多</el-button>
              <template #dropdown><el-dropdown-menu>
                <el-dropdown-item :disabled="uploadingSessionId === session.id" @click="uploadSession(session)">上传会话</el-dropdown-item>
                <el-dropdown-item v-if="isActiveStatus(session.status)" :disabled="stoppingSessionId === session.id" @click="stopSession(session)">停止会话</el-dropdown-item>
                <el-dropdown-item divided class="danger-menu-item" :disabled="deleting" @click="openDeleteSessionDialog([session.id])">删除会话</el-dropdown-item>
              </el-dropdown-menu></template>
            </el-dropdown>
          </div>

          <div class="session-card__tasks">
            <article v-for="task in session.tasks" :key="task.id" class="session-task-card">
              <div class="session-task-card__head">
                <div>
                  <strong class="monospace">#{{ task.segmentIndex }}</strong>
                  <div class="cell-subtitle">{{ formatDate(task.startedAt || task.createdAt) }}</div>
                </div>
                <div class="session-task-card__badges">
                  <StatusBadge :label="taskStatusLabelMap[task.status]" :status="task.status" context="task" />
                  <StatusBadge
                    v-if="task.uploadStatus !== undefined && task.uploadStatus !== null"
                    :label="uploadStatusLabelMap[task.uploadStatus] ?? String(task.uploadStatus)"
                    :status="task.uploadStatus"
                    context="upload"
                  />
                </div>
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
                <el-button size="small" type="primary" @click="openDetail(task)">查看</el-button>
                <el-dropdown trigger="click">
                  <el-button size="small">更多</el-button>
                  <template #dropdown><el-dropdown-menu>
                    <el-dropdown-item v-if="canTriggerSegmentCompleted(task)" :disabled="triggeringSegmentCompletedTaskId === task.id" @click="triggerSegmentCompleted(task)">触发完成事件</el-dropdown-item>
                    <el-dropdown-item v-if="isDeletableTask(task)" :disabled="uploadingTaskId === task.id" @click="uploadTask(task)">上传</el-dropdown-item>
                    <el-dropdown-item v-if="isDeletableTask(task)" divided class="danger-menu-item" :disabled="deleting" @click="openDeleteTaskDialog([task.id])">删除</el-dropdown-item>
                  </el-dropdown-menu></template>
                </el-dropdown>
              </div>
            </article>
          </div>
        </article>
      </div>

      <el-collapse v-else v-model="activeSessionPanels" class="session-collapse">
        <el-collapse-item
          v-for="session in filteredSessions"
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
                <div class="session-title__anchor">主播 · {{ session.anchorName || "未知主播" }}</div>
                <div class="session-title__meta">
                  <span class="monospace">{{ session.roomId }}</span>
                  <span>会话 {{ session.id.slice(0, 8) }}</span>
                </div>
              </div>

              <div class="session-title__stats">
                <StatusBadge :label="session.isRecovering ? '恢复中' : sessionStatusLabelMap[session.status]" :status="session.status" context="session" />
                <span>{{ saveModeLabelMap[session.saveMode] }}</span>
                <span>{{ outputFormatLabelMap[session.outputFormat] }}</span>
                <span>分片 {{ session.segmentCount }}</span>
                <span v-if="session.uploadedSegmentCount > 0 || session.failedUploadSegmentCount > 0 || session.uploadingSegmentCount > 0">
                  上传 {{ session.uploadedSegmentCount }}/{{ session.segmentCount }}
                </span>
                <span>{{ formatFileSize(session.totalFileSizeBytes) }}</span>
              </div>
            </div>
          </template>

          <div class="session-body">
            <el-alert
              v-if="session.isRecovering"
              class="session-recovery-alert"
              type="warning"
              :closable="false"
              show-icon
              title="录制连接正在自动恢复"
              :description="session.recoveryReason || '系统会在直播仍在线时持续重试，并保留当前会话。'"
            />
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
              <el-button type="primary" @click.stop="openSessionDetail(session)">查看会话</el-button>
              <el-dropdown trigger="click" @click.stop>
                <el-button>更多操作</el-button>
                <template #dropdown><el-dropdown-menu>
                  <el-dropdown-item :disabled="uploadingSessionId === session.id" @click="uploadSession(session)">上传会话</el-dropdown-item>
                  <el-dropdown-item v-if="isActiveStatus(session.status)" :disabled="stoppingSessionId === session.id" @click="stopSession(session)">停止会话</el-dropdown-item>
                  <el-dropdown-item divided class="danger-menu-item" :disabled="deleting" @click="openDeleteSessionDialog([session.id])">删除会话</el-dropdown-item>
                </el-dropdown-menu></template>
              </el-dropdown>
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
                      <StatusBadge :label="taskStatusLabelMap[row.status]" :status="row.status" context="task" />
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

                <el-table-column label="上传" width="110">
                  <template #default="{ row }">
                    <StatusBadge
                      v-if="row.uploadStatus !== undefined && row.uploadStatus !== null"
                      :label="uploadStatusLabelMap[row.uploadStatus] ?? String(row.uploadStatus)"
                      :status="row.uploadStatus"
                      context="upload"
                    />
                    <span v-else>-</span>
                  </template>
                </el-table-column>

                <el-table-column label="清晰度" width="120">
                  <template #default="{ row }">
                    <span>{{ formatQualityLabel(row.preferredQuality) }}</span>
                  </template>
                </el-table-column>

                <el-table-column label="输出文件" min-width="280">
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

                <el-table-column label="操作" width="170" fixed="right">
                  <template #default="{ row }">
                    <div class="task-actions-cell">
                      <el-button size="small" type="primary" @click="openDetail(row)">查看</el-button>
                      <el-dropdown trigger="click">
                        <el-button size="small">更多</el-button>
                        <template #dropdown><el-dropdown-menu>
                          <el-dropdown-item v-if="canTriggerSegmentCompleted(row)" :disabled="triggeringSegmentCompletedTaskId === row.id" @click="triggerSegmentCompleted(row)">触发完成事件</el-dropdown-item>
                          <el-dropdown-item v-if="isDeletableTask(row)" :disabled="uploadingTaskId === row.id" @click="uploadTask(row)">上传</el-dropdown-item>
                          <el-dropdown-item v-if="isActiveStatus(row.status) && session.activeSegmentIndex === row.segmentIndex" :disabled="stoppingSessionId === session.id" @click="stopSession(session)">停止会话</el-dropdown-item>
                          <el-dropdown-item v-if="isDeletableTask(row)" divided class="danger-menu-item" :disabled="deleting" @click="openDeleteTaskDialog([row.id])">删除</el-dropdown-item>
                        </el-dropdown-menu></template>
                      </el-dropdown>
                    </div>
                  </template>
                </el-table-column>
              </el-table>
            </div>
          </div>
        </el-collapse-item>
      </el-collapse>

      <div v-if="totalCount > pageSize" class="session-pagination">
        <div v-if="isMobile" class="session-pagination__mobile" aria-label="会话分页">
          <el-button
            class="btn-prev"
            :icon="ArrowLeft"
            :disabled="currentPage <= 1"
            @click="handlePageChange(currentPage - 1)"
          >上一页</el-button>
          <span class="session-pagination__position" aria-live="polite">
            <strong>{{ currentPage }}</strong><span>/ {{ totalPages }}</span>
          </span>
          <el-button
            class="btn-next"
            :disabled="currentPage >= totalPages"
            @click="handlePageChange(currentPage + 1)"
          >下一页 <el-icon class="el-icon--right"><ArrowRight /></el-icon></el-button>
        </div>
        <el-pagination
          v-else
          background
          layout="prev, pager, next"
          :current-page="currentPage"
          :page-size="pageSize"
          :page-count="totalPages"
          @current-change="handlePageChange"
        />
      </div>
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
          <h3 class="delete-dialog__title">按条件清理录制会话</h3>
        </div>
      </template>

      <div class="delete-dialog__body">
        <div class="delete-dialog__lead">
          条件会同时作用于手动清理和保留清理：只有当会话下所有分片都满足所选条件时，才会命中删除。
        </div>

        <el-form label-position="top">
          <el-form-item label="视频文件条件">
            <el-select
              v-model="conditionalFilter.videoFileCondition"
              placeholder="请选择文件条件"
              style="width: 100%"
            >
              <el-option
                v-for="option in conditionalVideoFileOptions"
                :key="option.value"
                :label="option.label"
                :value="option.value"
              />
            </el-select>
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
          <p>空会话不会参与这里的文件/状态条件匹配，请继续使用“清理无分片会话”单独处理。</p>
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

.record-ops-grid {
  display: grid;
  gap: 18px;
}

.record-feature-strip {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 16px;
}

.record-feature-card {
  display: grid;
  gap: 10px;
  padding: 20px;
  border-radius: var(--radius-md);
  border: 1px solid var(--border-subtle);
  background: var(--surface);
  box-shadow: var(--shadow-sm);
}

.record-feature-card__eyebrow {
  color: var(--accent);
  font-size: 11px;
  font-weight: 700;
  letter-spacing: 0.12em;
  text-transform: uppercase;
}

.record-feature-card__title {
  color: var(--text-primary);
  font-size: 16px;
  font-weight: 700;
}

.record-feature-card__description {
  margin: 0;
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.75;
}

.header-actions {
  align-self: center;
}

.page-error-alert,
.page-stream-alert {
  border-radius: 14px;
}

.cleanup-status-card {
  border: 1px solid var(--border-subtle);
}

.operation-jobs-stack {
  display: flex;
  flex-direction: column;
  gap: 10px;
  margin-bottom: 16px;
}

.cleanup-status-card__header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 16px;
}

.cleanup-status-card__eyebrow {
  font-size: 12px;
  font-weight: 700;
  letter-spacing: 0.08em;
  text-transform: uppercase;
  color: var(--text-muted);
}

.cleanup-status-card__title {
  margin-top: 6px;
  color: var(--text-primary);
  font-size: 16px;
  font-weight: 700;
}

.cleanup-status-card__actions {
  display: flex;
  align-items: center;
  gap: 10px;
}

.cleanup-status-card__meta {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  margin-top: 12px;
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.7;
}

.cleanup-status-card__error {
  margin-top: 12px;
  color: var(--danger);
  font-size: 13px;
  line-height: 1.7;
  white-space: pre-wrap;
}

.cleanup-status-card__warnings {
  margin: 12px 0 0;
  padding-left: 18px;
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.7;
}

.tasks-table-shell {
  overflow-x: auto;
}

.sessions-card :deep(.el-card__body) {
  padding-top: 18px;
}

.session-pagination {
  display: flex;
  justify-content: center;
  width: 100%;
  min-width: 0;
  margin-top: 20px;
}

.session-pagination__mobile {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto minmax(0, 1fr);
  align-items: center;
  gap: 8px;
  width: 100%;
  min-width: 0;
}

.session-pagination__mobile :deep(.el-button) {
  width: 100%;
  min-width: 0;
  margin: 0;
}

.session-pagination__position {
  display: inline-flex;
  align-items: baseline;
  justify-content: center;
  gap: 4px;
  min-width: 54px;
  color: var(--text-muted);
  font-size: 11px;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}

.session-pagination__position strong {
  color: var(--text-primary);
  font-size: 14px;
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

.session-card__anchor,
.session-title__anchor {
  margin-top: 4px;
  color: var(--text-secondary);
  font-size: 12px;
  line-height: 1.45;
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

.session-task-card__badges {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-shrink: 0;
}

.session-task-card__progress {
  display: grid;
  gap: 8px;
}

.nested-table {
  border-radius: 12px;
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
  .record-feature-strip {
    grid-template-columns: 1fr;
  }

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
