<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { useRoute, useRouter } from "vue-router";
import { useAuthStore } from "@/stores/auth";
import { useBackendStatus } from "@/composables/useBackendStatus";
import { useUiPreferences } from "@/composables/useUiPreferences";
import { useViewport } from "@/composables/useViewport";
import {
  ArrowDown,
  Bell,
  DataAnalysis,
  Document,
  Fold,
  House,
  Operation,
  QuestionFilled,
  RefreshRight,
  Search,
  Setting,
  SwitchButton,
  Tickets,
  VideoCamera
} from "@element-plus/icons-vue";

const router = useRouter();
const route = useRoute();
const authStore = useAuthStore();
const { isMobile } = useViewport();
const { backendUnavailable, backendMessage, backendLastChangedAt } = useBackendStatus();
const { sidebarCollapsed, toggleSidebarCollapsed } = useUiPreferences();

const mobileNavVisible = ref(false);
const globalSearch = ref("");

const navigationGroups = [
  {
    key: "monitor",
    title: "直播监控",
    items: [
      { index: "/", label: "仪表盘", icon: DataAnalysis },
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

const userDisplayName = computed(() => authStore.user?.displayName || authStore.user?.username || "管理员");
const userName = computed(() => authStore.user?.username || "--");
const userId = computed(() => authStore.user?.userId || "--");
const userExpiresAt = computed(() => authStore.user?.expiresAt || "--");
const userAvatarText = computed(() => userDisplayName.value.trim().slice(0, 1).toUpperCase() || "录");
const unreadNotificationCount = computed<number | null>(() => null);
const hasUnreadNotifications = computed(
  () => typeof unreadNotificationCount.value === "number" && unreadNotificationCount.value > 0
);
const backendStatusTitle = computed(() => (backendUnavailable.value ? "后端连接异常" : "系统状态正常"));
const backendStatusDescription = computed(() =>
  backendUnavailable.value ? backendMessage.value : "暂无集群数据"
);
const backendStatusTone = computed(() => (backendUnavailable.value ? "is-danger" : "is-healthy"));
const pageEyebrow = computed(() => {
  switch (route.name) {
    case "dashboard":
      return "系统概览";
    case "live-rooms":
      return "直播间监控";
    case "record-tasks":
      return "录制工作台";
    case "recovery":
      return "异常恢复";
    case "daily-reviews":
      return "回顾分析";
    case "logs":
      return "系统日志";
    case "settings":
      return "系统设置";
    default:
      return "控制台";
  }
});

function isNavItemActive(index: string) {
  return route.path === index || route.path.startsWith(`${index}/`);
}

function navigate(index: string) {
  void router.push(index);
}

function navigateToSettingsHash(hash: "#profile" | "#security" | "#preferences") {
  mobileNavVisible.value = false;

  if (route.name === "settings" && route.hash === hash) {
    document.querySelector(hash)?.scrollIntoView({ behavior: "smooth", block: "start" });
    return;
  }

  void router.push({ name: "settings", hash });
}

function handleUserCommand(command: string) {
  if (command === "profile") {
    navigateToSettingsHash("#profile");
    return;
  }

  if (command === "security") {
    navigateToSettingsHash("#security");
    return;
  }

  if (command === "preferences") {
    navigateToSettingsHash("#preferences");
  }
}

function openHelpCenter() {
  void router.push({ name: "settings" });
}

function openNotifications() {
  void router.push({ name: "logs" });
}

async function handleLogout() {
  mobileNavVisible.value = false;
  await authStore.logout();
  await router.push({ name: "login" });
}

watch(
  () => route.fullPath,
  () => {
    mobileNavVisible.value = false;
  }
);
</script>

<template>
  <el-container class="app-shell">
    <el-aside
      v-if="!isMobile"
      class="app-sidebar"
      :class="{ 'app-sidebar--collapsed': sidebarCollapsed }"
      :width="sidebarCollapsed ? '96px' : '280px'"
    >
      <div class="app-brand">
        <div class="app-brand__mark">录</div>
        <div v-if="!sidebarCollapsed" class="app-brand__copy">
          <div class="app-brand__title">Live Recorder</div>
          <div class="app-brand__subtitle">直播监控录制平台</div>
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
                @click="navigate(item.index)"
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

      <div class="sidebar-status-card" :class="backendStatusTone">
        <div class="sidebar-status-card__eyebrow">系统状态</div>
        <div v-if="!sidebarCollapsed" class="sidebar-status-card__title">{{ backendStatusTitle }}</div>
        <div v-if="!sidebarCollapsed" class="sidebar-status-card__description">{{ backendStatusDescription }}</div>
        <div v-if="!sidebarCollapsed && backendLastChangedAt" class="sidebar-status-card__meta">
          最近更新 {{ backendLastChangedAt }}
        </div>
        <div v-else class="sidebar-status-card__dot"></div>
      </div>

      <div class="app-sidebar__footer">
        <div v-if="!sidebarCollapsed" class="app-sidebar__footer-copy">
          <div class="app-sidebar__footer-title">{{ userDisplayName }}</div>
          <div class="app-sidebar__footer-subtitle">当前在线</div>
        </div>
        <el-button class="app-sidebar__collapse" text @click="toggleSidebarCollapsed">
          {{ sidebarCollapsed ? "展开导航" : "收起导航" }}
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
          <div class="app-brand__mark">录</div>
          <div class="app-brand__copy">
            <div class="app-brand__title">Live Recorder</div>
            <div class="app-brand__subtitle">直播监控录制平台</div>
          </div>
        </div>

        <div class="mobile-drawer__status" :class="backendStatusTone">
          <div class="sidebar-status-card__eyebrow">系统状态</div>
          <div class="sidebar-status-card__title">{{ backendStatusTitle }}</div>
          <div class="sidebar-status-card__description">{{ backendStatusDescription }}</div>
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
          <div class="mobile-user-card">
            <div class="mobile-user-card__avatar">{{ userAvatarText }}</div>
            <div>
              <div class="mobile-user-card__name">{{ userDisplayName }}</div>
              <div class="mobile-user-card__meta">{{ userName }}</div>
            </div>
          </div>
          <el-button @click="navigateToSettingsHash('#profile')">个人中心</el-button>
          <el-button type="danger" plain @click="handleLogout">退出登录</el-button>
        </div>
      </div>
    </el-drawer>

    <el-container class="app-shell__main">
      <el-header class="app-topbar">
        <div class="app-topbar__main">
          <div class="app-topbar__lead">
            <el-button
              class="app-topbar__menu-button"
              :icon="isMobile ? Operation : Fold"
              @click="isMobile ? (mobileNavVisible = true) : toggleSidebarCollapsed()"
            />

            <div class="app-topbar__context desktop-only">
              <div class="app-topbar__eyebrow">{{ pageEyebrow }}</div>
              <div class="app-topbar__context-title">抖音直播间监控录制平台</div>
            </div>

            <label class="app-search">
              <el-icon class="app-search__icon"><Search /></el-icon>
              <input
                v-model="globalSearch"
                class="app-search__input"
                type="text"
                placeholder="搜索直播间、主播昵称、Room ID、录制文件..."
              />
            </label>
          </div>

          <div class="app-topbar__actions">
            <el-tooltip content="帮助与配置" placement="bottom">
              <el-button class="app-topbar__action" circle @click="openHelpCenter">
                <el-icon><QuestionFilled /></el-icon>
              </el-button>
            </el-tooltip>

            <el-tooltip content="系统日志" placement="bottom">
              <el-badge :value="unreadNotificationCount ?? undefined" :hidden="!hasUnreadNotifications" is-dot>
                <el-button class="app-topbar__action" circle @click="openNotifications">
                  <el-icon><Bell /></el-icon>
                </el-button>
              </el-badge>
            </el-tooltip>

            <el-dropdown trigger="click" @command="handleUserCommand">
              <button type="button" class="user-trigger">
                <div class="user-trigger__avatar">{{ userAvatarText }}</div>
                <div class="user-trigger__copy desktop-only">
                  <div class="user-trigger__name">{{ userDisplayName }}</div>
                  <div class="user-trigger__meta">在线</div>
                </div>
                <el-icon class="desktop-only"><ArrowDown /></el-icon>
              </button>

              <template #dropdown>
                <el-dropdown-menu class="user-menu">
                  <div class="user-menu__profile">
                    <div class="user-menu__avatar">{{ userAvatarText }}</div>
                    <div class="user-menu__copy">
                      <div class="user-menu__name">{{ userDisplayName }}</div>
                      <div class="user-menu__sub">{{ userName }}</div>
                    </div>
                  </div>

                  <div class="user-menu__details">
                    <div><span>邮箱</span><strong>--</strong></div>
                    <div><span>角色</span><strong>--</strong></div>
                    <div><span>空间</span><strong>--</strong></div>
                    <div><span>ID</span><strong>{{ userId }}</strong></div>
                    <div><span>到期</span><strong>{{ userExpiresAt }}</strong></div>
                  </div>

                  <el-dropdown-item command="profile">个人资料</el-dropdown-item>
                  <el-dropdown-item command="security">账号安全</el-dropdown-item>
                  <el-dropdown-item command="preferences">偏好设置</el-dropdown-item>
                  <el-dropdown-item divided @click="handleLogout">退出登录</el-dropdown-item>
                </el-dropdown-menu>
              </template>
            </el-dropdown>
          </div>
        </div>
      </el-header>

      <el-main class="app-main">
        <el-alert
          v-if="backendUnavailable && route.name !== 'record-tasks'"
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
  gap: 20px;
  padding: 24px 16px 18px;
  border-right: 1px solid var(--border-subtle);
  background:
    linear-gradient(180deg, rgba(255, 255, 255, 0.94), rgba(248, 250, 252, 0.94)),
    var(--surface);
}

.app-sidebar--collapsed {
  padding-inline: 12px;
}

.app-brand {
  display: flex;
  align-items: center;
  gap: 14px;
  min-height: 56px;
  padding-inline: 4px;
}

.app-brand__mark {
  display: grid;
  place-items: center;
  width: 44px;
  height: 44px;
  flex-shrink: 0;
  border-radius: 14px;
  background: linear-gradient(180deg, #2563eb 0%, #1d4ed8 100%);
  color: #ffffff;
  font-size: 18px;
  font-weight: 800;
  box-shadow: 0 16px 34px rgba(37, 99, 235, 0.24);
}

.app-brand__title {
  color: var(--text-primary);
  font-size: 17px;
  font-weight: 760;
  letter-spacing: -0.03em;
}

.app-brand__subtitle {
  margin-top: 4px;
  color: var(--text-muted);
  font-size: 12px;
}

.app-sidebar__scroll {
  display: flex;
  min-height: 0;
  flex: 1;
  flex-direction: column;
  gap: 18px;
  overflow: auto;
  padding-right: 4px;
}

.app-nav-group {
  display: grid;
  gap: 8px;
}

.app-nav-group__title {
  padding-inline: 12px;
  color: var(--text-muted);
  font-size: 11px;
  font-weight: 700;
  letter-spacing: 0.12em;
  text-transform: uppercase;
}

.app-nav-menu {
  border-right: none;
  background: transparent;
}

.app-nav-menu :deep(.el-menu-item) {
  height: 46px;
  margin-bottom: 6px;
  border-radius: 12px;
  color: var(--text-secondary);
  font-weight: 600;
}

.app-nav-menu :deep(.el-menu-item:hover) {
  background: rgba(37, 99, 235, 0.08);
  color: var(--text-primary);
}

.app-nav-menu :deep(.el-menu-item.is-active) {
  background: rgba(37, 99, 235, 0.1);
  color: var(--accent);
  box-shadow: inset 0 0 0 1px rgba(37, 99, 235, 0.14);
}

.app-nav-icon-list {
  display: grid;
  gap: 8px;
}

.app-nav-icon-item {
  display: grid;
  place-items: center;
  min-height: 46px;
  border: 0;
  border-radius: 12px;
  background: transparent;
  color: var(--text-secondary);
  cursor: pointer;
  transition:
    background-color 0.18s ease,
    color 0.18s ease,
    box-shadow 0.18s ease;
}

.app-nav-icon-item:hover {
  background: rgba(37, 99, 235, 0.08);
  color: var(--text-primary);
}

.app-nav-icon-item.is-active {
  background: rgba(37, 99, 235, 0.1);
  color: var(--accent);
  box-shadow: inset 0 0 0 1px rgba(37, 99, 235, 0.14);
}

.sidebar-status-card {
  display: grid;
  gap: 8px;
  margin-top: auto;
  padding: 16px;
  border-radius: 16px;
  border: 1px solid var(--border-subtle);
  background:
    linear-gradient(180deg, rgba(255, 255, 255, 0.98), rgba(248, 250, 252, 0.98)),
    var(--surface);
  box-shadow: var(--shadow-soft);
}

.sidebar-status-card__eyebrow {
  color: var(--text-muted);
  font-size: 11px;
  font-weight: 700;
  letter-spacing: 0.1em;
  text-transform: uppercase;
}

.sidebar-status-card__title {
  color: var(--text-primary);
  font-size: 15px;
  font-weight: 700;
}

.sidebar-status-card__description {
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.7;
}

.sidebar-status-card__meta {
  color: var(--text-muted);
  font-size: 12px;
}

.sidebar-status-card__dot {
  width: 10px;
  height: 10px;
  margin-inline: auto;
  border-radius: 999px;
}

.sidebar-status-card.is-healthy {
  border-color: rgba(22, 163, 74, 0.16);
  background:
    linear-gradient(180deg, rgba(240, 253, 244, 0.98), rgba(248, 250, 252, 0.98)),
    var(--surface);
}

.sidebar-status-card.is-healthy .sidebar-status-card__dot {
  background: #16a34a;
}

.sidebar-status-card.is-danger {
  border-color: rgba(220, 38, 38, 0.16);
  background:
    linear-gradient(180deg, rgba(254, 242, 242, 0.98), rgba(248, 250, 252, 0.98)),
    var(--surface);
}

.sidebar-status-card.is-danger .sidebar-status-card__dot {
  background: #dc2626;
}

.app-sidebar__footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 6px 4px 0;
}

.app-sidebar__footer-title {
  color: var(--text-primary);
  font-size: 14px;
  font-weight: 700;
}

.app-sidebar__footer-subtitle {
  margin-top: 4px;
  color: var(--text-muted);
  font-size: 12px;
}

.app-sidebar__collapse {
  color: var(--text-secondary);
}

.app-shell__main {
  min-width: 0;
}

.app-topbar {
  height: 64px;
  padding: 16px 24px 0;
}

.app-topbar__main {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 18px;
  width: min(100%, var(--page-max-width));
  height: 64px;
  margin: 0 auto;
  padding: 0 16px 0 14px;
  border-radius: 18px;
  border: 1px solid var(--border-subtle);
  background: rgba(255, 255, 255, 0.9);
  box-shadow: var(--shadow-soft);
  backdrop-filter: blur(18px);
}

.app-topbar__lead {
  display: flex;
  align-items: center;
  gap: 14px;
  min-width: 0;
  flex: 1;
}

.app-topbar__menu-button {
  width: 38px;
  min-width: 38px;
  padding: 0;
}

.app-topbar__context {
  min-width: 112px;
}

.app-topbar__eyebrow {
  color: var(--accent);
  font-size: 11px;
  font-weight: 700;
  letter-spacing: 0.12em;
  text-transform: uppercase;
}

.app-topbar__context-title {
  margin-top: 4px;
  color: var(--text-primary);
  font-size: 14px;
  font-weight: 700;
}

.app-search {
  display: flex;
  align-items: center;
  gap: 12px;
  min-width: 0;
  flex: 1;
  height: 42px;
  padding: 0 14px;
  border: 1px solid var(--border-subtle);
  border-radius: 14px;
  background: #f8fafc;
}

.app-search__icon {
  color: var(--text-muted);
  font-size: 16px;
}

.app-search__input {
  width: 100%;
  border: 0;
  background: transparent;
  color: var(--text-primary);
  outline: none;
}

.app-search__input::placeholder {
  color: var(--text-muted);
}

.app-topbar__actions {
  display: flex;
  align-items: center;
  gap: 10px;
}

.app-topbar__action {
  color: var(--text-secondary);
}

.user-trigger {
  display: inline-flex;
  align-items: center;
  gap: 12px;
  min-height: 42px;
  padding: 4px 10px 4px 4px;
  border: 1px solid var(--border-subtle);
  border-radius: 999px;
  background: #ffffff;
  color: inherit;
  cursor: pointer;
}

.user-trigger__avatar,
.user-menu__avatar,
.mobile-user-card__avatar {
  display: grid;
  place-items: center;
  width: 36px;
  height: 36px;
  flex-shrink: 0;
  border-radius: 999px;
  background: linear-gradient(180deg, #2563eb 0%, #4338ca 100%);
  color: #ffffff;
  font-size: 14px;
  font-weight: 800;
}

.user-trigger__copy {
  text-align: left;
}

.user-trigger__name,
.user-menu__name,
.mobile-user-card__name {
  color: var(--text-primary);
  font-size: 14px;
  font-weight: 700;
}

.user-trigger__meta,
.user-menu__sub,
.mobile-user-card__meta {
  margin-top: 2px;
  color: var(--text-muted);
  font-size: 12px;
}

:deep(.user-menu) {
  min-width: 280px;
  padding: 8px;
}

.user-menu__profile {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 10px 10px 14px;
}

.user-menu__details {
  display: grid;
  gap: 8px;
  padding: 0 10px 12px;
  border-bottom: 1px solid var(--border-subtle);
}

.user-menu__details div {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  color: var(--text-secondary);
  font-size: 12px;
}

.user-menu__details span {
  color: var(--text-muted);
}

.app-main {
  padding: 24px;
  overflow-x: hidden;
}

.backend-alert {
  width: min(100%, var(--page-max-width));
  margin: 0 auto 18px;
}

.mobile-drawer {
  display: flex;
  min-height: 100%;
  flex-direction: column;
  gap: 18px;
  padding: 22px 20px;
  background: var(--bg-base);
}

.mobile-drawer__status {
  padding: 16px;
  border-radius: 16px;
  border: 1px solid var(--border-subtle);
}

.mobile-drawer__footer {
  display: grid;
  gap: 12px;
  margin-top: auto;
}

.mobile-user-card {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 16px;
  border-radius: 16px;
  border: 1px solid var(--border-subtle);
  background: #ffffff;
}

:deep(.app-mobile-drawer .el-drawer__body) {
  padding: 0;
}

@media (max-width: 1023px) {
  .app-topbar {
    padding: 14px 16px 0;
  }

  .app-topbar__main {
    width: 100%;
  }

  .app-topbar__lead {
    gap: 10px;
  }

  .app-main {
    padding: 16px;
  }
}

@media (max-width: 767px) {
  .app-topbar__main {
    gap: 12px;
    padding-right: 10px;
    padding-left: 10px;
  }

  .app-search {
    min-width: 0;
  }

  .user-trigger {
    padding-right: 4px;
  }
}
</style>
