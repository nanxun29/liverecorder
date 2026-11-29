import { ElMessage } from "element-plus";
import apiClient, { getApiErrorMessage } from "@/api/client";
import type { OperationJob } from "@/api/operations";
import { useOperationsStore } from "@/stores/operations";

export interface JobSubmissionOptions {
  successMessage?: string;
  onSettled?: (job: OperationJob) => void;
}

/**
 * Submits a long running operation and hands the returned job to the operations store, so the user
 * always gets an immediate acknowledgement plus a progress/cancel affordance instead of a frozen page.
 */
export function useJobSubmission() {
  const operationsStore = useOperationsStore();

  async function submitJob(
    path: string,
    body?: unknown,
    options?: JobSubmissionOptions
  ): Promise<OperationJob | null> {
    try {
      const { data } = await apiClient.post<OperationJob>(path, body);
      operationsStore.track(data, options?.onSettled);
      ElMessage.success(options?.successMessage ?? "已提交后台任务，可在进度卡片中查看或取消。");
      return data;
    } catch (error) {
      ElMessage.error(getApiErrorMessage(error, "提交后台任务失败，请稍后重试。"));
      return null;
    }
  }

  return { operationsStore, submitJob };
}
