import { computed, onBeforeUnmount, onMounted, ref } from "vue";

const MOBILE_BREAKPOINT = 768;

export function useViewport() {
  const width = ref(typeof window === "undefined" ? 1280 : window.innerWidth);

  function syncViewport() {
    width.value = window.innerWidth;
  }

  onMounted(() => {
    syncViewport();
    window.addEventListener("resize", syncViewport, { passive: true });
  });

  onBeforeUnmount(() => {
    window.removeEventListener("resize", syncViewport);
  });

  const isMobile = computed(() => width.value <= MOBILE_BREAKPOINT);

  return {
    width,
    isMobile
  };
}
