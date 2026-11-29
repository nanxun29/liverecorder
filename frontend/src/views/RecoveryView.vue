<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { ElMessage, ElMessageBox } from "element-plus";
import axios from "axios";
import apiClient, { getApiErrorMessage } from "@/api/client";
import EmptyState from "@/components/ui/EmptyState.vue";
import MetricCard from "@/components/ui/MetricCard.vue";
import PlatformMark from "@/components/ui/PlatformMark.vue";
import StatusBadge from "@/components/ui/StatusBadge.vue";
import StorageCapacity from "@/components/ui/StorageCapacity.vue";
import { useJobSubmission } from "@/composables/useJobSubmission";
import { useViewport } from "@/composables/useViewport";
import type {
  RecoverableFinalization,
  RecoverableLiveRoom,
  RecordingFailureItem,
  RecordingFailureListResponse,
  RecoveryActionResult,
  RecoveryOverview
} from "@/types";
import { autoStartDecisionLabelMap, formatAutoStartDecisionSummary, taskStatusLabelMap } from "@/types";
import { RefreshRight, VideoCamera } from "@element-plus/icons-vue";

const { submitJob } = useJobSubmission();
const loading = ref(false);
const retryAllLoading = ref(false);
const resumeAllLoading = ref(false);
const runningKey = ref("");
const loadError = ref("");
const overview = ref<RecoveryOverview | null>(null);
const recordingFailures = ref<RecordingFailureItem[]>([]);
const recordingFailureTotal = ref(0);
const recordingFailurePage = ref(1);
const recordingFailureKind = ref("");
const recordingFailureLoading = ref(false);
const { isMobile } = useViewport();

const storage = computed(() => overview.value?.storage ?? null);
const liveRooms = computed(() => overview.value?.liveRooms ?? []);
const finalizations = computed(() => overview.value?.finalizations ?? []);
const mergedArtifacts = computed(() => overview.value?.mergedArtifacts ?? []);
const recordingFailurePageSize = computed(() => isMobile.value ? 8 : 20);
const recordingFailureKinds = [
  { label: "全部原因", value: "" },
  { label: "异常退出分片", value: "ReadableFragment" },
  { label: "短分片", value: "TooShort" },
  { label: "媒体不可读", value: "UnreadableMedia" },
  { label: "封装或收尾失败", value: "FinalizationFailed" },
  { label: "文件缺失", value: "MissingMedia" },
  { label: "直播离线", value: "SourceOffline" },
  { label: "未取得播放地址", value: "StreamUrlUnavailable" },
  { label: "待检测", value: "Unknown" }
];

async function loadOverview() {
  loading.value = true;
  loadError.value = "";

  try {
    const { data } = await apiClient.get<RecoveryOverview>("/recovery");
    overview.value = data;
  } catch (error) {
    loadError.value =
      axios.isAxiosError(error) && error.response?.status === 404
        ? "当前后端还没有部署恢复中心接口。请先同步更新并重启后端，再打开这个页面。"
        : getApiErrorMessage(error, "恢复中心加载失败，请稍后重试。");
  } finally {
    loading.value = false;
  }
}

async function loadRecordingFailures() {
  recordingFailureLoading.value = true;
  try {
    const { data } = await apiClient.get<RecordingFailureListResponse>("/recovery/recording-failures", {
      params: {
        failureKind: recordingFailureKind.value || undefined,
        skip: (recordingFailurePage.value - 1) * recordingFailurePageSize.value,
        take: recordingFailurePageSize.value
      }
    });
    recordingFailures.value = data.items;
    recordingFailureTotal.value = data.totalCount;
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "录制失败产物加载失败。"));
  } finally {
    recordingFailureLoading.value = false;
  }
}

function handleRecordingFailureFilter() {
  recordingFailurePage.value = 1;
  void loadRecordingFailures();
}

function handleRecordingFailurePage(page: number) {
  recordingFailurePage.value = page;
  void loadRecordingFailures();
}

async function acceptRecordingArtifact(item: RecordingFailureItem) {
  let confirmShortArtifact = false;
  if ((item.durationSeconds ?? 0) < 5) {
    try {
      await ElMessageBox.confirm(
        `该分片只有 ${formatDuration(item.durationSeconds)}。确认后它会转为待上传，但不会自动上传。`,
        "确认认领短分片",
        { confirmButtonText: "确认认领", cancelButtonText: "取消", type: "warning" }
      );
      confirmShortArtifact = true;
    } catch {
      return;
    }
  }

  runningKey.value = `accept:${item.recordTaskId}`;
  try {
    const { data } = await apiClient.post<RecoveryActionResult>(
      `/recovery/recording-failures/${item.recordTaskId}/accept`,
      { confirmShortArtifact }
    );
    showActionResult(data);
    await Promise.all([loadOverview(), loadRecordingFailures()]);
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "分片校验未通过。"));
  } finally {
    runningKey.value = "";
  }
}

async function repairRecordingArtifact(item: RecordingFailureItem) {
  runningKey.value = `repair:${item.recordTaskId}`;
  try {
    await submitJob(`/recovery/recording-failures/${item.recordTaskId}/repair`, undefined, {
      successMessage: "非破坏修复已提交到后台，可在进度卡片中取消。",
      onSettled: () => {
        void loadRecordingFailures();
      }
    });
  } finally {
    runningKey.value = "";
  }
}

async function retryLiveRoom(liveRoomId: string) {
  runningKey.value = `retry:${liveRoomId}`;

  try {
    const { data } = await apiClient.post<RecoveryActionResult>(`/recovery/live-rooms/${liveRoomId}/retry`);
    showActionResult(data);
    await loadOverview();
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "重试开录失败，请稍后重试。"));
  } finally {
    runningKey.value = "";
  }
}

async function retryAllLiveRooms() {
  retryAllLoading.value = true;

  try {
    await submitJob("/recovery/live-rooms/retry-all", undefined, {
      successMessage: "批量重试开录已提交到后台，可在进度卡片中查看或取消。",
      onSettled: () => {
        void loadOverview();
      }
    });
  } finally {
    retryAllLoading.value = false;
  }
}

async function resumeFinalization(recordTaskId: string) {
  runningKey.value = `resume:${recordTaskId}`;

  try {
    await submitJob(`/recovery/finalizations/${recordTaskId}/resume`, undefined, {
      successMessage: "恢复转码已提交到后台。",
      onSettled: () => {
        void loadOverview();
      }
    });
  } finally {
    runningKey.value = "";
  }
}

async function resumeAllFinalizations() {
  resumeAllLoading.value = true;

  try {
    await submitJob("/recovery/finalizations/resume-all", undefined, {
      successMessage: "批量恢复转码已提交到后台，可在进度卡片中查看或取消。",
      onSettled: () => {
        void loadOverview();
      }
    });
  } finally {
    resumeAllLoading.value = false;
  }
}

function showActionResult(result: RecoveryActionResult) {
  const summary = result.messages[0] ?? `成功 ${result.successCount}，失败 ${result.failedCount}`;

  if (result.failedCount > 0 && result.successCount === 0) {
    ElMessage.warning(summary);
    return;
  }

  if (result.failedCount > 0) {
    ElMessage.warning(`成功 ${result.successCount} 项，失败 ${result.failedCount} 项`);
    return;
  }

  ElMessage.success(summary);
}

function formatDate(value?: string) {
  return value ? new Date(value).toLocaleString() : "-";
}

function formatBytes(bytes?: number) {
  if (typeof bytes !== "number" || !Number.isFinite(bytes) || bytes < 0) {
    return "-";
  }

  const units = ["B", "KB", "MB", "GB", "TB"];
  let index = 0;
  let value = bytes;
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024;
    index += 1;
  }

  return `${value.toFixed(value >= 100 || index === 0 ? 0 : value >= 10 ? 1 : 2)} ${units[index]}`;
}

function formatDuration(seconds?: number) {
  if (typeof seconds !== "number" || !Number.isFinite(seconds)) {
    return "未知时长";
  }
  return seconds < 60 ? `${seconds.toFixed(seconds < 10 ? 1 : 0)} 秒` : `${(seconds / 60).toFixed(1)} 分钟`;
}

function autoStartDecisionLabel(code?: string) {
  if (!code) {
    return "未记录";
  }

  return autoStartDecisionLabelMap[code] ?? code;
}

function autoStartDecisionSummary(item: RecoverableLiveRoom) {
  return formatAutoStartDecisionSummary(item.lastAutoStartDecisionCode, item.lastAutoStartDecisionSummary);
}

function autoStartDecisionTagType(code?: string) {
  if (code === "started") {
    return "success";
  }

  if (code === "failed_startup" || code === "poll_failed") {
    return "danger";
  }

  if (
    code === "skipped_storage" ||
    code === "skipped_active_session" ||
    code === "skipped_debounce" ||
    code === "poll_failed_transient"
  ) {
    return "warning";
  }

  return "info";
}

function liveRoomTitle(item: RecoverableLiveRoom) {
  return item.title || item.anchorName || item.roomId;
}

function finalizationTitle(item: RecoverableFinalization) {
  return item.liveRoomTitle || item.roomId;
}

onMounted(async () => {
  await Promise.all([loadOverview(), loadRecordingFailures()]);
});
</script>

<template>
  <div class="page-stack">
    <div class="page-header">
      <div>
        <div class="page-kicker">恢复处理</div>
        <h1 class="page-title">恢复中心</h1>
        <p class="page-subtitle">
          这里集中处理没有自动拉起的直播间和可继续的 MP4 转码任务。上方的存储状态直接复用当前输出目录的保护检查结果。
        </p>
      </div>

      <div class="page-toolbar">
        <el-button :loading="loading" @click="loadOverview">刷新总览</el-button>
      </div>
    </div>

    <el-alert v-if="loadError" class="page-error-alert" type="error" :closable="false" show-icon :title="loadError" />

    <div class="stats-grid recovery-metrics" v-loading="loading">
      <MetricCard label="可重试开录" :value="liveRooms.length" description="在线、启用中且没有活动会话的直播间" :icon="RefreshRight" />
      <MetricCard label="可恢复转码" :value="finalizations.length" description="等待继续或可手动补转码的 MP4 任务" :icon="VideoCamera" />
      <MetricCard label="已收纳短片" :value="mergedArtifacts.length" description="已合并或转存到恢复目录的源分片" :icon="VideoCamera" />
    </div>

    <el-card v-if="storage" class="surface-card" shadow="never">
      <StorageCapacity :status="storage" />
    </el-card>

    <el-card v-if="mergedArtifacts.length > 0" class="surface-card table-card" shadow="never">
      <div class="toolbar-row">
        <div>
          <h3 class="section-title">短分片合并记录</h3>
          <p class="section-subtitle">源文件不会被覆盖；恢复目录和清单可用于审计或人工还原。</p>
        </div>
      </div>

      <div v-if="isMobile" class="data-card-list">
        <article v-for="row in mergedArtifacts" :key="row.sourceRecordTaskId" class="data-card">
          <div class="data-card__header">
            <div>
              <div class="data-card__title">源分片 {{ row.sourceRecordTaskId.slice(0, 8) }}</div>
              <div class="data-card__subtitle">{{ formatDuration(row.sourceDurationSeconds) }}</div>
            </div>
            <StatusBadge :label="row.mergedIntoRecordTaskId ? '已合并' : '仅恢复保留'" status="completed" />
          </div>
          <div class="data-card__grid">
            <div style="grid-column: 1 / -1;"><dt>合并结果</dt><dd class="monospace failure-path">{{ row.mergedVideoPath || "未生成独立结果" }}</dd></div>
            <div style="grid-column: 1 / -1;"><dt>恢复目录</dt><dd class="monospace failure-path">{{ row.recoveryDirectory || "-" }}</dd></div>
            <div style="grid-column: 1 / -1;"><dt>恢复清单</dt><dd class="monospace failure-path">{{ row.manifestPath || "-" }}</dd></div>
          </div>
        </article>
      </div>

      <el-table v-else :data="mergedArtifacts" class="premium-table" table-layout="fixed" row-key="sourceRecordTaskId">
        <el-table-column label="源分片" min-width="170">
          <template #default="{ row }">
            <div class="cell-title monospace">{{ row.sourceRecordTaskId.slice(0, 8) }}</div>
            <div class="cell-subtitle">{{ formatDuration(row.sourceDurationSeconds) }} · {{ formatDate(row.createdAt) }}</div>
          </template>
        </el-table-column>
        <el-table-column label="合并结果" min-width="280">
          <template #default="{ row }"><div class="monospace failure-path">{{ row.mergedVideoPath || "仅恢复保留" }}</div></template>
        </el-table-column>
        <el-table-column label="恢复目录 / 清单" min-width="320">
          <template #default="{ row }">
            <div class="monospace failure-path">{{ row.recoveryDirectory || "-" }}</div>
            <div class="cell-subtitle monospace failure-path">{{ row.manifestPath || "未找到清单" }}</div>
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <el-card class="surface-card table-card" shadow="never">
      <div class="toolbar-row">
        <div>
          <h3 class="section-title">录制失败产物</h3>
          <p class="section-subtitle">先区分可用分片、可修复媒体和不可恢复记录；所有修复都会保留原文件。</p>
        </div>
        <div class="recovery-filter-actions">
          <el-select
            v-model="recordingFailureKind"
            aria-label="录制失败原因筛选"
            @change="handleRecordingFailureFilter"
          >
            <el-option
              v-for="option in recordingFailureKinds"
              :key="option.value || 'all'"
              :label="option.label"
              :value="option.value"
            />
          </el-select>
          <el-button :loading="recordingFailureLoading" @click="loadRecordingFailures">刷新</el-button>
        </div>
      </div>

      <EmptyState
        v-if="!recordingFailureLoading && recordingFailures.length === 0"
        title="没有匹配的录制失败产物"
        description="当前分类下没有需要人工处理的文件。"
        action-text="刷新列表"
        @action="loadRecordingFailures"
      />

      <div v-else-if="isMobile" class="data-card-list" v-loading="recordingFailureLoading">
        <article v-for="row in recordingFailures" :key="row.recordTaskId" class="data-card failure-card">
          <div class="data-card__header">
            <div class="failure-card__identity">
              <div class="data-card__title">{{ row.liveRoomTitle }}</div>
              <div class="data-card__subtitle platform-line">
                <PlatformMark :name="row.platformName" /> · 分片 #{{ row.segmentIndex }}
              </div>
            </div>
            <StatusBadge :label="row.failureLabel" :status="row.isRepairing ? 'processing' : 'warning'" />
          </div>

          <p class="failure-card__action">{{ row.recommendedAction }}</p>
          <div class="data-card__grid">
            <div><dt>媒体状态</dt><dd>{{ row.fileExists ? "本地文件存在" : "本地文件缺失" }}</dd></div>
            <div><dt>时长 / 大小</dt><dd>{{ formatDuration(row.durationSeconds) }} · {{ formatBytes(row.fileSizeBytes) }}</dd></div>
            <div v-if="row.filePath" style="grid-column: 1 / -1;"><dt>文件</dt><dd class="monospace failure-path">{{ row.filePath }}</dd></div>
            <div v-if="row.errorMessage" style="grid-column: 1 / -1;"><dt>原始错误</dt><dd class="failure-error">{{ row.errorMessage }}</dd></div>
          </div>

          <div class="data-card__actions failure-actions">
            <el-button
              v-if="row.canAccept"
              type="primary"
              size="small"
              :loading="runningKey === `accept:${row.recordTaskId}`"
              @click="acceptRecordingArtifact(row)"
            >确认有效</el-button>
            <el-button
              v-if="row.canRepair"
              size="small"
              :loading="runningKey === `repair:${row.recordTaskId}`"
              @click="repairRecordingArtifact(row)"
            >非破坏修复</el-button>
            <el-button
              v-if="row.canRetryRoom"
              size="small"
              :loading="runningKey === `retry:${row.liveRoomId}`"
              @click="retryLiveRoom(row.liveRoomId)"
            >重新开录</el-button>
          </div>
        </article>
      </div>

      <el-table
        v-else
        :data="recordingFailures"
        v-loading="recordingFailureLoading"
        class="premium-table"
        table-layout="fixed"
        row-key="recordTaskId"
      >
        <el-table-column label="直播间 / 分片" min-width="210">
          <template #default="{ row }">
            <div class="cell-title">{{ row.liveRoomTitle }}</div>
            <div class="cell-subtitle platform-line"><PlatformMark :name="row.platformName" /> · #{{ row.segmentIndex }}</div>
            <div class="cell-mono monospace">{{ row.roomId }}</div>
          </template>
        </el-table-column>
        <el-table-column label="原因与建议" min-width="260">
          <template #default="{ row }">
            <StatusBadge :label="row.failureLabel" :status="row.isRepairing ? 'processing' : 'warning'" />
            <div class="cell-subtitle failure-recommendation">{{ row.recommendedAction }}</div>
            <div v-if="row.errorMessage" class="failure-error line-clamp-2">{{ row.errorMessage }}</div>
          </template>
        </el-table-column>
        <el-table-column label="本地产物" min-width="240">
          <template #default="{ row }">
            <div class="monospace failure-path">{{ row.filePath || "-" }}</div>
            <div class="cell-subtitle">{{ formatDuration(row.durationSeconds) }} · {{ formatBytes(row.fileSizeBytes) }}</div>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="250" align="right">
          <template #default="{ row }">
            <div class="failure-actions failure-actions--desktop">
              <el-button
                v-if="row.canAccept"
                type="primary"
                size="small"
                :loading="runningKey === `accept:${row.recordTaskId}`"
                @click="acceptRecordingArtifact(row)"
              >确认有效</el-button>
              <el-button
                v-if="row.canRepair"
                size="small"
                :loading="runningKey === `repair:${row.recordTaskId}`"
                @click="repairRecordingArtifact(row)"
              >修复</el-button>
              <el-button
                v-if="row.canRetryRoom"
                size="small"
                :loading="runningKey === `retry:${row.liveRoomId}`"
                @click="retryLiveRoom(row.liveRoomId)"
              >开录</el-button>
            </div>
          </template>
        </el-table-column>
      </el-table>

      <div v-if="recordingFailureTotal > recordingFailurePageSize" class="pagination-row">
        <el-pagination
          background
          layout="prev, pager, next"
          :pager-count="isMobile ? 3 : 7"
          :page-size="recordingFailurePageSize"
          :total="recordingFailureTotal"
          :current-page="recordingFailurePage"
          @current-change="handleRecordingFailurePage"
        />
      </div>
    </el-card>

    <el-card class="surface-card table-card" shadow="never">
      <div class="toolbar-row">
        <div>
          <h3 class="section-title">可重试开录的直播间</h3>
          <p class="section-subtitle">优先展示最近一次自动开录为什么没起，帮助我们先判断再重试。</p>
        </div>

        <el-button
          type="primary"
          :loading="retryAllLoading"
          :disabled="liveRooms.length === 0"
          @click="retryAllLiveRooms"
        >
          重试全部直播间
        </el-button>
      </div>

      <EmptyState
        v-if="!loading && liveRooms.length === 0"
        title="暂无数据"
        description="当前筛选条件下没有可展示内容"
        action-text="刷新总览"
        @action="loadOverview"
      />

      <div v-else-if="isMobile" class="data-card-list">
        <article v-for="row in liveRooms" :key="row.liveRoomId" class="data-card">
          <div class="data-card__header">
            <div>
              <div class="data-card__title">{{ liveRoomTitle(row) }}</div>
              <div class="data-card__subtitle">{{ row.anchorName || "未知主播" }}</div>
            </div>
            <PlatformMark :name="row.platformName" />
          </div>

          <div class="badge-row">
            <StatusBadge
              size="sm"
              :label="autoStartDecisionLabel(row.lastAutoStartDecisionCode)"
              :status="row.lastAutoStartDecisionCode || 'unknown'"
            />
            <span class="info-pill">{{ formatDate(row.lastCheckedAt) }}</span>
          </div>

          <div class="data-card__grid">
            <div>
              <dt>房间 ID</dt>
              <dd class="monospace">{{ row.roomId }}</dd>
            </div>
            <div>
              <dt>最近决策</dt>
              <dd>{{ autoStartDecisionSummary(row) }}</dd>
            </div>
            <div style="grid-column: 1 / -1;" v-if="row.lastAutoStartDecisionDetail">
              <dt>原因详情</dt>
              <dd>{{ row.lastAutoStartDecisionDetail }}</dd>
            </div>
          </div>

          <div class="data-card__actions">
            <el-button
              type="primary"
              size="small"
              :loading="runningKey === `retry:${row.liveRoomId}`"
              @click="retryLiveRoom(row.liveRoomId)"
            >
              立即重试
            </el-button>
          </div>
        </article>
      </div>

      <el-table
        v-else
        :data="liveRooms"
        v-loading="loading"
        class="premium-table"
        table-layout="auto"
        row-key="liveRoomId"
      >
        <el-table-column label="直播间" min-width="280">
          <template #default="{ row }">
            <div class="cell-title">{{ liveRoomTitle(row) }}</div>
            <div class="cell-subtitle">{{ row.anchorName || "未知主播" }}</div>
            <div class="cell-mono monospace">{{ row.roomId }}</div>
          </template>
        </el-table-column>

        <el-table-column label="平台" width="120">
          <template #default="{ row }">
            <PlatformMark :name="row.platformName" />
          </template>
        </el-table-column>

        <el-table-column label="最近决策" min-width="320">
          <template #default="{ row }">
            <div class="decision-cell">
              <div class="decision-cell__head">
                <StatusBadge
                  size="sm"
                  :label="autoStartDecisionLabel(row.lastAutoStartDecisionCode)"
                  :status="row.lastAutoStartDecisionCode || 'unknown'"
                />
                <span class="table-date-text">{{ formatDate(row.lastAutoStartDecisionAt) }}</span>
              </div>
              <div class="cell-subtitle">{{ autoStartDecisionSummary(row) }}</div>
              <div v-if="row.lastAutoStartDecisionDetail" class="decision-cell__detail">
                {{ row.lastAutoStartDecisionDetail }}
              </div>
            </div>
          </template>
        </el-table-column>

        <el-table-column label="最近巡检" width="180">
          <template #default="{ row }">
            <div class="table-date-text">{{ formatDate(row.lastCheckedAt) }}</div>
          </template>
        </el-table-column>

        <el-table-column label="操作" width="140">
          <template #default="{ row }">
            <el-button
              type="primary"
              size="small"
              :loading="runningKey === `retry:${row.liveRoomId}`"
              @click="retryLiveRoom(row.liveRoomId)"
            >
              立即重试
            </el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <el-card class="surface-card table-card" shadow="never">
      <div class="toolbar-row">
        <div>
          <h3 class="section-title">可恢复的 MP4 转码任务</h3>
          <p class="section-subtitle">这里列出已暂停、重启中断或仍保留中间文件、可继续补转码的任务。</p>
        </div>
        <el-button
          type="primary"
          :loading="resumeAllLoading"
          :disabled="finalizations.length === 0"
          @click="resumeAllFinalizations"
        >
          恢复全部转码
        </el-button>
      </div>

      <EmptyState
        v-if="!loading && finalizations.length === 0"
        title="暂无数据"
        description="当前筛选条件下没有可展示内容"
        action-text="刷新总览"
        @action="loadOverview"
      />

      <div v-else-if="isMobile" class="data-card-list">
        <article v-for="row in finalizations" :key="row.recordTaskId" class="data-card">
          <div class="data-card__header">
            <div>
              <div class="data-card__title">{{ finalizationTitle(row) }}</div>
              <div class="data-card__subtitle platform-line"><PlatformMark :name="row.platformName" /> · Segment #{{ row.segmentIndex }}</div>
            </div>
            <StatusBadge :label="taskStatusLabelMap[row.status]" :status="row.status" context="task" />
          </div>

          <div class="data-card__grid">
            <div>
              <dt>房间 ID</dt>
              <dd class="monospace">{{ row.roomId }}</dd>
            </div>
            <div>
              <dt>结束时间</dt>
              <dd>{{ formatDate(row.endedAt || row.createdAt) }}</dd>
            </div>
            <div style="grid-column: 1 / -1;">
              <dt>原因</dt>
              <dd>{{ row.reason || "可继续恢复转码" }}</dd>
            </div>
            <div style="grid-column: 1 / -1;" v-if="row.outputFilePath">
              <dt>输出路径</dt>
              <dd class="monospace">{{ row.outputFilePath }}</dd>
            </div>
          </div>

          <div class="data-card__actions">
            <el-button
              type="primary"
              size="small"
              :loading="runningKey === `resume:${row.recordTaskId}`"
              @click="resumeFinalization(row.recordTaskId)"
            >
              恢复转码
            </el-button>
          </div>
        </article>
      </div>

      <el-table
        v-else
        :data="finalizations"
        v-loading="loading"
        class="premium-table"
        table-layout="auto"
        row-key="recordTaskId"
      >
        <el-table-column label="任务" min-width="280">
          <template #default="{ row }">
            <div class="cell-title">{{ finalizationTitle(row) }}</div>
            <div class="cell-subtitle platform-line"><PlatformMark :name="row.platformName" /> · Segment #{{ row.segmentIndex }}</div>
            <div class="cell-mono monospace">{{ row.roomId }}</div>
          </template>
        </el-table-column>

        <el-table-column label="状态" width="120">
          <template #default="{ row }">
            <StatusBadge :label="taskStatusLabelMap[row.status]" :status="row.status" context="task" />
          </template>
        </el-table-column>

        <el-table-column label="原因" min-width="300">
          <template #default="{ row }">
            <div class="cell-subtitle">{{ row.reason || "可继续恢复转码" }}</div>
            <div v-if="row.outputFilePath" class="cell-mono monospace">{{ row.outputFilePath }}</div>
          </template>
        </el-table-column>

        <el-table-column label="结束时间" width="180">
          <template #default="{ row }">
            <div class="table-date-text">{{ formatDate(row.endedAt || row.createdAt) }}</div>
          </template>
        </el-table-column>

        <el-table-column label="操作" width="140">
          <template #default="{ row }">
            <el-button
              type="primary"
              size="small"
              :loading="runningKey === `resume:${row.recordTaskId}`"
              @click="resumeFinalization(row.recordTaskId)"
            >
              恢复转码
            </el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>
  </div>
</template>

<style scoped>
.recovery-metrics :deep(.metric-card__value) {
  font-size: clamp(24px, 1.9vw, 34px);
}

.decision-cell {
  display: grid;
  gap: 6px;
}

.decision-cell__head {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.decision-cell__detail {
  color: var(--text-secondary);
  font-size: 12px;
  line-height: 1.65;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
}

.recovery-filter-actions,
.failure-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.recovery-filter-actions :deep(.el-select) {
  width: 190px;
}

.failure-card__identity {
  min-width: 0;
}

.failure-card__action,
.failure-recommendation {
  color: var(--text-secondary);
  line-height: 1.6;
}

.failure-card__action {
  margin: 0;
}

.failure-path,
.failure-error {
  overflow-wrap: anywhere;
  word-break: break-word;
}

.failure-error {
  margin-top: 6px;
  color: var(--el-color-danger);
  font-size: 12px;
  line-height: 1.55;
}

.failure-actions--desktop {
  justify-content: flex-end;
}

.line-clamp-2 {
  display: -webkit-box;
  overflow: hidden;
  -webkit-box-orient: vertical;
  -webkit-line-clamp: 2;
}

@media (max-width: 767px) {
  .recovery-filter-actions {
    width: 100%;
  }

  .recovery-filter-actions :deep(.el-select) {
    flex: 1 1 180px;
    width: auto;
  }
}
</style>
