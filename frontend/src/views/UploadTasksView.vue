<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { useRouter } from "vue-router";
import { ElMessage } from "element-plus";
import { Bell, CircleCheck, CircleClose, UploadFilled } from "@element-plus/icons-vue";
import apiClient, { getApiErrorMessage } from "@/api/client";
import EmptyState from "@/components/ui/EmptyState.vue";
import MetricCard from "@/components/ui/MetricCard.vue";
import StatusBadge from "@/components/ui/StatusBadge.vue";
import type { RecordArtifactUploadItemResult, UploadTaskItem, UploadTaskListResponse } from "@/types";
import {
  platformLabelMap,
  uploadStatusLabelMap
} from "@/types";

const router = useRouter();
const loading = ref(false);
const loadError = ref("");
const items = ref<UploadTaskItem[]>([]);
const totalCount = ref(0);
const notUploadedCount = ref(0);
const succeededCount = ref(0);
const failedCount = ref(0);
const queuedCount = ref(0);
const uploadingCount = ref(0);
const waitingRetryCount = ref(0);
const uploadStatusFilter = ref<number | null>(null);
const currentPage = ref(1);
const pageSize = 50;
const uploadingTaskId = ref<string | null>(null);
const retryingFailed = ref(false);
const uploadingAllPending = ref(false);
let refreshTimer: number | null = null;

const filterOptions = [
  { label: "全部", value: null as number | null },
  { label: "待上传", value: 0 },
  { label: "已上传", value: 1 },
  { label: "上传失败", value: 2 },
  { label: "上传中", value: 3 },
  { label: "排队中", value: 4 },
  { label: "等待重试", value: 5 }
];

const totalPages = computed(() => Math.max(1, Math.ceil(totalCount.value / pageSize)));

async function loadUploadStatus() {
  loading.value = true;
  loadError.value = "";

  try {
    const params: Record<string, string | number> = {
      skip: (currentPage.value - 1) * pageSize,
      take: pageSize
    };
    if (uploadStatusFilter.value !== null) {
      params.uploadStatus = uploadStatusFilter.value;
    }

    const { data } = await apiClient.get<UploadTaskListResponse>("/record-tasks/upload-status", { params });
    items.value = data.items;
    totalCount.value = data.totalCount;
    notUploadedCount.value = data.notUploadedCount;
    succeededCount.value = data.succeededCount;
    failedCount.value = data.failedCount;
    queuedCount.value = data.queuedCount;
    uploadingCount.value = data.uploadingCount;
    waitingRetryCount.value = data.waitingRetryCount;
  } catch (error) {
    loadError.value = getApiErrorMessage(error, "上传任务列表加载失败，请稍后重试。");
  } finally {
    loading.value = false;
  }
}

function handleFilterChange() {
  currentPage.value = 1;
  loadUploadStatus();
}

function handlePageChange(page: number) {
  currentPage.value = page;
  loadUploadStatus();
}

async function uploadTask(task: UploadTaskItem) {
  uploadingTaskId.value = task.recordTaskId;

  try {
    const { data } = await apiClient.post<RecordArtifactUploadItemResult>(`/record-tasks/${task.recordTaskId}/upload`);
    ElMessage[data.success ? "success" : "warning"](data.message);
    await loadUploadStatus();
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "上传失败，请稍后重试。"));
  } finally {
    uploadingTaskId.value = null;
  }
}

async function retryAllFailed() {
  const failedItems = items.value.filter(item => item.uploadStatus === 2);
  if (failedItems.length === 0) {
    ElMessage.info("当前没有上传失败的任务。");
    return;
  }

  retryingFailed.value = true;
  let successCount = 0;
  let failCount = 0;

  try {
    for (const item of failedItems) {
      try {
        const { data } = await apiClient.post<RecordArtifactUploadItemResult>(`/record-tasks/${item.recordTaskId}/upload`);
        if (data.success) {
          successCount++;
        } else {
          failCount++;
        }
      } catch {
        failCount++;
      }
    }

    ElMessage[successCount > 0 ? "success" : "warning"](
      `重试请求已处理：已受理 ${successCount}，失败 ${failCount}。`
    );
    await loadUploadStatus();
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
  let successCount = 0;
  let failCount = 0;

  try {
    for (const item of pendingItems) {
      try {
        const { data } = await apiClient.post<RecordArtifactUploadItemResult>(`/record-tasks/${item.recordTaskId}/upload`);
        if (data.success) {
          successCount++;
        } else {
          failCount++;
        }
      } catch {
        failCount++;
      }
    }

    ElMessage[successCount > 0 ? "success" : "warning"](
      `批量上传请求已处理：已受理 ${successCount}，失败 ${failCount}。`
    );
    await loadUploadStatus();
  } finally {
    uploadingAllPending.value = false;
  }
}

function openDetail(task: UploadTaskItem) {
  router.push({ name: "record-task-detail", params: { id: task.recordTaskId } });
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

onMounted(() => {
  void loadUploadStatus();
  refreshTimer = window.setInterval(() => {
    if (!loading.value && !uploadingTaskId.value && !retryingFailed.value && !uploadingAllPending.value) {
      void loadUploadStatus();
    }
  }, 5000);
});

onBeforeUnmount(() => {
  if (refreshTimer !== null) {
    window.clearInterval(refreshTimer);
  }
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
        <el-button @click="loadUploadStatus">刷新列表</el-button>
      </div>
    </div>

    <el-alert v-if="loadError" class="page-error-alert" type="error" :closable="false" show-icon :title="loadError" />

    <div class="stats-grid">
      <MetricCard label="总计" :value="totalCount" description="所有有录制结果的分片" :icon="Bell" />
      <MetricCard label="待上传" :value="notUploadedCount" description="尚未上传的分片" :icon="UploadFilled" />
      <MetricCard label="已上传" :value="succeededCount" description="上传成功的分片" :icon="CircleCheck" />
      <MetricCard label="上传失败" :value="failedCount" description="上传失败的分片" :icon="CircleClose" />
      <MetricCard label="队列处理中" :value="queuedCount + uploadingCount" description="排队或正在由 OpenList 复制" :icon="UploadFilled" />
      <MetricCard label="等待重试" :value="waitingRetryCount" description="按退避策略等待下一次尝试" :icon="Bell" />
    </div>

    <el-card class="surface-card upload-card" shadow="never">
      <div class="toolbar-row">
        <div class="toolbar-row__filter">
          <span class="filter-label">上传状态</span>
          <el-radio-group
            v-model="uploadStatusFilter"
            size="small"
            @change="handleFilterChange"
          >
            <el-radio-button
              v-for="opt in filterOptions"
              :key="String(opt.value)"
              :value="opt.value"
            >
              {{ opt.label }}
            </el-radio-button>
          </el-radio-group>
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
            重试本页失败
          </el-button>
        </div>
      </div>

      <EmptyState
        v-if="!loading && items.length === 0"
        title="暂无上传任务"
        description="当前筛选条件下没有可展示的上传记录。"
        action-text="刷新列表"
        @action="loadUploadStatus"
      />

      <template v-else>
        <div class="table-scroll-shell">
          <el-table
            :data="items"
            v-loading="loading"
            class="premium-table upload-table"
            table-layout="auto"
            row-key="recordTaskId"
          >
            <el-table-column label="直播间" min-width="160">
              <template #default="{ row }">
                <div>
                  <div class="cell-primary">{{ row.liveRoomTitle }}</div>
                  <div class="cell-subtitle monospace">{{ row.roomId }}</div>
                </div>
              </template>
            </el-table-column>

            <el-table-column label="平台" width="100">
              <template #default="{ row }">
                {{ platformLabelMap[row.platform] ?? "-" }}
              </template>
            </el-table-column>

            <el-table-column label="分片" width="80">
              <template #default="{ row }">
                <span class="monospace">#{{ row.segmentIndex }}</span>
              </template>
            </el-table-column>

            <el-table-column label="文件" min-width="260">
              <template #default="{ row }">
                <div class="monospace path-text">{{ row.filePath || "-" }}</div>
                <div class="cell-subtitle">{{ formatFileSize(row.fileSizeBytes) }}</div>
              </template>
            </el-table-column>

            <el-table-column label="上传状态" width="120">
              <template #default="{ row }">
                <StatusBadge
                  :label="uploadStatusLabelMap[row.uploadStatus]"
                  :status="row.uploadStatus"
                  context="upload"
                />
              </template>
            </el-table-column>

            <el-table-column label="进度 / 重试" width="150">
              <template #default="{ row }">
                <div v-if="row.uploadStatus === 3 || row.uploadStatus === 4 || row.uploadStatus === 5">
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
                <span v-else>-</span>
              </template>
            </el-table-column>

            <el-table-column label="上传方式" width="100">
              <template #default="{ row }">
                {{ row.lastUploadProvider || "-" }}
              </template>
            </el-table-column>

            <el-table-column label="远端路径" min-width="220">
              <template #default="{ row }">
                <div class="monospace path-text">{{ row.remoteVideoPath || "-" }}</div>
              </template>
            </el-table-column>

            <el-table-column label="上传时间" width="170">
              <template #default="{ row }">
                {{ formatDate(row.lastUploadedAt) }}
              </template>
            </el-table-column>

            <el-table-column label="上传错误" min-width="160">
              <template #default="{ row }">
                <span class="error-text">{{ row.uploadErrorMessage || "-" }}</span>
              </template>
            </el-table-column>

            <el-table-column label="操作" width="180" fixed="right">
              <template #default="{ row }">
                <div class="task-actions-cell">
                  <el-button size="small" @click="openDetail(row)">详情</el-button>
                  <el-button
                    v-if="row.uploadStatus !== 1 && row.uploadStatus !== 3 && row.uploadStatus !== 4 && row.uploadStatus !== 5"
                    size="small"
                    type="primary"
                    :loading="uploadingTaskId === row.recordTaskId"
                    @click="uploadTask(row)"
                  >
                    {{ row.uploadStatus === 2 ? "重试" : "上传" }}
                  </el-button>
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

.stats-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 16px;
}

@media (max-width: 960px) {
  .stats-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}

@media (max-width: 640px) {
  .stats-grid {
    grid-template-columns: 1fr;
  }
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

.toolbar-row__filter {
  display: flex;
  align-items: center;
  gap: 12px;
}

.filter-label {
  font-size: 13px;
  font-weight: 600;
  color: var(--text-secondary);
  white-space: nowrap;
}

.toolbar-row__actions {
  display: flex;
  align-items: center;
  gap: 10px;
}

.table-scroll-shell {
  overflow-x: auto;
}

.upload-table {
  min-width: 1200px;
  border-radius: 12px;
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
}

.task-actions-cell :deep(.el-button) {
  margin: 0;
}
</style>
