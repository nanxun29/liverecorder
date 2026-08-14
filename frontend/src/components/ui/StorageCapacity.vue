<script setup lang="ts">
import { computed } from "vue";

interface StorageCapacityStatus {
  isEnabled: boolean;
  isAvailable: boolean;
  checkedPath: string;
  volumeRoot: string;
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
const ringStyle = computed(() => ({
  background: `conic-gradient(${barColor.value} ${percentage.value}%, var(--surface-strong) 0)`
}));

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
    <div
      class="storage-capacity__ring"
      :style="ringStyle"
      role="img"
      :aria-label="`存储已使用 ${percentage.toFixed(1)}%`"
    >
      <div class="storage-capacity__ring-inner">
        <strong>{{ status.isAvailable ? `${percentage.toFixed(1)}%` : "--" }}</strong>
        <span>已使用</span>
      </div>
    </div>

    <div class="storage-capacity__detail">
      <div class="storage-capacity__summary">
        <strong>{{ status.isAvailable ? `${formatBytes(status.usedBytes)} / ${formatBytes(status.totalBytes)}` : "容量不可用" }}</strong>
        <el-tooltip v-if="status.message" :content="status.message" placement="top">
          <el-tag :type="tagType" effect="light" tabindex="0">{{ statusLabel }}</el-tag>
        </el-tooltip>
        <el-tag v-else :type="tagType" effect="light">{{ statusLabel }}</el-tag>
      </div>
      <p class="storage-capacity__path" :title="status.checkedPath">{{ status.checkedPath || "未配置输出路径" }}</p>
      <p class="storage-capacity__volume" :title="status.volumeRoot">
        检测卷：{{ status.volumeRoot || "--" }}
      </p>

      <dl class="storage-capacity__metrics">
        <div><dt>已使用</dt><dd>{{ status.isAvailable ? formatBytes(status.usedBytes) : "--" }}</dd></div>
        <div><dt>可用</dt><dd>{{ status.isAvailable ? formatBytes(status.availableBytes) : "--" }}</dd></div>
        <div><dt>剩余比例</dt><dd>{{ status.isAvailable ? `${status.freePercent.toFixed(1)}%` : "--" }}</dd></div>
      </dl>
    </div>
  </section>
</template>

<style scoped>
.storage-capacity { display: grid; grid-template-columns: 106px minmax(0, 1fr); align-items: center; gap: 20px; }
.storage-capacity__ring { width: 100px; height: 100px; display: grid; place-items: center; flex: 0 0 auto; border-radius: 50%; }
.storage-capacity__ring-inner { width: 76px; height: 76px; display: grid; place-content: center; border-radius: 50%; background: var(--surface); text-align: center; }
.storage-capacity__ring strong { display: block; color: var(--text-primary); font-size: 19px; line-height: 1.1; font-variant-numeric: tabular-nums; }
.storage-capacity__ring span { margin-top: 3px; color: var(--text-muted); font-size: 9px; }
.storage-capacity__detail { min-width: 0; }
.storage-capacity__summary { display: flex; align-items: center; justify-content: space-between; gap: 12px; }
.storage-capacity__summary > strong { min-width: 0; color: var(--text-primary); font-size: 13px; font-variant-numeric: tabular-nums; }
.storage-capacity__path { margin: 7px 0 0; overflow: hidden; color: var(--text-secondary); font-family: var(--font-mono); font-size: 10px; text-overflow: ellipsis; white-space: nowrap; }
.storage-capacity__volume { margin: 3px 0 0; overflow: hidden; color: var(--text-muted); font-family: var(--font-mono); font-size: 9px; text-overflow: ellipsis; white-space: nowrap; }
.storage-capacity__metrics { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 8px; margin: 13px 0 0; }
.storage-capacity__metrics > div { min-width: 0; padding: 9px; border-radius: var(--radius-sm); background: var(--surface-muted); }
.storage-capacity__metrics dt { color: var(--text-muted); font-size: 9px; }
.storage-capacity__metrics dd { margin: 3px 0 0; overflow: hidden; color: var(--text-primary); font-size: 11px; font-weight: 700; font-variant-numeric: tabular-nums; text-overflow: ellipsis; white-space: nowrap; }
@media (max-width: 640px) {
  .storage-capacity { grid-template-columns: 88px minmax(0, 1fr); gap: 14px; }
  .storage-capacity__ring { width: 82px; height: 82px; }
  .storage-capacity__ring-inner { width: 62px; height: 62px; }
  .storage-capacity__ring strong { font-size: 16px; }
  .storage-capacity__summary { align-items: flex-start; flex-direction: column; gap: 6px; }
  .storage-capacity__metrics { gap: 5px; }
  .storage-capacity__metrics > div { padding: 7px; }
}
</style>
