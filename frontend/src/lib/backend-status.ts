import { create } from "zustand";

interface BackendStatusState {
  unavailable: boolean;
  message: string;
  lastChangedAt: string;
  markUnavailable: (message: string) => void;
  markAvailable: () => void;
}

function nowLabel() {
  return new Date().toLocaleTimeString();
}

export const useBackendStatusStore = create<BackendStatusState>()((set, get) => ({
  unavailable: false,
  message: "",
  lastChangedAt: "",
  markUnavailable: (message) =>
    set({ unavailable: true, message, lastChangedAt: nowLabel() }),
  markAvailable: () => {
    const state = get();
    if (!state.unavailable && !state.message) {
      return;
    }

    set({ unavailable: false, message: "", lastChangedAt: nowLabel() });
  }
}));

export function markBackendUnavailable(message: string) {
  useBackendStatusStore.getState().markUnavailable(message);
}

export function markBackendAvailable() {
  useBackendStatusStore.getState().markAvailable();
}

export function useBackendStatus() {
  return useBackendStatusStore();
}
