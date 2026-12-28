import { create } from "zustand";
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

function readStoredUser(): AuthenticatedUser | null {
  const raw = readStoredValue(USER_STORAGE_KEY);
  if (!raw) {
    return null;
  }

  try {
    return JSON.parse(raw) as AuthenticatedUser;
  } catch {
    return null;
  }
}

function persistSession(session: LoginResponse, rememberMe: boolean) {
  clearStoredSession();
  const storage = rememberMe ? localStorage : sessionStorage;
  storage.setItem(TOKEN_STORAGE_KEY, session.token);
  storage.setItem(USER_STORAGE_KEY, JSON.stringify(session.user));
}

interface AuthState {
  token: string;
  user: AuthenticatedUser | null;
  persistSession: (session: LoginResponse, rememberMe: boolean) => void;
  clearSession: () => void;
  login: (username: string, password: string, rememberMe: boolean) => Promise<LoginResponse>;
  completeOAuthLogin: (
    accessToken: string,
    expiresAt: string,
    rememberMe: boolean
  ) => Promise<LoginResponse>;
  fetchCurrentUser: () => Promise<AuthenticatedUser>;
  restoreWhileOffline: () => void;
  logout: () => Promise<void>;
  changePassword: (currentPassword: string, newPassword: string) => Promise<void>;
}

export const useAuthStore = create<AuthState>()((set, get) => ({
  token: readStoredValue(TOKEN_STORAGE_KEY) ?? "",
  user: readStoredUser(),

  persistSession: (session, rememberMe) => {
    persistSession(session, rememberMe);
    set({ token: session.token, user: session.user });
  },

  clearSession: () => {
    clearStoredSession();
    set({ token: "", user: null });
  },

  login: async (username, password, rememberMe) => {
    const { data } = await apiClient.post<LoginResponse>("/auth/login", {
      username,
      password,
      rememberMe
    });
    get().persistSession(data, rememberMe);
    return data;
  },

  /** Stores a session minted by the SSO callback (token + expiry arrive in the url fragment). */
  completeOAuthLogin: async (accessToken, expiresAt, rememberMe) => {
    // Persist first: the request interceptor reads the token from storage, so /auth/me needs it there.
    clearStoredSession();
    const storage = rememberMe ? localStorage : sessionStorage;
    storage.setItem(TOKEN_STORAGE_KEY, accessToken);
    set({ token: accessToken });

    const profile = await get().fetchCurrentUser();
    const session: LoginResponse = {
      token: accessToken,
      expiresAt,
      user: profile
    };
    persistSession(session, rememberMe);
    set({ token: session.token, user: session.user });
    return session;
  },

  fetchCurrentUser: async () => {
    const { data } = await apiClient.get<AuthenticatedUser>("/auth/me");
    set({ user: data });
    return data;
  },

  restoreWhileOffline: () => {
    const storedToken = readStoredValue(TOKEN_STORAGE_KEY) ?? "";
    const rawUser = readStoredValue(USER_STORAGE_KEY);
    set({ token: storedToken });
    if (!rawUser) {
      return;
    }

    try {
      set({ user: JSON.parse(rawUser) as AuthenticatedUser });
    } catch {
      // Corrupted storage must not break app start.
      clearStoredSession();
      set({ token: "", user: null });
    }
  },

  logout: async () => {
    try {
      await apiClient.post("/auth/logout");
    } finally {
      get().clearSession();
    }
  },

  changePassword: async (currentPassword, newPassword) => {
    await apiClient.post("/auth/change-password", {
      currentPassword,
      newPassword
    });
    get().clearSession();
  }
}));

export function useIsAuthenticated() {
  return useAuthStore((state) => Boolean(state.token));
}
