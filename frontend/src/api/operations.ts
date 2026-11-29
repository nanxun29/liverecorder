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

export function isTerminalStatus(status: string) {
  return status === "succeeded" || status === "failed" || status === "cancelled";
}
