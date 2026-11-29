<script setup lang="ts">
import { computed } from "vue";
import { ElMessageBox } from "element-plus";
import { operationJobStatusLabels, isTerminalStatus, type OperationJob } from "@/api/operations";

const props = defineProps<{
  job: OperationJob;
  title?: string;
  dismissible?: boolean;
}>();

const emit = defineEmits<{
  (event: "cancel", id: string): void;
  (event: "dismiss", id: string): void;
}>();

const statusLabel = computed(() => operationJobStatusLabels[props.job.status] ?? props.job.status);
const isActive = computed(() => !isTerminalStatus(props.job.status));
const isCancelling = computed(() => isActive.value && Boolean(props.job.cancelRequestedAt));
const percentage = computed(() => {
  if (props.job.progressPercent !== null && props.job.progressPercent !== undefined) {
    return Math.max(0, Math.min(100, Math.round(props.job.progressPercent)));
  }

  if (props.job.progressTotal > 0) {
    return Math.max(0, Math.min(100, Math.round((props.job.progressCurrent / props.job.progressTotal) * 100)));
  }

  return 0;
});
const hasDeterminateProgress = computed(
  () => (props.job.progressPercent ?? null) !== null || props.job.progressTotal > 0
);
const progressText = computed(() => {
  if (props.job.progressTotal > 0) {
    const unit = props.job.progressUnit ?? "";
    return `${props.job.progressCurrent}/${props.job.progressTotal}${unit}`;
  }

  return props.job.progressCurrent > 0 ? `${Math.round(props.job.progressCurrent)}${props.job.progressUnit ?? ""}` : "";
});
const statusType = computed(() => {
  switch (props.job.status) {
    case "succeeded":
      return "success";
    case "failed":
      return "danger";
    case "cancelled":
      return "info";
    default:
      return "primary";
  }
});

async function requestCancel() {
  if (!props.job.canCancel || isCancelling.value) {
    return;
  }

  try {
    await ElMessageBox.confirm(
      "取消后正在执行的工作会尽快停止（转码/修复会同时结束 ffmpeg 进程）。",
      "确认取消该后台任务？",
      { confirmButtonText: "取消任务", cancelButtonText: "继续执行", type: "warning" }
    );
  } catch {
    return;
  }

  emit("cancel", props.job.id);
}
</script>

<template>
  <div class="operation-progress-card" :class="`operation-progress-card--${job.status}`">
    <div class="operation-progress-card__head">
      <div class="operation-progress-card__title">
        <span class="operation-progress-card__name">{{ title ?? job.kind }}</span>
        <el-tag :type="statusType" size="small" effect="light">{{ isCancelling ? "正在取消…" : statusLabel }}</el-tag>
      </div>
      <div class="operation-progress-card__actions">
        <el-button
          v-if="isActive"
          size="small"
          type="danger"
          plain
          :disabled="!job.canCancel || isCancelling"
          @click="requestCancel"
        >
          {{ isCancelling ? "取消中…" : "取消" }}
        </el-button>
        <el-button
          v-if="dismissible && !isActive"
          size="small"
          text
          @click="emit('dismiss', job.id)"
        >
          收起
        </el-button>
      </div>
    </div>

    <el-progress
      v-if="isActive"
      class="operation-progress-card__bar"
      :percentage="hasDeterminateProgress ? percentage : 0"
      :indeterminate="!hasDeterminateProgress"
      :stroke-width="8"
      :status="isCancelling ? 'warning' : undefined"
    />

    <div class="operation-progress-card__meta">
      <span v-if="job.stage">{{ job.stage }}</span>
      <span v-if="job.message">{{ job.message }}</span>
      <span v-if="hasDeterminateProgress && progressText">{{ progressText }}</span>
    </div>

    <el-alert
      v-if="job.errorMessage"
      class="operation-progress-card__error"
      type="error"
      :closable="false"
      show-icon
      :title="job.errorMessage"
    />

    <ul v-if="job.warnings?.length" class="operation-progress-card__warnings">
      <li v-for="(warning, index) in job.warnings.slice(0, 5)" :key="index">{{ warning }}</li>
    </ul>
  </div>
</template>

<style scoped>
.operation-progress-card {
  border: 1px solid var(--border-subtle);
  border-radius: 12px;
  padding: 12px 14px;
  background: var(--surface);
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.operation-progress-card--failed { border-color: color-mix(in srgb, var(--danger, #f56c6c) 40%, var(--border-subtle)); }
.operation-progress-card--succeeded { border-color: color-mix(in srgb, var(--success, #67c23a) 40%, var(--border-subtle)); }
.operation-progress-card__head { display: flex; align-items: center; justify-content: space-between; gap: 12px; }
.operation-progress-card__title { display: flex; align-items: center; gap: 10px; min-width: 0; }
.operation-progress-card__name { font-weight: 700; color: var(--text-primary); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.operation-progress-card__actions { display: flex; align-items: center; gap: 6px; flex-shrink: 0; }
.operation-progress-card__bar { margin: 0; }
.operation-progress-card__meta { display: flex; flex-wrap: wrap; gap: 10px; color: var(--text-muted); font-size: 12px; }
.operation-progress-card__error { margin: 0; }
.operation-progress-card__warnings { margin: 0; padding-left: 18px; color: var(--text-muted); font-size: 12px; }
</style>
