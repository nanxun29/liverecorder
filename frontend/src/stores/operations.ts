import { computed, ref } from "vue";
import { defineStore } from "pinia";
import { ElMessage, ElNotification } from "element-plus";
import {
  buildOperationsStreamUrl,
  cancelOperation,
  getOperation,
  isTerminalStatus,
  listOperations,
  operationJobStatusLabels,
  type OperationJob
} from "@/api/operations";
import { getApiErrorMessage, isRequestCancelled } from "@/api/client";

const TRACKED_STORAGE_KEY = "live-recorder-operation-jobs";
const POLL_INTERVAL_MS = 2000;

function readTrackedIds(): string[] {
  const raw = localStorage.getItem(TRACKED_STORAGE_KEY) ?? sessionStorage.getItem(TRACKED_STORAGE_KEY);
  if (!raw) {
    return [];
  }

  try {
    const parsed = JSON.parse(raw);
    return Array.isArray(parsed) ? parsed.filter((item): item is string => typeof item === "string") : [];
  } catch {
    return [];
  }
}

function persistTrackedIds(ids: string[]) {
  const payload = JSON.stringify(ids.slice(0, 50));
  localStorage.setItem(TRACKED_STORAGE_KEY, payload);
  sessionStorage.setItem(TRACKED_STORAGE_KEY, payload);
}

/**
 * Single place that follows background operations: enqueue stores the job here, the store keeps it
 * fresh through SSE (falling back to polling), survives a page reload, and exposes cancel().
 */
export const useOperationsStore = defineStore("operations", () => {
  const jobs = ref<Record<string, OperationJob>>({});
  const trackedIds = ref<string[]>(readTrackedIds());
  const loading = ref(false);
  const errorMessage = ref<string | null>(null);

  let pollTimer: number | null = null;
  let eventSource: EventSource | null = null;
  let polling = false;
  const settleHandlers = new Map<string, (job: OperationJob) => void>();

  const allJobs = computed(() => Object.values(jobs.value));
  const activeJobs = computed(() => allJobs.value.filter((job) => !isTerminalStatus(job.status)));
  const trackedJobs = computed(() =>
    trackedIds.value.map((id) => jobs.value[id]).filter((job): job is OperationJob => Boolean(job))
  );
  const recentTrackedJobs = computed(() =>
    trackedJobs.value
      .slice()
      .sort((a, b) => (b.createdAt ?? "").localeCompare(a.createdAt ?? ""))
      .slice(0, 5)
  );

  function rememberTrackedId(id: string) {
    if (trackedIds.value.includes(id)) {
      return;
    }

    trackedIds.value = [id, ...trackedIds.value].slice(0, 50);
    persistTrackedIds(trackedIds.value);
  }

  function forgetTrackedId(id: string) {
    trackedIds.value = trackedIds.value.filter((item) => item !== id);
    persistTrackedIds(trackedIds.value);
  }

  function applyJob(job: OperationJob, notify = true) {
    const previous = jobs.value[job.id];
    jobs.value = { ...jobs.value, [job.id]: job };
    rememberTrackedId(job.id);

    if (!notify || !previous || isTerminalStatus(previous.status)) {
      return;
    }

    if (isTerminalStatus(job.status)) {
      const settleHandler = settleHandlers.get(job.id);
      if (settleHandler) {
        settleHandlers.delete(job.id);
        try {
          settleHandler(job);
        } catch {
          // A failing refresh callback must never break job tracking.
        }
      }

      const label = operationJobStatusLabels[job.status] ?? job.status;
      if (job.status === "succeeded") {
        ElNotification({
          title: "后台任务完成",
          message: job.message ?? `${job.kind} 已完成`,
          type: "success",
          duration: 4000
        });
      } else if (job.status === "cancelled") {
        ElNotification({
          title: "后台任务已取消",
          message: job.message ?? `${job.kind} 已取消`,
          type: "info",
          duration: 3000
        });
      } else {
        ElNotification({
          title: `后台任务${label}`,
          message: job.errorMessage ?? job.message ?? `${job.kind} 失败`,
          type: "error",
          duration: 8000
        });
      }
    }
  }

  /** Registers a fresh job returned by an enqueue endpoint and starts following it. */
  function track(job: OperationJob, onSettled?: (job: OperationJob) => void) {
    if (onSettled) {
      settleHandlers.set(job.id, onSettled);
    }

    applyJob(job, false);
    ensureFollowing();
  }

  async function refresh(id: string) {
    try {
      const job = await getOperation(id);
      applyJob(job);
      return job;
    } catch (error) {
      if (!isRequestCancelled(error)) {
        errorMessage.value = getApiErrorMessage(error);
      }

      return null;
    }
  }

  async function refreshAll() {
    if (polling) {
      return;
    }

    polling = true;
    loading.value = true;
    try {
      const response = await listOperations(true, 50);
      for (const job of response.items) {
        applyJob(job, false);
      }

      errorMessage.value = null;
    } catch (error) {
      if (!isRequestCancelled(error)) {
        errorMessage.value = getApiErrorMessage(error);
      }
    } finally {
      loading.value = false;
      polling = false;
    }
  }

  async function cancel(id: string) {
    const current = jobs.value[id];
    if (current && current.status === "cancelled") {
      return;
    }

    try {
      const job = await cancelOperation(id);
      applyJob(job, false);
      ElMessage({ message: "已发送取消请求。", type: "info" });
    } catch (error) {
      ElMessage.error(getApiErrorMessage(error, "取消失败，请稍后重试。"));
    }
  }

  function ensureFollowing() {
    if (pollTimer !== null) {
      return;
    }

    pollTimer = window.setInterval(() => {
      const pending = activeJobs.value;
      if (pending.length === 0) {
        stopFollowing();
        return;
      }

      void refreshAll();
    }, POLL_INTERVAL_MS);

    void refreshAll();
  }

  function connectStream(token: string) {
    if (eventSource || !token) {
      return;
    }

    try {
      const source = new EventSource(buildOperationsStreamUrl(token));
      source.addEventListener("operation", (event) => {
        try {
          applyJob(JSON.parse((event as MessageEvent).data) as OperationJob);
        } catch {
          // Ignore malformed frames.
        }
      });
      source.onerror = () => {
        // EventSource reconnects on its own; REST polling remains the fallback.
      };
      eventSource = source;
    } catch {
      eventSource = null;
    }
  }

  function stopFollowing() {
    if (pollTimer !== null) {
      window.clearInterval(pollTimer);
      pollTimer = null;
    }
  }

  function disconnectStream() {
    eventSource?.close();
    eventSource = null;
  }

  /** Reloads jobs that were still running when the page was last closed. */
  async function resumeTracked() {
    if (trackedIds.value.length === 0) {
      return;
    }

    await refreshAll();
    const stillActive = trackedJobs.value.filter((job) => !isTerminalStatus(job.status));
    if (stillActive.length > 0) {
      ensureFollowing();
    }
  }

  function dismiss(id: string) {
    forgetTrackedId(id);
    const next = { ...jobs.value };
    delete next[id];
    jobs.value = next;
  }

  return {
    jobs,
    trackedIds,
    loading,
    errorMessage,
    allJobs,
    activeJobs,
    trackedJobs,
    recentTrackedJobs,
    track,
    refresh,
    refreshAll,
    cancel,
    ensureFollowing,
    stopFollowing,
    connectStream,
    disconnectStream,
    resumeTracked,
    dismiss
  };
});
