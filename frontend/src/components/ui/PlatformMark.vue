<script setup lang="ts">
import { computed } from "vue";

const props = withDefaults(defineProps<{
  name?: string | null;
  showLabel?: boolean;
}>(), {
  name: "",
  showLabel: true
});

const label = computed(() => props.name?.trim() || "未知平台");
const kind = computed(() => {
  const value = label.value.toLowerCase();
  if (value.includes("哔哩") || value.includes("bili")) return "bilibili";
  if (value.includes("抖音") || value.includes("douyin") || value.includes("tiktok")) return "douyin";
  if (value.includes("斗鱼") || value.includes("douyu")) return "douyu";
  return "generic";
});
</script>

<template>
  <span class="platform-mark" :class="`platform-mark--${kind}`" :title="label">
    <svg v-if="kind === 'bilibili'" viewBox="0 0 24 24" aria-hidden="true">
      <path d="m8 3 3 3M16 3l-3 3" />
      <rect x="3" y="6" width="18" height="14" rx="4" />
      <path d="M8.5 11.5v2.5M15.5 11.5v2.5M9 17c1.8 1.1 4.2 1.1 6 0" />
    </svg>
    <svg v-else-if="kind === 'douyin'" viewBox="0 0 24 24" aria-hidden="true">
      <path d="M14 4v10.2a4 4 0 1 1-3-3.86V7.1c2.25 1.9 4.35 2.9 7 2.9V7.1c-1.8-.1-3.15-1.05-4-3.1Z" />
    </svg>
    <svg v-else-if="kind === 'douyu'" viewBox="0 0 24 24" aria-hidden="true">
      <path d="M3 12c3.8-5.4 9.5-6.9 16-4.1l2-2v7.8l-2-1.6C14.1 17.6 7.8 17.8 3 12Z" />
      <circle cx="15.8" cy="9.5" r="1" />
    </svg>
    <svg v-else viewBox="0 0 24 24" aria-hidden="true">
      <circle cx="12" cy="12" r="8.5" />
      <path d="M3.5 12h17M12 3.5c2.4 2.4 3.6 5.2 3.6 8.5S14.4 18.1 12 20.5C9.6 18.1 8.4 15.3 8.4 12S9.6 5.9 12 3.5Z" />
    </svg>
    <span v-if="showLabel">{{ label }}</span>
    <span v-else class="sr-only">{{ label }}</span>
  </span>
</template>

<style scoped>
.platform-mark { display: inline-flex; align-items: center; gap: 5px; min-width: 0; color: var(--text-muted); font-size: inherit; line-height: 1.2; white-space: nowrap; }
.platform-mark svg { width: 17px; height: 17px; flex: 0 0 auto; padding: 2px; border-radius: 4px; fill: none; stroke: currentColor; stroke-width: 1.8; stroke-linecap: round; stroke-linejoin: round; }
.platform-mark--bilibili svg { color: #c93e6d; background: #ffedf3; }
.platform-mark--douyin svg { color: #141923; background: #edf0f5; }
.platform-mark--douyu svg { color: #b94c00; background: #fff0e4; }
.platform-mark--generic svg { color: var(--accent); background: var(--accent-soft); }
:global(html[data-theme="dark"]) .platform-mark--bilibili svg { color: #ff92b4; background: rgba(217, 72, 117, .20); }
:global(html[data-theme="dark"]) .platform-mark--douyin svg { color: #f7f9fc; background: rgba(236, 241, 248, .14); }
:global(html[data-theme="dark"]) .platform-mark--douyu svg { color: #ff9b57; background: rgba(218, 92, 8, .20); }
.sr-only { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0, 0, 0, 0); white-space: nowrap; }
</style>
