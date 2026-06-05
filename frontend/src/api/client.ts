import axios from "axios";
import { ElNotification } from "element-plus";
import { markBackendAvailable, markBackendUnavailable } from "@/composables/useBackendStatus";
import { isNoBackendPreviewMode } from "@/utils/devPreview";

export const apiBaseUrl = import.meta.env.VITE_API_BASE_URL ?? "/api";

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

  const status = error.response?.status;
  return (
    !error.response ||
    error.code === "ERR_NETWORK" ||
    error.code === "ECONNABORTED" ||
    status === 502 ||
    status === 503 ||
    status === 504
  );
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
  console.log("[API DEBUG]", config.method?.toUpperCase(), config.baseURL || "", config.url || "", "→", (config.baseURL || "") + (config.url || ""));
  const token = localStorage.getItem("live-recorder-token");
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
    if (error.response?.status === 401) {
      markBackendAvailable();
      localStorage.removeItem("live-recorder-token");
      localStorage.removeItem("live-recorder-user");

      if (window.location.pathname !== "/login") {
        window.location.href = "/login";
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
