import { computed, reactive } from "vue";

const backendStatusState = reactive({
  unavailable: false,
  message: "",
  lastChangedAt: ""
});

function setLastChangedNow() {
  backendStatusState.lastChangedAt = new Date().toLocaleTimeString();
}

export function markBackendUnavailable(message: string) {
  backendStatusState.unavailable = true;
  backendStatusState.message = message;
  setLastChangedNow();
}

export function markBackendAvailable() {
  if (!backendStatusState.unavailable && !backendStatusState.message) {
    return;
  }

  backendStatusState.unavailable = false;
  backendStatusState.message = "";
  setLastChangedNow();
}

export function useBackendStatus() {
  return {
    backendUnavailable: computed(() => backendStatusState.unavailable),
    backendMessage: computed(() => backendStatusState.message),
    backendLastChangedAt: computed(() => backendStatusState.lastChangedAt)
  };
}
