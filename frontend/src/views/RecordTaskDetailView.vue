<script setup lang="ts">
import { onMounted, ref, watch } from "vue";
import { useRouter } from "vue-router";
import apiClient from "@/api/client";
import type { RecordPreviewTicket, RecordTaskDetail } from "@/types";
import {
  logLevelLabelMap,
  outputFormatLabelMap,
  sessionStatusLabelMap,
  taskStatusLabelMap
} from "@/types";

const props = defineProps<{
  id: string;
}>();

const router = useRouter();
const loading = ref(false);
const previewLoading = ref(false);
const detail = ref<RecordTaskDetail | null>(null);
const previewUrl = ref("");
const previewExpiresAt = ref("");
const previewMessage = ref("");

async function loadDetailAndPreview() {
  loading.value = true;

  try {
    const { data } = await apiClient.get<RecordTaskDetail>(`/record-tasks/${props.id}`);
    detail.value = data;
    await loadPreview();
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

  if (detail.value.task.status !== 4) {
    previewMessage.value = "录制未完成时不提供视频预览。";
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

function statusTagType(status: number) {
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

watch(() => props.id, loadDetailAndPreview);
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
      </el-space>
    </div>

    <el-skeleton v-if="loading && !detail" animated :rows="8" />

    <template v-else-if="detail">
      <el-row :gutter="18">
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
              <el-descriptions-item label="清晰度">{{ detail.task.preferredQuality }}</el-descriptions-item>
              <el-descriptions-item label="输出格式">
                {{ outputFormatLabelMap[detail.task.outputFormat] }}
              </el-descriptions-item>
              <el-descriptions-item label="输出文件">
                <span class="monospace">{{ detail.task.outputFilePath || "-" }}</span>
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
              仅支持已完成的 MP4 分片。预览票据会短期失效，过期后刷新即可重新获取。
            </p>
          </div>
          <div class="preview-meta" v-if="previewExpiresAt">
            票据有效至 {{ formatDate(previewExpiresAt) }}
          </div>
        </div>

        <div v-if="previewLoading" class="preview-empty">正在准备预览资源…</div>
        <video
          v-else-if="previewUrl"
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

        <el-table :data="detail.logs" height="420" class="premium-table">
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
      </el-card>
    </template>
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
  border-bottom: 1px solid rgba(82, 74, 63, 0.08);
}

.preview-meta {
  color: #7c7367;
  font-size: 12px;
}

.preview-player {
  width: 100%;
  max-height: 560px;
  border-radius: 12px;
  background: #111;
  box-shadow: 0 18px 36px rgba(17, 17, 17, 0.18);
}

.preview-empty {
  display: grid;
  place-items: center;
  min-height: 260px;
  padding: 24px;
  border-radius: 12px;
  border: 1px dashed rgba(117, 104, 86, 0.2);
  color: #766d61;
  background: linear-gradient(180deg, rgba(255, 255, 255, 0.76), rgba(246, 243, 238, 0.78));
}

.log-detail {
  font-size: 12px;
  color: #6d665b;
}

@media (max-width: 768px) {
  .preview-header {
    margin-bottom: 16px;
    padding-bottom: 16px;
  }
}
</style>
