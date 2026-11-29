import { computed, ref } from "vue";
import { defineStore } from "pinia";
import apiClient from "@/api/client";
import type { AuthenticatedUser, LoginResponse } from "@/types";

const USER_STORAGE_KEY = "live-recorder-user";
const TOKEN_STORAGE_KEY = "live-recorder-token";

function readStoredValue(key: string) {
  return localStorage.getItem(key) ?? sessionStorage.getItem(key);
}

function clearStoredSession() {
  [localStorage, sessionStorage].forEach((storage) => {
    storage.removeItem(TOKEN_STORAGE_KEY);
    storage.removeItem(USER_STORAGE_KEY);
  });
}

export const useAuthStore = defineStore("auth", () => {
  const token = ref(readStoredValue(TOKEN_STORAGE_KEY) ?? "");
  const user = ref<AuthenticatedUser | null>(
    (() => {
      const raw = readStoredValue(USER_STORAGE_KEY);
      return raw ? (JSON.parse(raw) as AuthenticatedUser) : null;
    })()
  );

  const isAuthenticated = computed(() => Boolean(token.value));

  function persistSession(session: LoginResponse, rememberMe: boolean) {
    token.value = session.token;
    user.value = session.user;
    clearStoredSession();
    const storage = rememberMe ? localStorage : sessionStorage;
    storage.setItem(TOKEN_STORAGE_KEY, session.token);
    storage.setItem(USER_STORAGE_KEY, JSON.stringify(session.user));
  }

  function clearSession() {
    token.value = "";
    user.value = null;
    clearStoredSession();
  }

  async function login(username: string, password: string, rememberMe: boolean) {
    const { data } = await apiClient.post<LoginResponse>("/auth/login", {
      username,
      password,
      rememberMe
    });

    persistSession(data, rememberMe);
    return data;
  }

  /** Stores a session minted by the SSO callback (token + expiry arrive in the url fragment). */
  async function completeOAuthLogin(accessToken: string, expiresAt: string, rememberMe: boolean) {
    // Persist first: the request interceptor reads the token from storage, so /auth/me needs it there.
    clearStoredSession();
    const storage = rememberMe ? localStorage : sessionStorage;
    storage.setItem(TOKEN_STORAGE_KEY, accessToken);
    token.value = accessToken;

    const profile = await fetchCurrentUser();
    const session: LoginResponse = {
      token: accessToken,
      expiresAt,
      user: profile
    };
    persistSession(session, rememberMe);
    return session;
  }

  /** Resolves the profile of the current token (also validates it on app start). */
  async function fetchCurrentUser(): Promise<AuthenticatedUser> {
    const { data } = await apiClient.get<AuthenticatedUser>("/auth/me");
    user.value = data;
    return data;
  }

  function restoreWhileOffline() {
    const storedToken = readStoredValue(TOKEN_STORAGE_KEY) ?? "";
    const rawUser = readStoredValue(USER_STORAGE_KEY);
    token.value = storedToken;
    if (!rawUser) {
      return;
    }

    try {
      user.value = JSON.parse(rawUser) as AuthenticatedUser;
    } catch {
      // Corrupted storage must not break app start.
      clearStoredSession();
      token.value = "";
      user.value = null;
    }
  }

  async function logout() {
    try {
      await apiClient.post("/auth/logout");
    } finally {
      clearSession();
    }
  }

  async function changePassword(currentPassword: string, newPassword: string) {
    await apiClient.post("/auth/change-password", {
      currentPassword,
      newPassword
    });
    clearSession();
  }

  return {
    token,
    user,
    isAuthenticated,
    login,
    logout,
    changePassword,
    completeOAuthLogin,
    fetchCurrentUser,
    restoreWhileOffline,
    clearSession
  };
});
