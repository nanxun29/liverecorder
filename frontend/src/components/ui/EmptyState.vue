<script setup lang="ts">
import { Box } from "@element-plus/icons-vue";

withDefaults(
  defineProps<{
    title?: string;
    description?: string;
    actionText?: string;
  }>(),
  {
    title: "暂无数据",
    description: "当前筛选条件下没有可展示内容",
    actionText: ""
  }
);

defineEmits<{
  (event: "action"): void;
}>();
</script>

<template>
  <div class="empty-state">
    <div class="empty-state__icon">
      <el-icon><Box /></el-icon>
    </div>
    <div class="empty-state__title">{{ title }}</div>
    <div class="empty-state__description">{{ description }}</div>
    <el-button v-if="actionText" type="primary" plain @click="$emit('action')">
      {{ actionText }}
    </el-button>
  </div>
</template>

<style scoped>
.empty-state {
  display: grid;
  justify-items: center;
  gap: 14px;
  padding: 42px 20px;
  text-align: center;
}

.empty-state__icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 64px;
  height: 64px;
  border-radius: 18px;
  background: rgba(37, 99, 235, 0.08);
  color: var(--accent);
  font-size: 28px;
}

.empty-state__title {
  color: var(--text-primary);
  font-size: 16px;
  font-weight: 700;
}

.empty-state__description {
  max-width: 36ch;
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.7;
}
</style>
