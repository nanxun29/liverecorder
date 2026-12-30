import { toast } from "sonner";
import apiClient, { getApiErrorMessage } from "@/api/client";
import type { OperationJob } from "@/api/operations";
import { useOperationsStore } from "@/stores/operations-store";

export interface JobSubmissionOptions {
  successMessage?: string;
  onSettled?: (job: OperationJob) => void;
  method?: "post" | "delete";
  params?: Record<string, unknown>;
}

/**
 * Submits a long running operation and hands the returned job to the operations store, so the user
 * always gets an immediate acknowledgement plus a progress/cancel affordance instead of a frozen page.
 */
export function useJobSubmission() {
  async function submitJob(
    path: string,
    body?: unknown,
    options?: JobSubmissionOptions
  ): Promise<OperationJob | null> {
    try {
      const method = options?.method ?? "post";
      const response =
        method === "delete"
          ? await apiClient.delete<OperationJob>(path, { params: options?.params })
          : await apiClient.post<OperationJob>(path, body, { params: options?.params });
      const data = response.data;
      useOperationsStore.getState().track(data, options?.onSettled);
      toast.success(options?.successMessage ?? "已提交后台任务，可在顶部进度栏查看或取消");
      return data;
    } catch (error) {
      toast.error(getApiErrorMessage(error, "提交后台任务失败，请稍后重试"));
      return null;
    }
  }

  return { submitJob };
}
