<script setup lang="ts">
import type { Component } from "vue";

withDefaults(
  defineProps<{
    label: string;
    value: string | number;
    description?: string;
    icon?: Component | null;
  }>(),
  {
    description: "",
    icon: null
  }
);
</script>

<template>
  <article class="metric-card">
    <div class="metric-card__header">
      <span class="metric-card__label">{{ label }}</span>
      <span v-if="icon" class="metric-card__icon">
        <el-icon><component :is="icon" /></el-icon>
      </span>
    </div>
    <div class="metric-card__value">{{ value }}</div>
    <div v-if="description" class="metric-card__description">{{ description }}</div>
  </article>
</template>

<style scoped>
.metric-card {
  display: grid;
  gap: 12px;
  min-height: 164px;
  padding: 20px;
  border-radius: 16px;
  border: 1px solid var(--border-subtle);
  background:
    linear-gradient(180deg, rgba(255, 255, 255, 0.98), rgba(248, 250, 252, 0.98)),
    var(--surface);
  box-shadow: var(--shadow-soft);
}

.metric-card__header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.metric-card__label {
  color: var(--text-muted);
  font-size: 12px;
  font-weight: 700;
  letter-spacing: 0.08em;
  text-transform: uppercase;
}

.metric-card__icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 38px;
  height: 38px;
  border-radius: 12px;
  background: rgba(37, 99, 235, 0.1);
  color: var(--accent);
  font-size: 18px;
}

.metric-card__value {
  color: var(--text-primary);
  font-size: clamp(28px, 2vw, 40px);
  font-weight: 760;
  letter-spacing: -0.06em;
  line-height: 1;
}

.metric-card__description {
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.7;
}
</style>
