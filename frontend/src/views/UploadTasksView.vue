<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { useRouter } from "vue-router";
import { ElMessage, ElMessageBox } from "element-plus";
import { Bell, CircleCheck, CircleClose, UploadFilled } from "@element-plus/icons-vue";
import apiClient, { getApiErrorMessage } from "@/api/client";
import EmptyState from "@/components/ui/EmptyState.vue";
import MetricCard from "@/components/ui/MetricCard.vue";
import PlatformMark from "@/components/ui/PlatformMark.vue";
import StatusBadge from "@/components/ui/StatusBadge.vue";
import { useJobSubmission } from "@/composables/useJobSubmission";
import { useViewport } from "@/composables/useViewport";
import type {
  RecordArtifactUploadBatchResult,
  RecordArtifactUploadItemResult,
  UploadQueueHealth,
  UploadTaskItem,
  UploadTaskListResponse
} from "@/types";
import {
  platformLabelMap,
  uploadStatusLabelMap
} from "@/types";

const router = useRouter();
const { isWideDesktop } = useViewport();
const { submitJob } = useJobSubmission();
const initialLoading = ref(false);
const refreshing = ref(false);
const loadError = ref("");
const items = ref<UploadTaskItem[]>([]);
const totalCount = ref(0);
const notUploadedCount = ref(0);
const failedArtifactCount = ref(0);
const succeededCount = ref(0);
const failedCount = ref(0);
const queuedCount = ref(0);
const uploadingCount = ref(0);
const waitingRetryCount = ref(0);
const matchingRetryableCount = ref(0);
const queueHealth = ref<UploadQueueHealth>({ state: "Healthy", isPaused: false });
const uploadStatusFilter = ref<number | null>(null);
const taskSearch = ref("");
const currentPage = ref(1);
const pageSize = computed(() => isWideDesktop.value ? 50 : 12);
const uploadingTaskId = ref<string | null>(null);
const retryingFailed = ref(false);
const uploadingAllPending = ref(false);
let refreshTimer: number | null = null;
let activeRequest: AbortController | null = null;
let requestSerial = 0;
let appMain: HTMLElement | null = null;
let searchTimer: number | null = null;

const filterOptions = [
  { label: "全部", value: null as number | null },
  { label: "待上传", value: 0 },
  { label: "已上传", value: 1 },
  { label: "上传失败", value: 2 },
  { label: "上传中", value: 3 },
  { label: "排队中", value: 4 },
  { label: "等待重试", value: 5 }
];

const totalPages = computed(() => Math.max(1, Math.ceil(totalCount.value / pageSize.value)));
const filteredItems = computed(() => items.value);

function mergeItems(nextItems: UploadTaskItem[]) {
  const previousById = new Map(items.value.map((item) => [item.recordTaskId, item]));
  return nextItems.map((item) => {
    const previous = previousById.get(item.recordTaskId);
    return previous && JSON.stringify(previous) === JSON.stringify(item) ? previous : item;
  });
}

function stopRefreshTimer() {
  if (refreshTimer !== null) {
    window.clearTimeout(refreshTimer);
    refreshTimer = null;
  }
}

function scheduleRefresh() {
  stopRefreshTimer();
  if (document.visibilityState !== "visible") {
    return;
  }

  const hasActiveJobs = queuedCount.value + uploadingCount.value + waitingRetryCount.value > 0;
  refreshTimer = window.setTimeout(async () => {
    await loadUploadStatus({ background: true, preserveScroll: true });
    scheduleRefresh();
  }, hasActiveJobs ? 5000 : 15000);
}

async function loadUploadStatus(options: { background?: boolean; cancelPrevious?: boolean; preserveScroll?: boolean } = {}) {
  if (activeRequest && !options.cancelPrevious) {
    return;
  }

  activeRequest?.abort();
  const controller = new AbortController();
  activeRequest = controller;
  const serial = ++requestSerial;
  const isInitial = items.value.length === 0 && !options.background;
  initialLoading.value = isInitial;
  refreshing.value = !isInitial;
  if (!options.background) {
    loadError.value = "";
  }
  const scrollTop = appMain?.scrollTop ?? 0;

  try {
    const params: Record<string, string | number> = {
      skip: (currentPage.value - 1) * pageSize.value,
      take: pageSize.value
    };
    if (uploadStatusFilter.value !== null) {
      params.uploadStatus = uploadStatusFilter.value;
    }
    if (taskSearch.value.trim()) {
      params.query = taskSearch.value.trim();
    }

    const { data } = await apiClient.get<UploadTaskListResponse>("/record-tasks/upload-status", {
      params,
      signal: controller.signal
    });
    if (serial !== requestSerial) {
      return;
    }

    const maxPage = Math.max(1, Math.ceil(data.totalCount / pageSize.value));
    if (currentPage.value > maxPage) {
      currentPage.value = maxPage;
      queueMicrotask(() => void loadUploadStatus({ cancelPrevious: true, preserveScroll: true }));
      return;
    }

    items.value = mergeItems(data.items);
    totalCount.value = data.totalCount;
    notUploadedCount.value = data.notUploadedCount;
    failedArtifactCount.value = data.failedArtifactCount;
    succeededCount.value = data.succeededCount;
    failedCount.value = data.failedCount;
    queuedCount.value = data.queuedCount;
    uploadingCount.value = data.uploadingCount;
    waitingRetryCount.value = data.waitingRetryCount;
    matchingRetryableCount.value = data.matchingRetryableCount ?? 0;
    queueHealth.value = data.queueHealth ?? { state: "Healthy", isPaused: false };
    await nextTick();
    if (options.preserveScroll !== false && appMain) {
      appMain.scrollTop = scrollTop;
    }
  } catch (error) {
    if (controller.signal.aborted) {
      return;
    }
    loadError.value = getApiErrorMessage(error, "上传任务列表加载失败，请稍后重试。");
  } finally {
    if (serial === requestSerial) {
      activeRequest = null;
      initialLoading.value = false;
      refreshing.value = false;
    }
  }
}

function handleFilterChange() {
  currentPage.value = 1;
  void loadUploadStatus({ cancelPrevious: true, preserveScroll: true });
}

function handlePageChange(page: number) {
  currentPage.value = page;
  void loadUploadStatus({ cancelPrevious: true, preserveScroll: false }).then(() => {
    document.querySelector(".upload-card")?.scrollIntoView({ block: "start" });
  });
}

async function uploadTask(task: UploadTaskItem) {
  uploadingTaskId.value = task.recordTaskId;

  try {
    const retrying = [2, 5].includes(task.uploadStatus);
    const endpoint = retrying
      ? `/record-tasks/${task.recordTaskId}/upload/retry`
      : `/record-tasks/${task.recordTaskId}/upload`;
    await submitJob(endpoint, undefined, {
      successMessage: "上传已提交到后台，可在进度卡片中查看或取消。",
      onSettled: () => {
        void loadUploadStatus({ cancelPrevious: true, preserveScroll: true });
      }
    });
  } finally {
    uploadingTaskId.value = null;
  }
}

async function retryAllFailed() {
  const retryableCount = matchingRetryableCount.value;
  if (retryableCount === 0) {
    ElMessage.info("当前筛选条件下没有可重试任务。");
    return;
  }

  try {
    await ElMessageBox.confirm(
      `将立即重试全部 ${retryableCount} 个匹配任务，不受当前分页限制。`,
      "重试全部匹配任务",
      { confirmButtonText: "确认重试", cancelButtonText: "取消", type: "warning" }
    );
  } catch {
    return;
  }
  retryingFailed.value = true;

  try {
    const status = [2, 5].includes(uploadStatusFilter.value ?? -1) ? uploadStatusFilter.value : null;
    await submitJob(
      "/record-tasks/upload/retry",
      {
        uploadStatus: status,
        query: taskSearch.value.trim() || null
      },
      {
        successMessage: "批量重试已提交到后台，可在进度卡片中查看或取消。",
        onSettled: () => {
          void loadUploadStatus({ cancelPrevious: true, preserveScroll: true });
        }
      }
    );
  } finally {
    retryingFailed.value = false;
  }
}

async function uploadAllPending() {
  const pendingItems = items.value.filter(item => item.uploadStatus === 0);
  if (pendingItems.length === 0) {
    ElMessage.info("当前没有待上传的任务。");
    return;
  }

  uploadingAllPending.value = true;
  let submittedCount = 0;

  try {
    // Each item becomes its own cancellable background job instead of one long blocking loop.
    for (const item of pendingItems) {
      const job = await submitJob(`/record-tasks/${item.recordTaskId}/upload`, undefined, {
        successMessage: "启动成功",
        onSettled: () => {
          void loadUploadStatus({ cancelPrevious: true, preserveScroll: true });
        }
      });

      if (job) {
        submittedCount++;
      }
    }

    ElMessage[submittedCount > 0 ? "success" : "warning"](
      `批量上传已提交 ${submittedCount}/${pendingItems.length} 个后台任务，可在进度卡片中逐个取消。`
    );
    await loadUploadStatus({ cancelPrevious: true, preserveScroll: true });
  } finally {
    uploadingAllPending.value = false;
  }
}

function openDetail(task: UploadTaskItem) {
  router.push({ name: "record-task-detail", params: { id: task.recordTaskId } });
}

function canUpload(task: UploadTaskItem) {
  return ![1, 3, 4].includes(task.uploadStatus);
}

function isUploadInProgress(task: UploadTaskItem) {
  return [3, 4, 5].includes(task.uploadStatus);
}

function formatDate(value?: string) {
  return value ? new Date(value).toLocaleString() : "-";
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

function formatProgress(value?: number) {
  return typeof value === "number" && Number.isFinite(value)
    ? `${Math.max(0, Math.min(100, value)).toFixed(1)}%`
    : "-";
}

function handleVisibilityChange() {
  if (document.visibilityState === "visible") {
    void loadUploadStatus({ background: true, preserveScroll: true }).finally(scheduleRefresh);
  } else {
    stopRefreshTimer();
  }
}

async function resumeQueue() {
  try {
    const { data } = await apiClient.post<UploadQueueHealth>("/upload-queue/openlist/resume");
    queueHealth.value = data;
    ElMessage.success("OpenList 认证成功，上传队列已恢复。");
    await loadUploadStatus({ cancelPrevious: true, preserveScroll: true });
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "OpenList 仍不可用，请检查账号、密码和限流状态。"));
  }
}

watch(isWideDesktop, () => {
  currentPage.value = 1;
  void loadUploadStatus({ cancelPrevious: true, preserveScroll: true }).finally(scheduleRefresh);
});

watch(taskSearch, () => {
  if (searchTimer !== null) {
    window.clearTimeout(searchTimer);
  }
  searchTimer = window.setTimeout(() => {
    currentPage.value = 1;
    void loadUploadStatus({ cancelPrevious: true, preserveScroll: true }).finally(scheduleRefresh);
  }, 350);
});

onMounted(async () => {
  appMain = document.querySelector<HTMLElement>(".app-main");
  document.addEventListener("visibilitychange", handleVisibilityChange);
  await loadUploadStatus();
  scheduleRefresh();
});

onBeforeUnmount(() => {
  stopRefreshTimer();
  if (searchTimer !== null) {
    window.clearTimeout(searchTimer);
  }
  activeRequest?.abort();
  document.removeEventListener("visibilitychange", handleVisibilityChange);
});
</script>

<template>
  <div class="page-stack">
    <div class="page-header">
      <div>
        <div class="page-kicker">录制工作台</div>
        <h1 class="page-title">上传任务</h1>
        <p class="page-subtitle">
          查看所有录制分片的上传状态，支持按状态筛选、单任务上传及批量重试失败任务。
        </p>
      </div>

      <div class="page-toolbar">
        <el-button @click="router.push({ name: 'record-tasks' })">录制任务</el-button>
        <el-button :loading="refreshing" @click="loadUploadStatus({ cancelPrevious: true, preserveScroll: true })">刷新列表</el-button>
      </div>
    </div>

    <el-alert v-if="loadError" class="page-error-alert" type="error" :closable="false" show-icon :title="loadError" />

    <div v-if="queueHealth.isPaused" class="queue-health-banner" role="status">
      <div>
        <strong>{{ queueHealth.state === "RateLimited" ? "OpenList 正在限流" : queueHealth.state === "Disabled" ? "上传队列已暂停" : "OpenList 认证需要处理" }}</strong>
        <p>{{ queueHealth.reason || "队列已停止发起新请求，任务重试次数不会继续消耗。" }}</p>
        <span v-if="queueHealth.retryAt">预计可重试：{{ formatDate(queueHealth.retryAt) }}</span>
      </div>
      <el-button v-if="queueHealth.state !== 'Disabled'" type="primary" @click="resumeQueue">验证并恢复队列</el-button>
    </div>

    <div class="stats-grid">
      <MetricCard label="全部任务" :value="totalCount" :description="`已完成 ${succeededCount} 个`" :icon="Bell" />
      <MetricCard label="待上传" :value="notUploadedCount" description="尚未进入上传队列" :icon="UploadFilled" />
      <MetricCard label="队列处理中" :value="queuedCount + uploadingCount" :description="`排队 ${queuedCount} · 上传中 ${uploadingCount}`" :icon="CircleCheck" />
      <MetricCard
        label="需要处理"
        :value="failedCount + failedArtifactCount + waitingRetryCount"
        :description="`上传失败 ${failedCount} · 失败残片 ${failedArtifactCount} · 等待重试 ${waitingRetryCount}`"
        :icon="CircleClose"
      />
    </div>

    <el-card class="surface-card upload-card" shadow="never">
      <div class="toolbar-row">
        <div>
          <h3 class="section-title">上传队列</h3>
          <p class="section-subtitle">按状态和文件信息定位任务，批量重试会处理全部匹配结果。</p>
        </div>
        <div class="toolbar-row__actions">
          <el-button
            type="primary"
            plain
            :loading="uploadingAllPending"
            @click="uploadAllPending"
          >
            上传本页待上传
          </el-button>
          <el-button
            type="warning"
            plain
            :loading="retryingFailed"
            @click="retryAllFailed"
          >
            重试全部匹配
          </el-button>
        </div>
      </div>

      <div class="list-filterbar">
        <el-input v-model="taskSearch" clearable placeholder="搜索直播间、任务、文件或远端路径" />
        <el-select v-model="uploadStatusFilter" placeholder="全部状态" aria-label="上传状态筛选" @change="handleFilterChange">
          <el-option v-for="opt in filterOptions" :key="String(opt.value)" :label="opt.label" :value="opt.value" />
        </el-select>
        <span class="list-filterbar__count">本页 {{ filteredItems.length }} / 共 {{ totalCount }}</span>
      </div>

      <el-skeleton v-if="initialLoading && items.length === 0" :rows="6" animated />

      <EmptyState
        v-else-if="filteredItems.length === 0"
        :title="items.length === 0 ? '暂无上传任务' : '没有匹配的上传任务'"
        :description="items.length === 0 ? '当前状态下没有可展示的上传记录。' : '请调整搜索关键词。'"
        action-text="刷新列表"
        @action="loadUploadStatus"
      />

      <template v-else>
        <div v-if="!isWideDesktop" class="upload-card-list">
          <article v-for="row in filteredItems" :key="row.recordTaskId" class="upload-item-card">
            <div class="upload-item-card__header">
              <div class="upload-item-card__identity">
                <strong>{{ row.liveRoomTitle }}</strong>
                <span class="platform-line"><PlatformMark :name="platformLabelMap[row.platform] ?? '-'" /> · {{ row.roomId }} · 分片 #{{ row.segmentIndex }}</span>
              </div>
              <StatusBadge
                :label="uploadStatusLabelMap[row.uploadStatus]"
                :status="row.uploadStatus"
                context="upload"
              />
            </div>

            <div class="upload-item-card__section">
              <span class="upload-item-card__label">本地文件</span>
              <span class="monospace path-text">{{ row.filePath || "-" }}</span>
              <span class="cell-subtitle">{{ formatFileSize(row.fileSizeBytes) }}</span>
            </div>

            <div v-if="isUploadInProgress(row)" class="upload-item-card__progress">
              <el-progress :percentage="Math.round(row.uploadProgressPercent || 0)" :stroke-width="7" :show-text="false" />
              <span>{{ formatProgress(row.uploadProgressPercent) }} · 第 {{ row.uploadAttemptCount || 0 }} 次</span>
            </div>

            <dl class="upload-item-card__facts">
              <div><dt>上传方式</dt><dd>{{ row.lastUploadProvider || "-" }}</dd></div>
              <div><dt>上传时间</dt><dd>{{ formatDate(row.lastUploadedAt) }}</dd></div>
            </dl>

            <div v-if="row.remoteVideoPath" class="upload-item-card__section">
              <span class="upload-item-card__label">远端路径</span>
              <span class="monospace path-text">{{ row.remoteVideoPath }}</span>
            </div>
            <div v-if="row.uploadErrorMessage" class="upload-item-card__error">{{ row.uploadErrorMessage }}</div>

            <div class="upload-item-card__actions">
              <el-button type="primary" plain @click="openDetail(row)">查看详情</el-button>
              <el-button
                v-if="canUpload(row)"
                type="primary"
                :loading="uploadingTaskId === row.recordTaskId"
                @click="uploadTask(row)"
              >{{ [2, 5].includes(row.uploadStatus) ? "立即重试" : "立即上传" }}</el-button>
            </div>
          </article>
        </div>

        <div v-else class="upload-table-shell">
          <el-table
            :data="filteredItems"
            class="premium-table upload-table"
            table-layout="fixed"
            row-key="recordTaskId"
          >
            <el-table-column label="直播间" min-width="170">
              <template #default="{ row }">
                <div>
                  <div class="cell-primary">{{ row.liveRoomTitle }}</div>
                  <div class="cell-subtitle platform-line"><PlatformMark :name="platformLabelMap[row.platform] ?? '-'" /> · <span class="monospace">{{ row.roomId }}</span> · #{{ row.segmentIndex }}</div>
                </div>
              </template>
            </el-table-column>

            <el-table-column label="文件" min-width="220">
              <template #default="{ row }">
                <div class="monospace path-text">{{ row.filePath || "-" }}</div>
                <div class="cell-subtitle">{{ formatFileSize(row.fileSizeBytes) }}</div>
              </template>
            </el-table-column>

            <el-table-column label="状态与进度" min-width="170">
              <template #default="{ row }">
                <StatusBadge
                  :label="uploadStatusLabelMap[row.uploadStatus]"
                  :status="row.uploadStatus"
                  context="upload"
                />
                <div v-if="isUploadInProgress(row)" class="table-progress">
                  <el-progress
                    :percentage="Math.round(row.uploadProgressPercent || 0)"
                    :stroke-width="6"
                    :show-text="false"
                  />
                  <div class="cell-subtitle">
                    {{ formatProgress(row.uploadProgressPercent) }} · 第 {{ row.uploadAttemptCount || 0 }} 次
                  </div>
                  <div v-if="row.nextUploadAttemptAt" class="cell-subtitle">
                    下次：{{ formatDate(row.nextUploadAttemptAt) }}
                  </div>
                </div>
              </template>
            </el-table-column>

            <el-table-column label="远端结果" min-width="220">
              <template #default="{ row }">
                <div class="monospace path-text">{{ row.remoteVideoPath || "-" }}</div>
                <div class="cell-subtitle">{{ row.lastUploadProvider || "-" }} · {{ formatDate(row.lastUploadedAt) }}</div>
                <div v-if="row.uploadErrorMessage" class="error-text">{{ row.uploadErrorMessage }}</div>
              </template>
            </el-table-column>

            <el-table-column label="操作" width="160" align="right">
              <template #default="{ row }">
                <div class="task-actions-cell">
                  <el-button size="small" type="primary" @click="openDetail(row)">查看</el-button>
                  <el-button
                    v-if="canUpload(row)"
                    size="small"
                    :loading="uploadingTaskId === row.recordTaskId"
                    @click="uploadTask(row)"
                  >{{ [2, 5].includes(row.uploadStatus) ? "重试" : "上传" }}</el-button>
                </div>
              </template>
            </el-table-column>
          </el-table>
        </div>

        <div v-if="totalPages > 1" class="pagination-row">
          <el-pagination
            background
            layout="prev, pager, next"
            :page-size="pageSize"
            :total="totalCount"
            :current-page="currentPage"
            @current-change="handlePageChange"
          />
        </div>
      </template>
    </el-card>
  </div>
</template>

<style scoped>
.page-stack {
  display: grid;
  gap: 24px;
}

.page-error-alert {
  border-radius: 14px;
}

.queue-health-banner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 18px;
  padding: 16px 18px;
  border: 1px solid color-mix(in srgb, var(--el-color-warning) 34%, var(--border-subtle));
  border-radius: 14px;
  background: color-mix(in srgb, var(--el-color-warning) 9%, var(--surface-card));
}

.queue-health-banner > div {
  min-width: 0;
}

.queue-health-banner strong {
  display: block;
  color: var(--text-primary);
}

.queue-health-banner p {
  margin: 4px 0 0;
  color: var(--text-secondary);
  line-height: 1.55;
  overflow-wrap: anywhere;
}

.queue-health-banner span {
  display: block;
  margin-top: 4px;
  color: var(--text-tertiary);
  font-size: 12px;
}

@media (max-width: 767px) {
  .queue-health-banner {
    align-items: stretch;
    flex-direction: column;
  }
}

.stats-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(140px, 1fr));
  gap: 10px;
}

.upload-card :deep(.el-card__body) {
  padding-top: 18px;
}

.toolbar-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  margin-bottom: 18px;
  padding-bottom: 18px;
  border-bottom: 1px solid var(--border-subtle);
  flex-wrap: wrap;
}

.toolbar-row__actions {
  display: flex;
  align-items: center;
  gap: 10px;
}

.upload-table-shell {
  min-width: 0;
}

.upload-table { border-radius: 12px; }

.table-progress {
  margin-top: 9px;
}

.pagination-row {
  display: flex;
  justify-content: center;
  padding-top: 18px;
}

.path-text {
  font-size: 12px;
  color: var(--text-secondary);
  line-height: 1.6;
}

.error-text {
  font-size: 12px;
  color: var(--danger);
  line-height: 1.5;
}

.task-actions-cell {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: nowrap;
  white-space: nowrap;
  justify-content: flex-end;
}

.upload-card-list {
  display: grid;
  gap: 12px;
}

.upload-item-card {
  min-width: 0;
  padding: 16px;
  border: 1px solid var(--border-subtle);
  border-radius: 14px;
  background: var(--surface-raised);
}

.upload-item-card__header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 12px;
}

.upload-item-card__identity {
  display: grid;
  min-width: 0;
  gap: 4px;
}

.upload-item-card__identity span,
.upload-item-card__label,
.upload-item-card__progress span,
.upload-item-card__facts dt {
  color: var(--text-secondary);
  font-size: 12px;
}

.upload-item-card__section {
  display: grid;
  min-width: 0;
  gap: 3px;
  margin-top: 14px;
}

.upload-item-card__progress {
  display: grid;
  gap: 5px;
  margin-top: 14px;
}

.upload-item-card__facts {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px;
  margin: 14px 0 0;
}

.upload-item-card__facts div {
  min-width: 0;
  padding: 10px;
  border-radius: 10px;
  background: var(--surface-muted);
}

.upload-item-card__facts dt,
.upload-item-card__facts dd {
  margin: 0;
}

.upload-item-card__facts dd {
  margin-top: 4px;
  overflow-wrap: anywhere;
}

.upload-item-card__error {
  margin-top: 12px;
  padding: 10px 12px;
  border-radius: 10px;
  color: var(--danger);
  background: color-mix(in srgb, var(--danger) 9%, transparent);
  overflow-wrap: anywhere;
}

.upload-item-card__actions {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px;
  margin-top: 16px;
}

.upload-item-card__actions :deep(.el-button) {
  width: 100%;
  margin: 0;
}

.upload-item-card__actions :deep(.el-button:only-child) {
  grid-column: 1 / -1;
}

.path-text {
  overflow-wrap: anywhere;
  word-break: break-word;
}

.task-actions-cell :deep(.el-button) {
  margin: 0;
}
</style>
