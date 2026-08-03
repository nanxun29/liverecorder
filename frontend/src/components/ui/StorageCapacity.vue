<script setup lang="ts">
import { computed } from "vue";

interface StorageCapacityStatus {
  isEnabled: boolean;
  isAvailable: boolean;
  checkedPath: string;
  totalBytes: number;
  usedBytes: number;
  availableBytes: number;
  usagePercent: number;
  freePercent: number;
  tier: string;
  message: string;
}

const props = defineProps<{ status: StorageCapacityStatus }>();

const percentage = computed(() => {
  const value = Number(props.status.usagePercent);
  return Number.isFinite(value) ? Math.min(100, Math.max(0, value)) : 0;
});

const tier = computed(() => props.status.tier?.toLowerCase() || "red");
const statusLabel = computed(() => {
  if (!props.status.isAvailable) return "无法读取";
  if (!props.status.isEnabled) return "保护未启用";
  if (tier.value === "green") return "空间充足";
  if (tier.value === "yellow") return "空间偏低";
  return "空间紧张";
});
const tagType = computed<"success" | "warning" | "danger" | "info">(() => {
  if (!props.status.isAvailable) return "danger";
  if (!props.status.isEnabled) return "info";
  if (tier.value === "green") return "success";
  if (tier.value === "yellow") return "warning";
  return "danger";
});
const barColor = computed(() => {
  if (!props.status.isAvailable) return "var(--danger)";
  if (!props.status.isEnabled) return "var(--text-muted)";
  if (tier.value === "green") return "var(--success)";
  if (tier.value === "yellow") return "var(--warning)";
  return "var(--danger)";
});

function formatBytes(bytes: number) {
  if (!Number.isFinite(bytes) || bytes < 0) return "--";
  const units = ["B", "KB", "MB", "GB", "TB", "PB"];
  let value = bytes;
  let index = 0;
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024;
    index += 1;
  }
  return `${value.toFixed(value >= 100 || index === 0 ? 0 : value >= 10 ? 1 : 2)} ${units[index]}`;
}
</script>

<template>
  <section class="storage-capacity" data-testid="storage-capacity">
    <div class="storage-capacity__header">
      <div>
        <div class="storage-capacity__eyebrow">录制存储</div>
        <div class="storage-capacity__headline">
          <strong>{{ status.isAvailable ? `${percentage.toFixed(1)}%` : "--" }}</strong>
          <span>已使用</span>
        </div>
      </div>
      <el-tag :type="tagType" effect="light">{{ statusLabel }}</el-tag>
    </div>

    <el-progress
      :percentage="percentage"
      :stroke-width="12"
      :show-text="false"
      :color="barColor"
      :aria-label="`存储已使用 ${percentage.toFixed(1)}%`"
    />

    <dl class="storage-capacity__metrics">
      <div><dt>已使用</dt><dd>{{ status.isAvailable ? formatBytes(status.usedBytes) : "--" }}</dd></div>
      <div><dt>可用</dt><dd>{{ status.isAvailable ? formatBytes(status.availableBytes) : "--" }}</dd></div>
      <div><dt>总容量</dt><dd>{{ status.isAvailable ? formatBytes(status.totalBytes) : "--" }}</dd></div>
      <div><dt>剩余比例</dt><dd>{{ status.isAvailable ? `${status.freePercent.toFixed(1)}%` : "--" }}</dd></div>
    </dl>

    <div class="storage-capacity__foot">
      <span class="storage-capacity__path" :title="status.checkedPath">{{ status.checkedPath || "未配置输出路径" }}</span>
      <el-tooltip v-if="status.message" :content="status.message" placement="top">
        <span class="storage-capacity__help" tabindex="0">状态说明</span>
      </el-tooltip>
    </div>
  </section>
</template>

<style scoped>
.storage-capacity { display: grid; gap: 18px; }
.storage-capacity__header { display: flex; align-items: flex-start; justify-content: space-between; gap: 16px; }
.storage-capacity__eyebrow { color: var(--text-muted); font-size: 12px; font-weight: 700; }
.storage-capacity__headline { display: flex; align-items: baseline; gap: 8px; margin-top: 5px; }
.storage-capacity__headline strong { color: var(--text-primary); font-size: 30px; line-height: 1; font-variant-numeric: tabular-nums; }
.storage-capacity__headline span { color: var(--text-muted); font-size: 13px; }
.storage-capacity__metrics { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px; margin: 0; }
.storage-capacity__metrics > div { min-width: 0; padding: 10px 12px; border-radius: var(--radius-sm); background: var(--surface-muted); }
.storage-capacity__metrics dt { color: var(--text-muted); font-size: 11px; }
.storage-capacity__metrics dd { margin: 4px 0 0; color: var(--text-primary); font-size: 13px; font-weight: 700; font-variant-numeric: tabular-nums; }
.storage-capacity__foot { display: flex; align-items: center; justify-content: space-between; gap: 12px; min-width: 0; color: var(--text-muted); font-size: 12px; }
.storage-capacity__path { min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-family: var(--font-mono); }
.storage-capacity__help { flex: 0 0 auto; color: var(--accent); cursor: help; }
@media (max-width: 640px) {
  .storage-capacity__metrics { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .storage-capacity__foot { align-items: flex-start; flex-direction: column; }
  .storage-capacity__path { width: 100%; white-space: normal; overflow-wrap: anywhere; }
}
</style>
