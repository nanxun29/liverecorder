import axios from "axios";
import { toast } from "sonner";
import { markBackendAvailable, markBackendUnavailable } from "@/lib/backend-status";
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
    case 401:
      return "登录状态已失效，请重新登录。";
    case 403:
      return "当前没有权限执行该操作。";
    case 404:
      return "请求的资源或服务暂不可用，请刷新后重试。";
    case 409:
      return "操作发生冲突，请刷新当前状态后重试。";
    case 502:
    case 503:
    case 504:
      return "后端服务暂时不可用，请稍后重试。";
    default:
      return status && status >= 500
        ? "服务处理异常，请稍后重试或查看系统日志。"
        : "";
  }
}

function isHtmlPayload(value: string) {
  const trimmed = value.trim().toLowerCase();
  return trimmed.startsWith("<!doctype") || trimmed.startsWith("<html") || /<\/(html|body|head)>/i.test(trimmed);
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
  return "请求超时，服务处理耗时较长，请稍后刷新查看状态。";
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
  return "无法连接后端服务，请确认服务已启动后再重试。";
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

const DEFAULT_FALLBACK_MESSAGE = "请求失败，请稍后重试。";

export function getApiErrorMessage(error: unknown, fallback = DEFAULT_FALLBACK_MESSAGE) {
  if (isRequestCancelled(error)) {
    return getCancelledMessage();
  }

  if (isRequestTimeout(error)) {
    return getTimeoutMessage();
  }

  if (isBackendUnavailableError(error)) {
    return getBackendUnavailableMessage();
  }

  const hasCustomFallback = fallback !== DEFAULT_FALLBACK_MESSAGE;

  if (axios.isAxiosError(error)) {
    const status = error.response?.status;
    const responseData = error.response?.data as
      | { message?: string; title?: string; detail?: string; error?: string }
      | string
      | undefined;

    if (
      typeof responseData === "string" &&
      responseData.trim().length > 0 &&
      !isDefaultAxiosMessage(responseData) &&
      !isHtmlPayload(responseData)
    ) {
      return responseData.trim();
    }

    if (responseData && typeof responseData === "object") {
      const candidates = [responseData.message, responseData.title, responseData.detail, responseData.error];
      const responseMessage = candidates.find(
        (item): item is string =>
          typeof item === "string" &&
          item.trim().length > 0 &&
          !isDefaultAxiosMessage(item) &&
          !isHtmlPayload(item)
      );

      if (responseMessage) {
        return responseMessage;
      }
    }

    if (typeof error.message === "string" && error.message.trim().length > 0 && !isDefaultAxiosMessage(error.message)) {
      return error.message;
    }

    if (hasCustomFallback && status && status >= 400 && status < 500) {
      return fallback;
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
  toast.error("后端连接异常", {
    description: message,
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
