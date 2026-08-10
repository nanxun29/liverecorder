import { computed, onBeforeUnmount, onMounted, ref } from "vue";

// CSS mobile rules use `max-width: 768px`, so 768px must follow the same
// rendering branch instead of receiving the desktop/table markup.
const MOBILE_BREAKPOINT = 769;
const TABLET_BREAKPOINT = 1024;
const DESKTOP_BREAKPOINT = 1280;

export function useViewport() {
  const width = ref(typeof window === "undefined" ? DESKTOP_BREAKPOINT : window.innerWidth);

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

  const isMobile = computed(() => width.value < MOBILE_BREAKPOINT);
  const isTablet = computed(() => width.value >= MOBILE_BREAKPOINT && width.value < TABLET_BREAKPOINT);
  const isDesktop = computed(() => width.value >= TABLET_BREAKPOINT);
  const isWideDesktop = computed(() => width.value >= DESKTOP_BREAKPOINT);

  return {
    width,
    isMobile,
    isTablet,
    isDesktop,
    isWideDesktop
  };
}
