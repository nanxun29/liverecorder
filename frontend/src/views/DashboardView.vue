<script setup lang="ts">
import { onMounted, ref } from "vue";
import { useRouter } from "vue-router";
import { Bell, Clock, DataAnalysis, House, VideoCamera, Warning } from "@element-plus/icons-vue";
import apiClient, { getApiErrorMessage } from "@/api/client";
import MetricCard from "@/components/ui/MetricCard.vue";
import type { DashboardData } from "@/types";
import { sessionStatusLabelMap } from "@/types";

const router = useRouter();
const loading = ref(false);
const loadError = ref("");
const data = ref<DashboardData | null>(null);

function formatDuration(seconds?: number) {
  if (typeof seconds !== "number" || !Number.isFinite(seconds) || seconds <= 0) return "-";
  const h = Math.floor(seconds / 3600);
  const m = Math.floor((seconds % 3600) / 60);
  if (h > 0) return `${h}h ${m}m`;
  return `${m}m`;
}

function formatDataSize(bytes?: number) {
  if (typeof bytes !== "number" || bytes <= 0) return "-";
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  if (bytes < 1024 * 1024 * 1024) return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
  return `${(bytes / 1024 / 1024 / 1024).toFixed(2)} GB`;
}

function formatDate(value?: string) {
  return value ? new Date(value).toLocaleString() : "-";
}

function sessionStatusTagType(status: number): "" | "success" | "warning" | "danger" | "info" {
  if (status === 2) return "success";
  if (status === 5) return "danger";
  if (status === 4 || status === 6) return "info";
  return "warning";
}

function storageTierTagType(): "success" | "warning" | "danger" {
  const tier = data.value?.storageStatus.tier;
  if (tier === "Green") return "success";
  if (tier === "Yellow") return "warning";
  return "danger";
}

function storageTierLabel(): string {
  const tier = data.value?.storageStatus.tier;
  if (tier === "Green") return "正常";
  if (tier === "Yellow") return "警告";
  return "紧急";
}

async function loadData() {
  loading.value = true;
  loadError.value = "";
  try {
    const { data: result } = await apiClient.get<DashboardData>("/dashboard");
    data.value = result;
  } catch (error) {
    loadError.value = getApiErrorMessage(error, "仪表盘数据加载失败。");
  } finally {
    loading.value = false;
  }
}

onMounted(loadData);
</script>

<template>
  <div class="page-stack">
    <div class="page-header">
      <div>
        <div class="page-kicker">系统概览</div>
        <h1 class="page-title">仪表盘</h1>
        <p class="page-subtitle">系统运行状态一览，包含直播间、录制会话、弹幕和存储概况。</p>
      </div>
      <div class="header-actions">
        <el-button @click="loadData" :loading="loading">刷新</el-button>
      </div>
    </div>

    <el-alert v-if="loadError" class="page-error-alert" type="error" :closable="false" show-icon :title="loadError" />

    <el-skeleton v-if="loading && !data" animated :rows="6" />

    <template v-else-if="data">
      <!-- KPI -->
      <div class="stats-grid">
        <MetricCard label="正在录制" :value="data.activeRecordingCount">
          <template #icon><el-icon :size="18"><VideoCamera /></el-icon></template>
        </MetricCard>
        <MetricCard label="直播间" :value="`${data.liveRoomCount} / ${data.offlineRoomCount}`" description="共接入">
          <template #icon><el-icon :size="18"><House /></el-icon></template>
        </MetricCard>
        <MetricCard label="今日录制时长" :value="formatDuration(data.todayRecordingSeconds)">
          <template #icon><el-icon :size="18"><Clock /></el-icon></template>
        </MetricCard>
        <MetricCard label="今日数据量" :value="formatDataSize(data.todayDataBytes)">
          <template #icon><el-icon :size="18"><DataAnalysis /></el-icon></template>
        </MetricCard>
        <MetricCard label="今日弹幕" :value="data.todayDanmakuCount.toLocaleString()">
          <template #icon><el-icon :size="18"><Bell /></el-icon></template>
        </MetricCard>
        <MetricCard
          label="24h 异常"
          :value="data.recentErrorCount"
          :description="data.recentErrorCount > 0 ? '请前往系统日志页面排查' : '系统运行正常'"
        >
          <template #icon><el-icon :size="18"><Warning /></el-icon></template>
        </MetricCard>
      </div>

      <!-- storage + queue -->
      <el-row :gutter="18">
        <el-col :lg="12" :sm="24">
          <el-card class="surface-card" shadow="never">
            <h3 class="section-title">存储状态</h3>
            <p class="section-subtitle">录制输出路径的磁盘剩余空间和当前录制保护阈值。</p>
            <div style="display:flex;align-items:center;gap:28px;margin-top:18px">
              <div class="ring-wrap" :style="{ background: `conic-gradient(var(--success) ${Number(data.storageStatus.usagePercent.toFixed(1))}%, var(--surface-hover) 0)` }">
                <div class="ring-inner">
                  <div class="ring-num">{{ data.storageStatus.usagePercent.toFixed(1) }}%</div>
                  <div class="ring-cap">已使用</div>
                </div>
              </div>
              <div style="flex:1;display:grid;gap:14px">
                <div>
                  <div style="font-size:12px;color:var(--text-muted)">可用空间</div>
                  <div style="font-size:18px;font-weight:700;font-variant-numeric:tabular-nums">
                    {{ formatDataSize(data.storageStatus.availableBytes) }}
                    <span style="font-size:13px;font-weight:500;color:var(--text-muted)">/ 总计</span>
                  </div>
                </div>
                <div style="display:flex;gap:24px">
                  <div><div style="font-size:12px;color:var(--text-muted)">水位线</div><el-tag :type="storageTierTagType()" size="small">{{ storageTierLabel() }}</el-tag></div>
                  <div><div style="font-size:12px;color:var(--text-muted)">说明</div><div style="font-size:13px;font-weight:500;color:var(--text-secondary)">{{ data.storageStatus.message || "-" }}</div></div>
                </div>
              </div>
            </div>
          </el-card>
        </el-col>
        <el-col :lg="12" :sm="24">
          <el-card class="surface-card" shadow="never">
            <h3 class="section-title">处理队列</h3>
            <p class="section-subtitle">待转码和待上传的文件积压情况。</p>
            <div style="display:grid;gap:14px;margin-top:18px">
              <div style="display:flex;align-items:center;justify-content:space-between;padding:14px 16px;border:1px solid var(--border-subtle);border-radius:var(--radius-sm);background:var(--surface-muted)">
                <div><div style="font-weight:600;font-size:13.5px">待转码</div><div style="font-size:12px;color:var(--text-muted)">FFmpeg 后处理队列</div></div>
                <div :style="{ fontSize: '26px', fontWeight: 800, fontVariantNumeric: 'tabular-nums', color: data.pendingTranscodeCount > 0 ? 'var(--warning)' : 'var(--text-primary)' }">{{ data.pendingTranscodeCount }}</div>
              </div>
              <div style="display:flex;align-items:center;justify-content:space-between;padding:14px 16px;border:1px solid var(--border-subtle);border-radius:var(--radius-sm);background:var(--surface-muted)">
                <div><div style="font-weight:600;font-size:13.5px">待上传</div><div style="font-size:12px;color:var(--text-muted)">WebDAV / S3 / OpenList</div></div>
                <div :style="{ fontSize: '26px', fontWeight: 800, fontVariantNumeric: 'tabular-nums', color: data.pendingUploadCount > 0 ? 'var(--warning)' : 'var(--text-primary)' }">{{ data.pendingUploadCount }}</div>
              </div>
              <div style="display:flex;align-items:center;justify-content:space-between;padding:14px 16px;border:1px solid var(--border-subtle);border-radius:var(--radius-sm);background:var(--surface-muted)">
                <div><div style="font-weight:600;font-size:13.5px">积压数据量</div><div style="font-size:12px;color:var(--text-muted)">等待归档的本地文件总量</div></div>
                <div style="font-size:20px;font-weight:700;font-variant-numeric:tabular-nums">{{ formatDataSize(data.queuedDataBytes) }}</div>
              </div>
            </div>
          </el-card>
        </el-col>
      </el-row>

      <!-- recent sessions + top rooms -->
      <el-row :gutter="18">
        <el-col :lg="12" :sm="24">
          <el-card class="surface-card" shadow="never">
            <h3 class="section-title">最近会话</h3>
            <p class="section-subtitle">最近创建的录制会话，点击可跳转至详情。</p>
            <div class="table-scroll-shell" style="margin-top:14px">
              <el-table :data="data.recentSessions" class="premium-table" size="small">
                <el-table-column label="直播间" min-width="140" prop="liveRoomTitle" />
                <el-table-column label="状态" width="90">
                  <template #default="{ row }">
                    <el-tag :type="sessionStatusTagType(row.status)" size="small">
                      {{ sessionStatusLabelMap[row.status] }}
                    </el-tag>
                  </template>
                </el-table-column>
                <el-table-column label="分片" width="60" prop="segmentCount" />
                <el-table-column label="开始时间" width="160">
                  <template #default="{ row }">{{ formatDate(row.startedAt) }}</template>
                </el-table-column>
                <el-table-column label="操作" width="80">
                  <template #default="{ row }">
                    <el-button size="small" @click="router.push({ name: 'record-session-detail', params: { id: row.id } })">查看</el-button>
                  </template>
                </el-table-column>
              </el-table>
            </div>
          </el-card>
        </el-col>
        <el-col :lg="12" :sm="24">
          <el-card class="surface-card" shadow="never">
            <h3 class="section-title">今日热门直播间</h3>
            <p class="section-subtitle">今日录制时长最长的直播间（Top 5）。</p>
            <div class="table-scroll-shell" style="margin-top:14px">
              <el-table :data="data.topRooms" class="premium-table" size="small">
                <el-table-column label="直播间" min-width="130">
                  <template #default="{ row }">{{ row.title || row.anchorName || "-" }}</template>
                </el-table-column>
                <el-table-column label="平台" width="90" prop="platformName" />
                <el-table-column label="会话数" width="70" prop="sessionCount" />
                <el-table-column label="录制时长" width="100">
                  <template #default="{ row }">{{ formatDuration(row.totalDurationSeconds) }}</template>
                </el-table-column>
                <el-table-column label="操作" width="80">
                  <template #default="{ row }">
                    <el-button size="small" @click="router.push({ name: 'live-rooms' })">查看</el-button>
                  </template>
                </el-table-column>
              </el-table>
            </div>
          </el-card>
        </el-col>
      </el-row>
    </template>
  </div>
</template>

<style scoped>
.page-stack { display: grid; gap: var(--page-gap); }
.header-actions { align-self: center; }
.page-error-alert { border-radius: var(--radius-md); }

.ring-wrap {
  --p: 32;
  width: 92px; height: 92px; flex-shrink: 0;
  border-radius: 99px; display: grid; place-items: center;
}
.ring-inner {
  width: 70px; height: 70px; border-radius: 99px;
  background: var(--surface); display: grid; place-items: center; text-align: center;
}
.ring-num { font-size: 20px; font-weight: 800; line-height: 1; }
.ring-cap { font-size: 10.5px; color: var(--text-muted); margin-top: 2px; }

@media (max-width: 768px) {
  .header-actions { width: 100%; }
  .header-actions :deep(.el-button) { flex: 1; }
  .ring-wrap { width: 68px; height: 68px; }
  .ring-inner { width: 50px; height: 50px; }
  .ring-num { font-size: 16px; }
}
</style>
