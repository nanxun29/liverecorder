<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { useRouter, useRoute } from "vue-router";
import { useAuthStore } from "@/stores/auth";
import { useBackendStatus } from "@/composables/useBackendStatus";
import { useViewport } from "@/composables/useViewport";
import { useUiPreferences } from "@/composables/useUiPreferences";
import {
  House,
  VideoCamera,
  Document,
  Tickets,
  RefreshRight,
  Setting,
  SwitchButton,
  Operation,
  Fold,
  Expand,
  Sunny,
  Moon,
  Monitor
} from "@element-plus/icons-vue";

const router = useRouter();
const route = useRoute();
const authStore = useAuthStore();
const { isMobile } = useViewport();
const { backendUnavailable, backendMessage } = useBackendStatus();
const { themeMode, density, resolvedTheme, sidebarCollapsed, cycleThemeMode, toggleSidebarCollapsed } =
  useUiPreferences();

const mobileNavVisible = ref(false);

const displayName = computed(() => authStore.user?.displayName ?? "管理员");

const navigationGroups = [
  {
    key: "monitor",
    title: "直播监控",
    items: [
      { index: "/live-rooms", label: "直播间", icon: House },
      { index: "/record-tasks", label: "录制任务", icon: VideoCamera },
      { index: "/recovery", label: "恢复中心", icon: RefreshRight }
    ]
  },
  {
    key: "review",
    title: "回顾分析",
    items: [
      { index: "/daily-reviews", label: "回顾日报", icon: Document },
      { index: "/logs", label: "系统日志", icon: Tickets }
    ]
  },
  {
    key: "system",
    title: "系统管理",
    items: [{ index: "/settings", label: "系统设置", icon: Setting }]
  }
];

const pageMeta = computed(() => {
  if (route.name === "live-rooms") {
    return {
      title: "直播监控控制台",
      subtitle: "统一管理直播间、自动开录、实时状态和异常处理。"
    };
  }

  if (route.name === "record-tasks") {
    return {
      title: "录制任务工作区",
      subtitle: "按会话观察录制进度、分片状态、转码后处理和删除操作。"
    };
  }

  if (route.name === "record-session-detail") {
    return {
      title: "会话事件时间轴",
      subtitle: "用整场视角查看分片、脚本、Webhook 与弹幕热度。"
    };
  }

  if (route.name === "record-task-detail") {
    return {
      title: "分片详情",
      subtitle: "查看单个分片的产物、状态、输出结果和原始日志。"
    };
  }

  if (route.name === "daily-reviews") {
    return {
      title: "回顾日报",
      subtitle: "按天回看录制规模、热点时刻、异常分布与重点会话。"
    };
  }

  if (route.name === "logs") {
    return {
      title: "系统日志",
      subtitle: "面向排障的原始事件流，支持快速缩小范围和定位异常。"
    };
  }

  if (route.name === "recovery") {
    return {
      title: "恢复中心",
      subtitle: "集中处理未自动拉起的直播间和等待恢复的 MP4 转码任务。"
    };
  }

  if (route.name === "settings") {
    return {
      title: "系统设置",
      subtitle: "录制、存储、通知、脚本和平台策略统一在这里收口。"
    };
  }

  return {
    title: "Live Recorder",
    subtitle: "专业直播录制运维控制台。"
  };
});

const currentThemeIcon = computed(() => {
  if (themeMode.value === "light") {
    return Sunny;
  }

  if (themeMode.value === "dark") {
    return Moon;
  }

  return Monitor;
});

const shouldShowGlobalBackendAlert = computed(() => backendUnavailable.value && route.name !== "record-tasks");

function isNavItemActive(index: string) {
  return route.path === index || route.path.startsWith(`${index}/`);
}

watch(
  () => route.fullPath,
  () => {
    mobileNavVisible.value = false;
  }
);

async function handleLogout() {
  mobileNavVisible.value = false;
  await authStore.logout();
  await router.push({ name: "login" });
}
</script>

<template>
  <el-container class="app-shell">
    <el-aside
      v-if="!isMobile"
      class="app-sidebar"
      :class="{ 'app-sidebar--collapsed': sidebarCollapsed }"
      :width="sidebarCollapsed ? '92px' : '276px'"
    >
      <div class="app-brand">
        <div class="app-brand__mark">LR</div>
        <div v-if="!sidebarCollapsed" class="app-brand__copy">
          <div class="app-brand__title">Live Recorder</div>
          <div class="app-brand__subtitle">冷静、稳定、可持续运维</div>
        </div>
      </div>

      <div class="app-sidebar__scroll">
        <section v-for="group in navigationGroups" :key="group.key" class="app-nav-group">
          <div v-if="!sidebarCollapsed" class="app-nav-group__title">{{ group.title }}</div>
          <div v-if="sidebarCollapsed" class="app-nav-icon-list">
            <el-tooltip
              v-for="item in group.items"
              :key="item.index"
              :content="item.label"
              placement="right"
              :show-after="120"
            >
              <button
                type="button"
                class="app-nav-icon-item"
                :class="{ 'is-active': isNavItemActive(item.index) }"
                @click="router.push(item.index)"
              >
                <el-icon><component :is="item.icon" /></el-icon>
              </button>
            </el-tooltip>
          </div>
          <el-menu v-else :default-active="route.path" router class="app-nav-menu">
            <el-menu-item v-for="item in group.items" :key="item.index" :index="item.index">
              <el-icon><component :is="item.icon" /></el-icon>
              <template #title>{{ item.label }}</template>
            </el-menu-item>
          </el-menu>
        </section>
      </div>

      <div class="app-sidebar__panel">
        <template v-if="!sidebarCollapsed">
          <div class="app-sidebar__workspace">
            <div class="app-sidebar__workspace-eyebrow">控制中心</div>
            <div class="app-sidebar__workspace-title">Live Recorder</div>
            <div class="app-sidebar__workspace-subtitle">专业直播录制运维控制台</div>
          </div>

          <div class="app-sidebar__selectors">
            <el-select v-model="themeMode" size="small">
              <el-option label="跟随系统" value="system" />
              <el-option label="浅色" value="light" />
              <el-option label="深色" value="dark" />
            </el-select>
            <el-select v-model="density" size="small">
              <el-option label="舒适密度" value="comfortable" />
              <el-option label="紧凑密度" value="compact" />
            </el-select>
          </div>

          <div class="app-sidebar__panel-row">
            <div class="app-sidebar__status">
              <span class="app-status-dot" :class="`app-status-dot--${resolvedTheme}`"></span>
              <span>{{ resolvedTheme === "dark" ? "深色控制台" : "浅色控制台" }}</span>
            </div>
            <el-button class="app-sidebar__utility" :icon="Fold" text @click="toggleSidebarCollapsed">收起导航</el-button>
          </div>

          <div class="app-sidebar__panel-row">
            <div class="app-account">
              <div class="app-account__label">当前账户</div>
              <div class="app-account__name">{{ displayName }}</div>
            </div>
            <el-button class="app-sidebar__logout" :icon="SwitchButton" text @click="handleLogout">退出登录</el-button>
          </div>
        </template>

        <template v-else>
          <el-button class="app-sidebar__icon-button" :icon="Expand" text @click="toggleSidebarCollapsed" />
          <el-button class="app-sidebar__icon-button" :icon="currentThemeIcon" text @click="cycleThemeMode" />
          <el-button class="app-sidebar__icon-button" :icon="SwitchButton" text @click="handleLogout" />
        </template>
      </div>

      <div class="app-sidebar__footer">
        <div class="app-sidebar__status">
          <span class="app-status-dot" :class="`app-status-dot--${resolvedTheme}`"></span>
          <span v-if="!sidebarCollapsed">{{ resolvedTheme === "dark" ? "深色控制台" : "浅色控制台" }}</span>
        </div>
        <div v-if="!sidebarCollapsed" class="app-account">
          <div class="app-account__label">当前账户</div>
          <div class="app-account__name">{{ displayName }}</div>
        </div>
        <el-button
          class="app-sidebar__logout"
          :icon="SwitchButton"
          text
          @click="handleLogout"
        >
          <span v-if="!sidebarCollapsed">退出登录</span>
        </el-button>
      </div>
    </el-aside>

    <el-drawer
      v-model="mobileNavVisible"
      class="app-mobile-drawer"
      direction="ltr"
      size="88vw"
      :with-header="false"
    >
      <div class="mobile-drawer">
        <div class="app-brand app-brand--drawer">
          <div class="app-brand__mark">LR</div>
          <div class="app-brand__copy">
            <div class="app-brand__title">Live Recorder</div>
            <div class="app-brand__subtitle">专业直播录制控制台</div>
          </div>
        </div>

        <div class="mobile-drawer__controls">
          <el-select v-model="themeMode" size="small">
            <el-option label="跟随系统" value="system" />
            <el-option label="浅色" value="light" />
            <el-option label="深色" value="dark" />
          </el-select>
          <el-select v-model="density" size="small">
            <el-option label="舒适密度" value="comfortable" />
            <el-option label="紧凑密度" value="compact" />
          </el-select>
        </div>

        <div class="app-sidebar__scroll">
          <section v-for="group in navigationGroups" :key="group.key" class="app-nav-group">
            <div class="app-nav-group__title">{{ group.title }}</div>
            <el-menu :default-active="route.path" router class="app-nav-menu app-nav-menu--mobile">
              <el-menu-item v-for="item in group.items" :key="item.index" :index="item.index">
                <el-icon><component :is="item.icon" /></el-icon>
                <template #title>{{ item.label }}</template>
              </el-menu-item>
            </el-menu>
          </section>
        </div>

        <div class="mobile-drawer__footer">
          <div class="app-account">
            <div class="app-account__label">当前账户</div>
            <div class="app-account__name">{{ displayName }}</div>
          </div>
          <el-button class="mobile-drawer__logout" :icon="SwitchButton" @click="handleLogout">退出登录</el-button>
        </div>
      </div>
    </el-drawer>

    <el-container class="app-shell__main">
      <el-header class="app-topbar">
        <div class="app-topbar__main">
          <div class="app-topbar__lead">
            <el-button
              v-if="isMobile"
              class="app-topbar__menu-button"
              :icon="Operation"
              @click="mobileNavVisible = true"
            />
            <el-button
              v-else
              class="app-topbar__collapse-button"
              :icon="sidebarCollapsed ? Expand : Fold"
              @click="toggleSidebarCollapsed"
            />
            <div class="app-topbar__copy">
              <div class="app-topbar__eyebrow">控制中心</div>
              <div class="app-topbar__title">Live Recorder</div>
              <div class="app-topbar__subtitle">专业直播录制运维控制台</div>
            </div>
          </div>

          <div class="app-topbar__controls desktop-only">
            <el-select v-model="themeMode" size="small" class="app-topbar__select">
              <el-option label="跟随系统" value="system" />
              <el-option label="浅色" value="light" />
              <el-option label="深色" value="dark" />
            </el-select>
            <el-select v-model="density" size="small" class="app-topbar__select">
              <el-option label="舒适密度" value="comfortable" />
              <el-option label="紧凑密度" value="compact" />
            </el-select>
            <div class="app-topbar__account">
              <span class="app-topbar__account-label">当前账户</span>
              <strong>{{ displayName }}</strong>
            </div>
            <el-button :icon="SwitchButton" @click="handleLogout">退出</el-button>
          </div>

          <div class="app-topbar__controls mobile-only">
            <el-button class="app-topbar__theme-button" :icon="currentThemeIcon" @click="cycleThemeMode" />
          </div>
        </div>
      </el-header>

      <el-main class="app-main">
        <el-alert
          v-if="shouldShowGlobalBackendAlert"
          class="backend-alert"
          type="error"
          :closable="false"
          show-icon
          title="后端服务暂时不可用"
          :description="backendMessage"
        />
        <router-view />
      </el-main>
    </el-container>
  </el-container>
</template>

<style scoped>
.app-shell {
  min-height: 100vh;
  background: transparent;
}

.app-sidebar {
  display: flex;
  flex-direction: column;
  gap: 18px;
  overflow-y: auto;
  padding: 20px 16px;
  border-right: 1px solid var(--border-subtle);
  background: linear-gradient(180deg, rgba(255, 255, 255, 0.4), rgba(255, 255, 255, 0.16));
  backdrop-filter: blur(18px);
}

:global(html[data-theme="dark"]) .app-sidebar {
  background: var(--bg-subtle);
  border-right-color: var(--border-base);
}

:global(html[data-theme="dark"]) .app-nav-menu :deep(.el-menu-item.is-active) {
  background: linear-gradient(180deg, rgba(91, 168, 255, 0.18), rgba(91, 168, 255, 0.1));
  box-shadow: inset 0 0 0 1px rgba(91, 168, 255, 0.2);
}

:global(html[data-theme="dark"]) .app-nav-icon-item.is-active {
  background: linear-gradient(180deg, rgba(91, 168, 255, 0.18), rgba(91, 168, 255, 0.1));
  box-shadow: inset 0 0 0 1px rgba(91, 168, 255, 0.2);
}

.app-sidebar--collapsed {
  padding-inline: 12px;
}

.app-brand {
  display: flex;
  align-items: center;
  gap: 14px;
  min-height: 56px;
}

.app-brand--drawer {
  margin-bottom: 10px;
}

.app-brand__mark {
  display: grid;
  place-items: center;
  width: 42px;
  height: 42px;
  border-radius: 12px;
  background: linear-gradient(180deg, var(--accent), var(--accent-strong));
  color: #f5fbff;
  font-size: 16px;
  font-weight: 800;
  letter-spacing: 0.04em;
  box-shadow: 0 10px 24px rgba(47, 111, 180, 0.22);
}

.app-brand__copy {
  min-width: 0;
}

.app-brand__title {
  color: var(--text-primary);
  font-size: 16px;
  font-weight: 750;
  letter-spacing: -0.03em;
}

.app-brand__subtitle {
  margin-top: 4px;
  color: var(--text-muted);
  font-size: 12px;
  line-height: 1.4;
}

.app-sidebar__scroll {
  display: flex;
  flex-direction: column;
  gap: 14px;
  min-height: 0;
}

.app-nav-group {
  display: grid;
  gap: 8px;
}

.app-nav-group__title {
  padding-inline: 10px;
  color: var(--text-muted);
  font-size: 11px;
  font-weight: 700;
  letter-spacing: 0.1em;
  text-transform: uppercase;
}

.app-nav-menu {
  border-right: none;
  background: transparent;
}

.app-nav-menu :deep(.el-menu-item) {
  height: 44px;
  margin-bottom: 4px;
  border-radius: 8px;
  color: var(--text-secondary);
}

.app-nav-menu :deep(.el-menu-item:hover) {
  background: var(--accent-soft);
  color: var(--text-primary);
}

.app-nav-menu :deep(.el-menu-item.is-active) {
  background: linear-gradient(180deg, rgba(47, 111, 180, 0.16), rgba(47, 111, 180, 0.08));
  color: var(--accent);
  box-shadow: inset 0 0 0 1px rgba(47, 111, 180, 0.18);
}

.app-nav-icon-list {
  display: grid;
  gap: 8px;
}

.app-nav-icon-item {
  display: grid;
  place-items: center;
  width: 100%;
  min-height: 44px;
  border: 0;
  border-radius: 8px;
  background: transparent;
  color: var(--text-secondary);
  cursor: pointer;
  transition: background-color 0.18s ease, color 0.18s ease, box-shadow 0.18s ease;
}

.app-nav-icon-item:hover {
  background: var(--accent-soft);
  color: var(--text-primary);
}

.app-nav-icon-item.is-active {
  background: linear-gradient(180deg, rgba(47, 111, 180, 0.16), rgba(47, 111, 180, 0.08));
  color: var(--accent);
  box-shadow: inset 0 0 0 1px rgba(47, 111, 180, 0.18);
}

.app-sidebar__panel {
  display: grid;
  gap: 12px;
  margin-top: 6px;
  padding: 14px;
  border-radius: 10px;
  border: 1px solid var(--border-subtle);
  background: var(--surface);
}

.app-sidebar__workspace-eyebrow {
  margin-bottom: 6px;
  color: var(--accent);
  font-size: 11px;
  font-weight: 700;
  letter-spacing: 0.12em;
  text-transform: uppercase;
}

.app-sidebar__workspace-title {
  color: var(--text-primary);
  font-size: 18px;
  font-weight: 760;
  letter-spacing: -0.04em;
  line-height: 1.1;
}

.app-sidebar__workspace-subtitle {
  margin-top: 8px;
  color: var(--text-secondary);
  font-size: 12px;
  line-height: 1.6;
}

.app-sidebar__selectors {
  display: grid;
  gap: 10px;
}

.app-sidebar__panel-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.app-sidebar__footer {
  display: grid;
  gap: 12px;
  margin-top: auto;
  padding: 14px;
  border-radius: 10px;
  border: 1px solid var(--border-subtle);
  background: var(--surface);
}

.app-sidebar__footer {
  display: none;
}

.app-sidebar--collapsed .app-sidebar__footer {
  padding-inline: 10px;
  justify-items: center;
}

.app-sidebar--collapsed .app-sidebar__panel {
  padding-inline: 10px;
  justify-items: center;
}

.app-sidebar__status {
  display: flex;
  align-items: center;
  gap: 8px;
  color: var(--text-secondary);
  font-size: 12px;
  font-weight: 600;
}

.app-status-dot {
  width: 8px;
  height: 8px;
  border-radius: 999px;
}

.app-status-dot--light {
  background: var(--accent);
}

.app-status-dot--dark {
  background: #9ad0ff;
}

.app-account__label {
  color: var(--text-muted);
  font-size: 11px;
  font-weight: 700;
  letter-spacing: 0.08em;
  text-transform: uppercase;
}

.app-account__name {
  margin-top: 6px;
  color: var(--text-primary);
  font-size: 14px;
  font-weight: 700;
  word-break: break-word;
}

.app-sidebar__logout {
  justify-content: flex-start;
}

.app-sidebar__utility {
  justify-content: flex-end;
}

.app-sidebar--collapsed .app-sidebar__logout {
  justify-content: center;
}

.app-sidebar__icon-button {
  justify-content: center;
}

.app-shell__main {
  min-width: 0;
}

.app-topbar {
  display: none;
  height: auto;
  padding: 18px var(--content-padding) 0;
}

.app-topbar__main {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 16px;
  min-height: var(--header-row-height);
  padding: 18px 20px;
  border-radius: 10px;
  border: 1px solid var(--border-subtle);
  background: rgba(255, 255, 255, 0.56);
  backdrop-filter: blur(16px);
  box-shadow: var(--shadow-soft);
}

:global(html[data-theme="dark"]) .app-topbar__main {
  background: rgba(15, 27, 41, 0.78);
}

.app-topbar__lead {
  display: flex;
  align-items: flex-start;
  gap: 14px;
  min-width: 0;
}

.app-topbar__copy {
  min-width: 0;
}

.app-topbar__eyebrow {
  margin-bottom: 8px;
  color: var(--accent);
  font-size: 11px;
  font-weight: 700;
  letter-spacing: 0.12em;
  text-transform: uppercase;
}

.app-topbar__title {
  color: var(--text-primary);
  font-size: clamp(20px, 2vw, 28px);
  font-weight: 760;
  letter-spacing: -0.04em;
  line-height: 1.05;
}

.app-topbar__subtitle {
  margin-top: 8px;
  max-width: 68ch;
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.65;
}

.app-topbar__controls {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  justify-content: flex-end;
}

.app-topbar__select {
  width: 122px;
}

.app-topbar__account {
  display: grid;
  gap: 3px;
  min-width: 96px;
  text-align: right;
  color: var(--text-primary);
  font-size: 13px;
}

.app-topbar__account-label {
  color: var(--text-muted);
  font-size: 11px;
  font-weight: 700;
  letter-spacing: 0.08em;
  text-transform: uppercase;
}

.app-topbar__collapse-button,
.app-topbar__menu-button,
.app-topbar__theme-button {
  width: 40px;
  min-width: 40px;
  padding: 0;
}

.app-main {
  padding: var(--content-padding);
  min-height: 0;
  overflow-x: hidden;
}

.backend-alert {
  margin-bottom: 18px;
}

.mobile-drawer {
  display: flex;
  min-height: 100%;
  flex-direction: column;
  gap: 18px;
  padding: 20px;
  background: var(--bg-subtle);
}

.mobile-drawer__controls {
  display: grid;
  gap: 10px;
}

.mobile-drawer__footer {
  display: grid;
  gap: 14px;
  margin-top: auto;
}

.mobile-drawer__logout {
  width: 100%;
}

:deep(.app-mobile-drawer .el-drawer__body) {
  padding: 0;
}

@media (max-width: 1023px) {
  .app-topbar {
    display: block;
  }

  .app-topbar {
    padding: 14px var(--content-padding-mobile) 0;
  }

  .app-main {
    padding: var(--content-padding-mobile);
  }
}

@media (max-width: 767px) {
  .app-topbar__main {
    padding: 14px 14px 16px;
  }

  .app-topbar__title {
    font-size: clamp(18px, 6vw, 24px);
  }

  .app-topbar__subtitle {
    margin-top: 6px;
    font-size: 12px;
  }
}
</style>
