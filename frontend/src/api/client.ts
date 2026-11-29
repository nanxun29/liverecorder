import axios from "axios";
import { ElNotification } from "element-plus";
import { markBackendAvailable, markBackendUnavailable } from "@/composables/useBackendStatus";
import { isNoBackendPreviewMode } from "@/utils/devPreview";

const apiBaseUrl = "/api";

const apiClient = axios.create({
  baseURL: apiBaseUrl,
  timeout: 30000
});

let lastBackendUnavailableNotificationAt = 0;
const backendUnavailableNotificationIntervalMs = 8000;

function isDefaultAxiosMessage(message: string) {
  return (
    /^Request failed with status code \d+$/i.test(message) ||
    message === "Network Error" ||
    message.toLowerCase().includes("timeout")
  );
}

function joinApiUrl(path: string) {
  const normalizedPath = path.startsWith("/") ? path : `/${path}`;
  const base = apiBaseUrl.replace(/\/+$/, "");
  return `${base}${normalizedPath}`;
}

function getStatusFallbackMessage(status?: number) {
  switch (status) {
    case 400:
      return "请求参数有误，请检查后重试。";
    case 401:
      return "登录状态已失效，请重新登录。";
    case 403:
      return "当前没有权限执行该操作。";
    case 404:
      return "请求的接口不存在，请确认前后端版本一致。";
    case 409:
      return "请求发生冲突，请刷新后重试。";
    case 422:
      return "提交的数据格式不正确，请检查后重试。";
    case 500:
      return "后端服务发生内部错误（500），请查看后端日志。";
    case 502:
    case 503:
    case 504:
      return "后端服务暂时不可用，请稍后重试。";
    default:
      return status && status >= 500
        ? `后端服务发生异常（${status}），请查看后端日志。`
        : "请求失败，请稍后重试。";
  }
}

export function isBackendUnavailableError(error: unknown) {
  if (!axios.isAxiosError(error)) {
    return false;
  }

  // A client side abort or timeout is not a backend outage: the request never completed.
  if (isRequestCancelled(error) || isRequestTimeout(error)) {
    return false;
  }

  const status = error.response?.status;
  return (
    !error.response ||
    error.code === "ERR_NETWORK" ||
    status === 502 ||
    status === 503 ||
    status === 504
  );
}

/** True when the caller aborted the request (navigation, cancel button, superseded request). */
export function isRequestCancelled(error: unknown) {
  if (!axios.isAxiosError(error)) {
    return false;
  }

  return axios.isCancel(error) || error.code === "ERR_CANCELED";
}

/** True when the request hit the client side timeout. */
export function isRequestTimeout(error: unknown) {
  return axios.isAxiosError(error) && error.code === "ECONNABORTED";
}

export function getCancelledMessage() {
  return "操作已取消。";
}

export function getTimeoutMessage() {
  return "请求超时：后端可能在处理耗时较长，请稍后重试或改用后台任务。";
}

export interface RequestExtras {
  /** Abort signal so leaving a page or pressing cancel really stops the request. */
  signal?: AbortSignal;
  /** Per request override of the global 30s timeout. */
  timeoutMs?: number;
}

/** Builds axios config for the optional cancel/timeout extras. */
export function requestOptions(extras?: RequestExtras): { signal?: AbortSignal; timeout?: number } {
  const config: { signal?: AbortSignal; timeout?: number } = {};
  if (extras?.signal) {
    config.signal = extras.signal;
  }

  if (extras?.timeoutMs !== undefined) {
    config.timeout = extras.timeoutMs;
  }

  return config;
}

export function getBackendUnavailableMessage() {
  return "无法连接后端服务，请确认后端已启动后再重试。";
}

export function buildApiUrl(
  path: string,
  query?: Record<string, string | number | boolean | null | undefined>
) {
  const url = new URL(joinApiUrl(path), window.location.origin);

  if (query) {
    Object.entries(query).forEach(([key, value]) => {
      if (value === null || value === undefined || value === "") {
        return;
      }

      url.searchParams.set(key, String(value));
    });
  }

  return url.toString();
}

export function getApiErrorMessage(error: unknown, fallback = "请求失败，请稍后重试。") {
  if (isRequestCancelled(error)) {
    return getCancelledMessage();
  }

  if (isRequestTimeout(error)) {
    return getTimeoutMessage();
  }

  if (isBackendUnavailableError(error)) {
    return getBackendUnavailableMessage();
  }

  if (axios.isAxiosError(error)) {
    const status = error.response?.status;
    const responseData = error.response?.data as
      | { message?: string; title?: string; detail?: string; error?: string }
      | string
      | undefined;

    if (typeof responseData === "string" && responseData.trim().length > 0 && !isDefaultAxiosMessage(responseData)) {
      return responseData;
    }

    if (responseData && typeof responseData === "object") {
      const candidates = [responseData.message, responseData.title, responseData.detail, responseData.error];
      const responseMessage = candidates.find(
        (item): item is string => typeof item === "string" && item.trim().length > 0 && !isDefaultAxiosMessage(item)
      );

      if (responseMessage) {
        return responseMessage;
      }
    }

    if (typeof error.message === "string" && error.message.trim().length > 0 && !isDefaultAxiosMessage(error.message)) {
      return error.message;
    }

    return getStatusFallbackMessage(status) || fallback;
  }

  if (error instanceof Error && error.message.trim().length > 0) {
    return error.message;
  }

  return fallback;
}

function notifyBackendUnavailable(message: string) {
  if (isNoBackendPreviewMode) {
    return;
  }

  const now = Date.now();
  if (now - lastBackendUnavailableNotificationAt < backendUnavailableNotificationIntervalMs) {
    return;
  }

  lastBackendUnavailableNotificationAt = now;
  ElNotification({
    title: "后端连接异常",
    message,
    type: "error",
    duration: 5000
  });
}

apiClient.interceptors.request.use((config) => {
  const token = localStorage.getItem("live-recorder-token") ?? sessionStorage.getItem("live-recorder-token");
  if (token) {
    config.headers.Authorization = `Bearer ${token}`;
  }

  return config;
});

apiClient.interceptors.response.use(
  (response) => {
    markBackendAvailable();
    return response;
  },
  (error) => {
    // Cancelled / timed out requests must not be reported as a backend outage.
    if (isRequestCancelled(error) || isRequestTimeout(error)) {
      if (error.response) {
        markBackendAvailable();
      }

      return Promise.reject(error);
    }

    if (error.response?.status === 401) {
      markBackendAvailable();
      localStorage.removeItem("live-recorder-token");
      localStorage.removeItem("live-recorder-user");
      sessionStorage.removeItem("live-recorder-token");
      sessionStorage.removeItem("live-recorder-user");

      const currentPath = `${window.location.pathname}${window.location.search}`;
      const isAnonymousPage =
        window.location.pathname === "/login" || window.location.pathname.startsWith("/auth/");
      if (!isAnonymousPage) {
        const returnUrl = encodeURIComponent(currentPath);
        window.location.href = `/login?returnUrl=${returnUrl}`;
      }
    }

    if (isBackendUnavailableError(error)) {
      const message = getBackendUnavailableMessage();
      markBackendUnavailable(message);
      notifyBackendUnavailable(message);
    } else if (error.response) {
      markBackendAvailable();
    }

    return Promise.reject(error);
  }
);

export default apiClient;
