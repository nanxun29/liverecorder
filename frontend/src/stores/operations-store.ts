import { create } from "zustand";
import { toast } from "sonner";
import {
  buildOperationsStreamUrl,
  cancelOperation,
  cleanupOperationKindLabels,
  getOperation,
  getOperationJobTitle,
  isCleanupTerminalStatus,
  isTerminalStatus,
  listOperations,
  operationJobStatusLabels,
  type OperationJob
} from "@/api/operations";
import apiClient, { getApiErrorMessage, isRequestCancelled } from "@/api/client";
import type { CleanupOperation } from "@/types";

const TRACKED_STORAGE_KEY = "live-recorder-operation-jobs";
const TRACKED_CLEANUP_KEY = "live-recorder-cleanup-operations";
const POLL_INTERVAL_MS = 2000;

function readStorageIds(key: string): string[] {
  const raw = localStorage.getItem(key);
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

function persistStorageIds(key: string, ids: string[]) {
  localStorage.setItem(key, JSON.stringify(ids.slice(0, 50)));
}

interface OperationsState {
  jobs: Record<string, OperationJob>;
  trackedIds: string[];
  cleanupOperations: Record<string, CleanupOperation>;
  trackedCleanupIds: string[];
  loading: boolean;
  errorMessage: string | null;
  track: (job: OperationJob, onSettled?: (job: OperationJob) => void) => void;
  trackCleanup: (operation: CleanupOperation, onSettled?: (operation: CleanupOperation) => void) => void;
  cancelCleanup: (id: string) => Promise<void>;
  dismissCleanup: (id: string) => void;
  refresh: (id: string) => Promise<OperationJob | null>;
  refreshAll: () => Promise<void>;
  cancel: (id: string) => Promise<void>;
  ensureFollowing: () => void;
  stopFollowing: () => void;
  connectStream: (token: string) => void;
  disconnectStream: () => void;
  resumeTracked: () => Promise<void>;
  dismiss: (id: string) => void;
}

let pollTimer: number | null = null;
let eventSource: EventSource | null = null;
let polling = false;
let settleHandlers = new Map<string, (job: OperationJob) => void>();
let cleanupSettleHandlers = new Map<string, (operation: CleanupOperation) => void>();

function rememberTrackedId(id: string) {
  const current = useOperationsStore.getState().trackedIds;
  if (current.includes(id)) {
    return;
  }

  const next = [id, ...current].slice(0, 50);
  persistStorageIds(TRACKED_STORAGE_KEY, next);
  useOperationsStore.setState({ trackedIds: next });
}

function forgetTrackedId(id: string) {
  const next = useOperationsStore.getState().trackedIds.filter((item) => item !== id);
  persistStorageIds(TRACKED_STORAGE_KEY, next);
  useOperationsStore.setState({ trackedIds: next });
}

function rememberCleanupId(id: string) {
  const current = useOperationsStore.getState().trackedCleanupIds;
  if (current.includes(id)) {
    return;
  }

  const next = [id, ...current].slice(0, 20);
  persistStorageIds(TRACKED_CLEANUP_KEY, next);
  useOperationsStore.setState({ trackedCleanupIds: next });
}

function forgetCleanupId(id: string) {
  const next = useOperationsStore.getState().trackedCleanupIds.filter((item) => item !== id);
  persistStorageIds(TRACKED_CLEANUP_KEY, next);
  useOperationsStore.setState({ trackedCleanupIds: next });
}

function applyCleanupOperation(operation: CleanupOperation, notify = true) {
  const state = useOperationsStore.getState();
  const previous = state.cleanupOperations[operation.id];
  useOperationsStore.setState({
    cleanupOperations: { ...state.cleanupOperations, [operation.id]: operation }
  });
  rememberCleanupId(operation.id);

  if (isCleanupTerminalStatus(operation.status)) {
    forgetCleanupId(operation.id);
  }

  if (!notify || !previous || isCleanupTerminalStatus(previous.status)) {
    return;
  }

  if (isCleanupTerminalStatus(operation.status)) {
    const settleHandler = cleanupSettleHandlers.get(operation.id);
    if (settleHandler) {
      cleanupSettleHandlers.delete(operation.id);
      try {
        settleHandler(operation);
      } catch {
        // Non-fatal callback error.
      }
    }

    const title = cleanupOperationKindLabels[operation.kind] ?? "清理任务";
    if (operation.status === "completed") {
      toast.success("清理任务完成", {
        description: `${title}：已删除 ${operation.deletedSessionCount} 个会话、${operation.deletedFileCount} 个文件`,
        duration: 4000
      });
    } else if (operation.status === "cancelled") {
      toast.info("清理任务已取消", {
        description: `${title}已停止`,
        duration: 3000
      });
    } else {
      toast.error("清理任务失败", {
        description: operation.errorMessage ?? `${title}失败`,
        duration: 8000
      });
    }
  }
}

function applyJob(job: OperationJob, notify = true) {
  const state = useOperationsStore.getState();
  const previous = state.jobs[job.id];
  useOperationsStore.setState({ jobs: { ...state.jobs, [job.id]: job } });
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

    const title = getOperationJobTitle(job);
    const label = operationJobStatusLabels[job.status] ?? job.status;
    if (job.status === "succeeded") {
      toast.success("后台任务完成", {
        description: job.message ?? `${title}已完成`,
        duration: 4000
      });
    } else if (job.status === "cancelled") {
      toast.info("后台任务已取消", {
        description: job.message ?? `${title}已取消`,
        duration: 3000
      });
    } else {
      toast.error(`后台任务${label}`, {
        description: job.errorMessage ?? job.message ?? `${title}失败`,
        duration: 8000
      });
    }
  }
}

async function refreshCleanupOperationsInternal() {
  const state = useOperationsStore.getState();
  const activeCleanupIds = Array.from(
    new Set([
      ...state.trackedCleanupIds,
      ...Object.values(state.cleanupOperations)
        .filter((op) => !isCleanupTerminalStatus(op.status))
        .map((op) => op.id)
    ])
  );
  if (activeCleanupIds.length === 0) {
    return;
  }

  await Promise.all(
    activeCleanupIds.map(async (id) => {
      try {
        const { data } = await apiClient.get<CleanupOperation>(`/cleanup-operations/${id}`);
        applyCleanupOperation(data, true);
      } catch {
        // If cleanup op is gone/expired, forget it quietly.
        forgetCleanupId(id);
      }
    })
  );
}

async function refreshAllInternal() {
  if (polling) {
    return;
  }

  polling = true;
  useOperationsStore.setState({ loading: true });
  try {
    const [response] = await Promise.all([
      listOperations(true, 50),
      refreshCleanupOperationsInternal()
    ]);
    const activeIds = new Set(response.items.map((item) => item.id));
    for (const job of response.items) {
      applyJob(job, false);
    }

    // Reconcile previously active jobs that disappeared from activeOnly=true (e.g. finished while SSE disconnected).
    const staleActiveJobs = Object.values(useOperationsStore.getState().jobs).filter(
      (job) => !isTerminalStatus(job.status) && !activeIds.has(job.id)
    );
    await Promise.all(
      staleActiveJobs.map(async (stale) => {
        try {
          const latest = await getOperation(stale.id);
          applyJob(latest, true);
        } catch {
          // If the backend no longer has this job, keep polling non-fatal.
        }
      })
    );

    useOperationsStore.setState({ errorMessage: null });
  } catch (error) {
    if (!isRequestCancelled(error)) {
      useOperationsStore.setState({ errorMessage: getApiErrorMessage(error) });
    }
  } finally {
    useOperationsStore.setState({ loading: false });
    polling = false;
  }
}

export const useOperationsStore = create<OperationsState>()((set, get) => ({
  jobs: {},
  trackedIds: readStorageIds(TRACKED_STORAGE_KEY),
  cleanupOperations: {},
  trackedCleanupIds: readStorageIds(TRACKED_CLEANUP_KEY),
  loading: false,
  errorMessage: null,

  /** Registers a fresh job returned by an enqueue endpoint and starts following it. */
  track: (job, onSettled) => {
    if (onSettled) {
      settleHandlers.set(job.id, onSettled);
    }

    applyJob(job, false);
    get().ensureFollowing();
  },

  trackCleanup: (operation, onSettled) => {
    if (onSettled) {
      cleanupSettleHandlers.set(operation.id, onSettled);
    }

    applyCleanupOperation(operation, false);
    get().ensureFollowing();
  },

  cancelCleanup: async (id) => {
    try {
      const { data } = await apiClient.post<CleanupOperation>(`/cleanup-operations/${id}/cancel`);
      applyCleanupOperation(data, false);
      toast.info("已发送取消清理请求");
    } catch (error) {
      toast.error(getApiErrorMessage(error, "取消清理失败，请稍后重试"));
    }
  },

  dismissCleanup: (id) => {
    forgetCleanupId(id);
    const next = { ...get().cleanupOperations };
    delete next[id];
    set({ cleanupOperations: next });
  },

  refresh: async (id) => {
    try {
      const job = await getOperation(id);
      applyJob(job);
      return job;
    } catch (error) {
      if (!isRequestCancelled(error)) {
        set({ errorMessage: getApiErrorMessage(error) });
      }

      return null;
    }
  },

  refreshAll: refreshAllInternal,

  cancel: async (id) => {
    const current = get().jobs[id];
    if (current && current.status === "cancelled") {
      return;
    }

    try {
      const job = await cancelOperation(id);
      applyJob(job, false);
      toast.info("已发送取消请求");
    } catch (error) {
      toast.error(getApiErrorMessage(error, "取消失败，请稍后重试"));
    }
  },

  ensureFollowing: () => {
    if (pollTimer !== null) {
      return;
    }

    pollTimer = window.setInterval(() => {
      const state = get();
      const pendingJobs = Object.values(state.jobs).filter((job) => !isTerminalStatus(job.status));
      const pendingCleanups = Object.values(state.cleanupOperations).filter(
        (op) => !isCleanupTerminalStatus(op.status)
      );
      if (pendingJobs.length === 0 && pendingCleanups.length === 0) {
        get().stopFollowing();
        return;
      }

      void refreshAllInternal();
    }, POLL_INTERVAL_MS);

    void refreshAllInternal();
  },

  connectStream: (token) => {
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
  },

  stopFollowing: () => {
    if (pollTimer !== null) {
      window.clearInterval(pollTimer);
      pollTimer = null;
    }
  },

  disconnectStream: () => {
    eventSource?.close();
    eventSource = null;
  },

  /** Reloads active jobs and cleanup operations on mount/reconnection. */
  resumeTracked: async () => {
    await refreshAllInternal();
    const state = get();
    const stillActiveJobs = Object.values(state.jobs).filter((job) => !isTerminalStatus(job.status));
    const stillActiveCleanups = Object.values(state.cleanupOperations).filter(
      (op) => !isCleanupTerminalStatus(op.status)
    );
    if (stillActiveJobs.length > 0 || stillActiveCleanups.length > 0) {
      get().ensureFollowing();
    }
  },

  dismiss: (id) => {
    forgetTrackedId(id);
    const next = { ...get().jobs };
    delete next[id];
    set({ jobs: next });
  }
}));

export function resetOperationTrackingRuntime() {
  settleHandlers = new Map();
  cleanupSettleHandlers = new Map();
}

export function selectAllJobs(state: OperationsState) {
  return Object.values(state.jobs);
}

export function selectActiveJobs(state: OperationsState) {
  return selectAllJobs(state).filter((job) => !isTerminalStatus(job.status));
}

export function selectTrackedJobs(state: OperationsState) {
  return state.trackedIds.map((id) => state.jobs[id]).filter((job): job is OperationJob => Boolean(job));
}

export function selectRecentTrackedJobs(state: OperationsState) {
  return selectTrackedJobs(state)
    .slice()
    .sort((a, b) => (b.createdAt ?? "").localeCompare(a.createdAt ?? ""))
    .slice(0, 5);
}
