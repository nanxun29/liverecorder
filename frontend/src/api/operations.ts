import apiClient, { buildApiUrl, requestOptions, type RequestExtras } from "@/api/client";

export interface OperationJob {
  id: string;
  kind: string;
  status: "queued" | "running" | "succeeded" | "failed" | "cancelled";
  stage?: string | null;
  message?: string | null;
  progressCurrent: number;
  progressTotal: number;
  progressPercent?: number | null;
  progressUnit?: string | null;
  warnings: string[];
  errorMessage?: string | null;
  result?: unknown;
  concurrencyKey?: string | null;
  createdAt: string;
  startedAt?: string | null;
  completedAt?: string | null;
  cancelRequestedAt?: string | null;
  canCancel: boolean;
}

export interface OperationJobListResponse {
  items: OperationJob[];
  totalCount: number;
}

export async function getOperation(id: string, extras?: RequestExtras): Promise<OperationJob> {
  const { data } = await apiClient.get<OperationJob>(`/operations/${id}`, requestOptions(extras));
  return data;
}

export async function listOperations(
  activeOnly = true,
  take = 50,
  extras?: RequestExtras
): Promise<OperationJobListResponse> {
  const { data } = await apiClient.get<OperationJobListResponse>("/operations", {
    params: { active: activeOnly, take },
    ...requestOptions(extras)
  });
  return data;
}

export async function cancelOperation(id: string, extras?: RequestExtras): Promise<OperationJob> {
  const { data } = await apiClient.post<OperationJob>(`/operations/${id}/cancel`, undefined, requestOptions(extras));
  return data;
}

/** SSE url for live operation updates (authenticated through the query token like the other stream). */
export function buildOperationsStreamUrl(token: string) {
  return buildApiUrl("/operations/stream", { access_token: token });
}

export const operationJobStatusLabels: Record<string, string> = {
  queued: "排队中",
  running: "进行中",
  succeeded: "已完成",
  failed: "失败",
  cancelled: "已取消"
};

export const operationJobKindLabels: Record<string, string> = {
  "liveRooms.create": "解析并添加直播间",
  "liveRooms.import": "批量导入直播间",
  "liveRooms.refresh": "检测直播间状态",
  "liveRooms.delete": "删除直播间",
  "recordTasks.start": "启动录制",
  "recordTasks.delete": "清理录制分片",
  "recordTasks.deleteMissingFiles": "清理无文件分片",
  "recordTasks.transcode": "手动转码 MP4",
  "recordTasks.eventScript": "触发完成事件脚本",
  "recovery.retryLiveRoom": "重试直播间开录",
  "recovery.retryLiveRooms": "重试异常直播间开录",
  "recovery.resumeFinalizations": "批量恢复转码任务",
  "recovery.resumeFinalization": "恢复单条转码任务",
  "recovery.repairArtifact": "非破坏修复录制产物",
  "recovery.acceptArtifact": "确认有效产物",
  "media.transcodeFile": "单文件转码 MP4",
  "upload.session": "上传录制会话",
  "upload.task": "上传录制分片",
  "upload.batchTasks": "批量上传产物",
  "upload.retryMatching": "批量重试上传任务",
  "reports.dailyPush": "推送回顾日报",
  "settings.testEventScript": "测试事件脚本"
};

export const cleanupOperationKindLabels: Record<string, string> = {
  selected: "清理选中录制会话",
  conditional: "按条件清理录制会话",
  empty: "清理空录制会话",
  retention: "保留策略清理"
};

export function getOperationJobTitle(job: Pick<OperationJob, "kind">) {
  return operationJobKindLabels[job.kind] ?? "后台任务";
}

export function isTerminalStatus(status: string) {
  return status === "succeeded" || status === "failed" || status === "cancelled";
}

export function isCleanupTerminalStatus(status: string) {
  return status === "completed" || status === "failed" || status === "cancelled";
}
