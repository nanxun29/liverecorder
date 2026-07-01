<script setup lang="ts">
import type { Component } from "vue";

withDefaults(
  defineProps<{
    label: string;
    value: string | number;
    description?: string;
    icon?: Component | null;
  }>(),
  { description: "", icon: null }
);
</script>

<template>
  <article class="stat-card">
    <div class="stat-card__top" style="display:flex;align-items:center;justify-content:space-between">
      <span class="stat-card__label">{{ label }}</span>
      <span v-if="icon" class="stat-card__ic">
        <el-icon :size="18"><component :is="icon" /></el-icon>
      </span>
    </div>
    <div class="stat-card__value">{{ value }}</div>
    <div v-if="description" class="stat-card__hint">{{ description }}</div>
  </article>
</template>

<style scoped>
.stat-card__top { display: flex; align-items: center; justify-content: space-between; }
.stat-card__ic {
  width: 36px; height: 36px; border-radius: 8px; display: grid; place-items: center;
  background: var(--accent-soft); color: var(--accent);
}
</style>
