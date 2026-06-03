<script setup lang="ts">
import { computed, onMounted, ref, watch } from "vue";
import { useRouter } from "vue-router";
import { ElMessage } from "element-plus";
import apiClient, { getApiErrorMessage } from "@/api/client";
import { useViewport } from "@/composables/useViewport";
import { useDanmakuPlayer } from "@/composables/useDanmakuPlayer";
import DanmakuPlayer from "@/components/player/DanmakuPlayer.vue";
import type {
  ManualSegmentCompletedTriggerResult,
  RecordArtifactUploadItemResult,
  RecordPreviewTicket,
  RecordTaskDetail
} from "@/types";
import {
  formatQualityLabel,
  logLevelLabelMap,
  outputFormatLabelMap,
  sessionStatusLabelMap,
  taskStatusLabelMap,
  uploadStatusLabelMap
} from "@/types";

const props = defineProps<{
  id: string;
}>();

const router = useRouter();
const loading = ref(false);
const previewLoading = ref(false);
const manualTranscodeLoading = ref(false);
const uploadLoading = ref(false);
const triggerEventLoading = ref(false);
const detail = ref<RecordTaskDetail | null>(null);
const loadError = ref("");
const previewUrl = ref("");
const previewExpiresAt = ref("");
const previewMessage = ref("");
const { isMobile } = useViewport();

// Danmaku replay state
const { danmakuEvents, loading: danmakuLoading, error: danmakuError, loadTaskDanmaku, clear: clearDanmaku } = useDanmakuPlayer();
const showDanmaku = ref(false);
const danmakuLoaded = ref(false);

async function toggleDanmaku() {
  if (showDanmaku.value) {
    showDanmaku.value = false;
    return;
  }

  if (!danmakuLoaded.value) {
    const hasEvents = await loadTaskDanmaku(props.id);
    if (!hasEvents && danmakuError.value) {
      ElMessage.warning(danmakuError.value);
      return;
    }
    danmakuLoaded.value = true;
  }

  showDanmaku.value = true;
}
const rowGutter = computed(() => (isMobile.value ? 14 : 18));
const logTableHeight = computed(() => (isMobile.value ? undefined : 420));
const activeTaskStatuses = new Set([1, 2, 3, 7]);
const canManualTranscode = computed(() => {
  const task = detail.value?.task;
  const result = detail.value?.result;
  if (!task || task.outputFormat !== 0 || task.postProcessStage || activeTaskStatuses.has(task.status)) {
    return false;
  }

  const resultPath = result?.filePath?.toLowerCase() ?? "";
  const errorText = `${task.errorMessage ?? ""} ${result?.errorMessage ?? ""}`.toLowerCase();
  return resultPath.endsWith(".ts") || errorText.includes("finaliz") || errorText.includes("intermediate ts");
});
const canTriggerSegmentCompleted = computed(() => {
  const task = detail.value?.task;
  if (!task || activeTaskStatuses.has(task.status)) {
    return false;
  }

  return Boolean(detail.value?.result?.filePath || task.outputFilePath);
});

async function loadDetailAndPreview() {
  loading.value = true;
  loadError.value = "";

  try {
    const { data } = await apiClient.get<RecordTaskDetail>(`/record-tasks/${props.id}`);
    detail.value = data;
    await loadPreview();
  } catch (error) {
    loadError.value = getApiErrorMessage(error, "任务详情加载失败，请稍后重试。");
  } finally {
    loading.value = false;
  }
}

async function loadPreview() {
  previewUrl.value = "";
  previewExpiresAt.value = "";
  previewMessage.value = "";

  if (!detail.value) {
    return;
  }

  if (detail.value.task.postProcessStage) {
    previewMessage.value = detail.value.task.postProcessDetail
      ? `${detail.value.task.postProcessStage}：${detail.value.task.postProcessDetail}`
      : `${detail.value.task.postProcessStage}，完成后即可预览并拖动进度条。`;
    return;
  }

  if (detail.value.task.outputFormat !== 0) {
    previewMessage.value = "当前仅支持 MP4 分片预览。";
    return;
  }

  if (!detail.value.result?.filePath) {
    previewMessage.value = "当前任务缺少可预览的视频文件。";
    return;
  }

  if (detail.value.result.filePath.toLowerCase().endsWith(".ts")) {
    previewMessage.value = canManualTranscode.value
      ? "当前分片仍保留中间 TS 文件，可手动触发转码后再预览。"
      : "当前分片仍保留中间 TS 文件，暂时无法直接预览。";
    return;
  }

  if (detail.value.task.status !== 4 && detail.value.task.status !== 6) {
    previewMessage.value = "当前仅支持已完成收尾的 MP4 分片预览。";
    return;
  }

  if (!detail.value.result.filePath.toLowerCase().endsWith(".mp4")) {
    previewMessage.value = "当前仅支持 MP4 分片预览。";
    return;
  }

  previewLoading.value = true;

  try {
    const { data } = await apiClient.post<RecordPreviewTicket>(`/record-tasks/${props.id}/preview-ticket`);
    previewUrl.value = data.url;
    previewExpiresAt.value = data.expiresAt;
  } catch (error: any) {
    previewMessage.value = error?.response?.data?.message ?? "暂时无法预览该录制文件。";
  } finally {
    previewLoading.value = false;
  }
}

async function startManualTranscode() {
  manualTranscodeLoading.value = true;

  try {
    const { data } = await apiClient.post<RecordTaskDetail>(`/record-tasks/${props.id}/transcode`);
    detail.value = data;
    await loadPreview();
    ElMessage.success("已开始手动转码，请稍后刷新查看进度。");
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "手动转码启动失败，请稍后重试。"));
  } finally {
    manualTranscodeLoading.value = false;
  }
}

async function uploadTaskArtifacts() {
  uploadLoading.value = true;

  try {
    const { data } = await apiClient.post<RecordArtifactUploadItemResult>(`/record-tasks/${props.id}/upload`);
    ElMessage[data.success ? "success" : "warning"](data.message);
    await loadDetailAndPreview();
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "上传任务文件失败，请稍后重试。"));
  } finally {
    uploadLoading.value = false;
  }
}

async function triggerSegmentCompleted() {
  triggerEventLoading.value = true;

  try {
    const { data } = await apiClient.post<ManualSegmentCompletedTriggerResult>(
      `/record-tasks/${props.id}/trigger-segment-completed`
    );
    ElMessage[data.success ? "success" : "warning"](data.message);
    await loadDetailAndPreview();
  } catch (error) {
    ElMessage.error(getApiErrorMessage(error, "手动触发分片完成事件失败，请稍后重试。"));
  } finally {
    triggerEventLoading.value = false;
  }
}

function statusTagType(status: number) {
  if (status === 2) {
    return "success";
  }

  if (status === 7) {
    return "warning";
  }

  if (status === 5) {
    return "danger";
  }

  if (status === 4 || status === 6) {
    return "info";
  }

  return "warning";
}

function logTagType(level: number) {
  if (level === 3) {
    return "danger";
  }

  if (level === 2) {
    return "warning";
  }

  return "info";
}

function formatDate(value?: string) {
  return value ? new Date(value).toLocaleString() : "-";
}

function formatFileSize(bytes?: number) {
  if (typeof bytes !== "number") {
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
  return typeof value === "number" && Number.isFinite(value) ? `${value.toFixed(0)}%` : "-";
}

function resetDanmakuState() {
  showDanmaku.value = false;
  danmakuLoaded.value = false;
  clearDanmaku();
}

watch(() => props.id, () => {
  resetDanmakuState();
  loadDetailAndPreview();
});
onMounted(loadDetailAndPreview);
</script>

<template>
  <div class="page-stack">
    <div class="page-header">
      <div>
        <h1 class="page-title">分片任务详情</h1>
        <p class="page-subtitle">
          查看当前分片的状态、视频结果、弹幕 XML 和关联日志。MP4 分片完成后可直接在此预览。
        </p>
      </div>

      <el-space class="header-actions">
        <el-button @click="router.push({ name: 'record-tasks' })">返回列表</el-button>
        <el-button @click="loadDetailAndPreview">刷新</el-button>
        <el-button
          v-if="canTriggerSegmentCompleted"
          :loading="triggerEventLoading"
          @click="triggerSegmentCompleted"
        >
          触发分片完成事件
        </el-button>
        <el-button :loading="uploadLoading" @click="uploadTaskArtifacts">上传文件</el-button>
      </el-space>
    </div>

    <el-alert v-if="loadError" class="page-error-alert" type="error" :closable="false" show-icon :title="loadError" />

    <el-skeleton v-if="loading && !detail" animated :rows="8" />

    <template v-else-if="detail">
      <el-row :gutter="rowGutter">
        <el-col :lg="12" :sm="24">
          <el-card class="surface-card detail-card" shadow="never">
            <h3 class="section-title">任务信息</h3>
            <p class="section-subtitle">包含所属会话、分片序号、输出路径和任务错误信息。</p>

            <el-descriptions :column="1" border>
              <el-descriptions-item label="任务状态">
                <el-tag :type="statusTagType(detail.task.status)">
                  {{ taskStatusLabelMap[detail.task.status] }}
                </el-tag>
              </el-descriptions-item>
              <el-descriptions-item label="直播间">{{ detail.task.liveRoomTitle }}</el-descriptions-item>
              <el-descriptions-item label="会话 ID">
                <span class="monospace">{{ detail.task.recordSessionId }}</span>
              </el-descriptions-item>
              <el-descriptions-item label="分片序号">
                <span class="monospace">#{{ detail.task.segmentIndex }}</span>
              </el-descriptions-item>
              <el-descriptions-item label="RoomId">{{ detail.task.roomId }}</el-descriptions-item>
              <el-descriptions-item label="清晰度">{{ formatQualityLabel(detail.task.preferredQuality) }}</el-descriptions-item>
              <el-descriptions-item label="输出格式">
                {{ outputFormatLabelMap[detail.task.outputFormat] }}
              </el-descriptions-item>
              <el-descriptions-item label="输出文件">
                <span class="monospace">{{ detail.task.outputFilePath || "-" }}</span>
              </el-descriptions-item>
              <el-descriptions-item label="后处理状态">
                <template v-if="detail.task.postProcessStage">
                  <div class="detail-postprocess">
                    <div class="detail-postprocess__stage">{{ detail.task.postProcessStage }}</div>
                    <el-progress
                      :percentage="Math.max(0, Math.min(100, detail.task.postProcessProgressPercent ?? 0))"
                      :stroke-width="6"
                      :show-text="false"
                    />
                    <div class="detail-postprocess__detail">
                      {{ detail.task.postProcessDetail || formatProgress(detail.task.postProcessProgressPercent) }}
                    </div>
                  </div>
                </template>
                <span v-else>-</span>
              </el-descriptions-item>
              <el-descriptions-item label="错误信息">
                {{ detail.task.errorMessage || "-" }}
              </el-descriptions-item>
              <el-descriptions-item label="开始时间">
                {{ formatDate(detail.task.startedAt) }}
              </el-descriptions-item>
              <el-descriptions-item label="结束时间">
                {{ formatDate(detail.task.endedAt) }}
              </el-descriptions-item>
            </el-descriptions>
          </el-card>
        </el-col>

        <el-col :lg="12" :sm="24">
          <el-card class="surface-card detail-card" shadow="never">
            <h3 class="section-title">录制结果</h3>
            <p class="section-subtitle">视频文件与弹幕文件分离保存，当前页展示落盘路径和统计信息。</p>

            <el-descriptions :column="1" border>
              <el-descriptions-item label="视频文件">
                <span class="monospace">{{ detail.result?.filePath || "-" }}</span>
              </el-descriptions-item>
              <el-descriptions-item label="视频大小">
                {{ formatFileSize(detail.result?.fileSizeBytes) }}
              </el-descriptions-item>
              <el-descriptions-item label="弹幕 XML">
                <span class="monospace">{{ detail.result?.danmakuFilePath || "-" }}</span>
              </el-descriptions-item>
              <el-descriptions-item label="弹幕事件">
                {{ detail.result?.danmakuMessageCount ?? 0 }}
              </el-descriptions-item>
              <el-descriptions-item label="录制时长">
                {{ detail.result?.durationSeconds ?? "-" }}
              </el-descriptions-item>
              <el-descriptions-item label="最终状态">
                {{ detail.result ? sessionStatusLabelMap[detail.result.finalStatus] : "-" }}
              </el-descriptions-item>
              <el-descriptions-item label="上传状态">
                {{ detail.result ? uploadStatusLabelMap[detail.result.uploadStatus] : "-" }}
              </el-descriptions-item>
              <el-descriptions-item label="上传提供方">
                {{ detail.result?.lastUploadProvider || "-" }}
              </el-descriptions-item>
              <el-descriptions-item label="远端视频路径">
                <span class="monospace">{{ detail.result?.remoteVideoPath || "-" }}</span>
              </el-descriptions-item>
              <el-descriptions-item label="远端弹幕路径">
                <span class="monospace">{{ detail.result?.remoteDanmakuPath || "-" }}</span>
              </el-descriptions-item>
              <el-descriptions-item label="最近上传时间">
                {{ formatDate(detail.result?.lastUploadedAt) }}
              </el-descriptions-item>
              <el-descriptions-item label="上传错误">
                {{ detail.result?.uploadErrorMessage || "-" }}
              </el-descriptions-item>
              <el-descriptions-item label="上传后删本地">
                {{ detail.result?.deletedLocalFilesAfterUpload ? "是" : "否" }}
              </el-descriptions-item>
              <el-descriptions-item label="创建时间">
                {{ formatDate(detail.result?.createdAt) }}
              </el-descriptions-item>
            </el-descriptions>
          </el-card>
        </el-col>
      </el-row>

      <el-card class="surface-card preview-card" shadow="never">
        <div class="preview-header">
          <div>
            <h3 class="section-title">视频预览</h3>
            <p class="section-subtitle">
              仅支持已完成收尾的 MP4 分片。预览票据会短期失效，过期后刷新即可重新获取。
            </p>
          </div>
          <div class="preview-actions">
            <div class="preview-meta" v-if="previewExpiresAt">
              票据有效至 {{ formatDate(previewExpiresAt) }}
            </div>
            <el-button
              v-if="previewUrl && !previewLoading"
              :type="showDanmaku ? 'primary' : 'default'"
              :loading="danmakuLoading"
              @click="toggleDanmaku"
            >
              {{ showDanmaku ? "关闭弹幕" : "弹幕回放" }}
            </el-button>
            <el-button
              v-if="canManualTranscode"
              type="primary"
              plain
              :loading="manualTranscodeLoading"
              @click="startManualTranscode"
            >
              手动转码
            </el-button>
          </div>
        </div>

        <div v-if="previewLoading || danmakuLoading" class="preview-empty">正在准备预览资源…</div>
        <DanmakuPlayer
          v-else-if="previewUrl && showDanmaku"
          :video-src="previewUrl"
          :danmaku-events="danmakuEvents"
        />
        <video
          v-else-if="previewUrl && !showDanmaku"
          :key="previewUrl"
          class="preview-player"
          :src="previewUrl"
          controls
          preload="metadata"
        />
        <div v-else class="preview-empty">
          {{ previewMessage || "当前没有可预览的视频。" }}
        </div>
      </el-card>

      <el-card class="surface-card logs-card" shadow="never">
        <h3 class="section-title">关联日志</h3>
        <p class="section-subtitle">日志已带上会话与任务关联，可看到 ffmpeg、巡检和弹幕采集的上下文。</p>

        <div class="table-scroll-shell detail-logs-shell">
          <el-table :data="detail.logs" :height="logTableHeight" class="premium-table detail-logs-table">
          <el-table-column label="级别" width="100">
            <template #default="{ row }">
              <el-tag :type="logTagType(row.level)">
                {{ logLevelLabelMap[row.level] }}
              </el-tag>
            </template>
          </el-table-column>

          <el-table-column label="分类" width="120" prop="category" />
          <el-table-column label="消息" min-width="220" prop="message" />
          <el-table-column label="详情" min-width="300">
            <template #default="{ row }">
              <span class="monospace log-detail">{{ row.detail || "-" }}</span>
            </template>
          </el-table-column>
          <el-table-column label="时间" width="180">
            <template #default="{ row }">
              {{ formatDate(row.createdAt) }}
            </template>
          </el-table-column>
          </el-table>
        </div>
      </el-card>
    </template>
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

.header-actions {
  align-self: center;
}

.detail-logs-shell {
  margin-inline: -4px;
  padding-inline: 4px;
}

.detail-logs-table {
  min-width: 940px;
}

.detail-card :deep(.el-card__body),
.preview-card :deep(.el-card__body),
.logs-card :deep(.el-card__body) {
  padding-top: 20px;
}

.preview-header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 16px;
  margin-bottom: 18px;
  padding-bottom: 18px;
  border-bottom: 1px solid var(--border-subtle);
}

.preview-meta {
  color: var(--text-muted);
  font-size: 12px;
}

.preview-actions {
  display: flex;
  align-items: center;
  gap: 12px;
}

.preview-player {
  width: 100%;
  max-height: 560px;
  border-radius: 12px;
  background: #09121d;
  box-shadow: var(--shadow-card);
}

.preview-empty {
  display: grid;
  place-items: center;
  min-height: 260px;
  padding: 24px;
  border-radius: 12px;
  border: 1px dashed var(--border-base);
  color: var(--text-muted);
  background: var(--surface-muted);
}

.detail-postprocess {
  display: grid;
  gap: 8px;
}

.detail-postprocess__stage {
  font-size: 13px;
  font-weight: 600;
  color: var(--text-primary);
}

.detail-postprocess__detail {
  font-size: 12px;
  color: var(--text-secondary);
  line-height: 1.4;
}

.log-detail {
  font-size: 12px;
  color: var(--text-secondary);
}

@media (max-width: 768px) {
  .header-actions {
    width: 100%;
    justify-content: stretch;
  }

  .header-actions :deep(.el-button) {
    flex: 1 1 0;
    margin: 0;
  }

  .preview-header {
    flex-direction: column;
    align-items: flex-start;
    margin-bottom: 16px;
    padding-bottom: 16px;
  }

  .preview-actions {
    width: 100%;
    justify-content: space-between;
  }

  .preview-player {
    max-height: 360px;
  }
}
</style>
