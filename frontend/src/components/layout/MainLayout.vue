<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { useRoute, useRouter } from "vue-router";
import { useAuthStore } from "@/stores/auth";
import { useBackendStatus } from "@/composables/useBackendStatus";
import { useUiPreferences } from "@/composables/useUiPreferences";
import { useViewport } from "@/composables/useViewport";
import {
  Bell,
  Collection,
  DataAnalysis,
  Document,
  FolderOpened,
  Fold,
  House,
  Menu,
  Moon,
  RefreshRight,
  Setting,
  Sunny,
  Tickets,
  Upload,
  VideoCamera
} from "@element-plus/icons-vue";

const router = useRouter();
const route = useRoute();
const authStore = useAuthStore();
const { isMobile } = useViewport();
const { backendUnavailable, backendMessage, backendLastChangedAt } = useBackendStatus();
const { sidebarCollapsed, toggleSidebarCollapsed } = useUiPreferences();

const mobileNavVisible = ref(false);

const navigationGroups = [
  {
    key: "overview",
    title: "总览",
    items: [
      { index: "/", label: "仪表盘", icon: DataAnalysis },
    ]
  },
  {
    key: "monitor",
    title: "监控录制",
    items: [
      { index: "/live-rooms", label: "直播间", icon: House },
      { index: "/record-tasks", label: "录制任务", icon: VideoCamera },
      { index: "/recovery", label: "恢复中心", icon: RefreshRight }
    ]
  },
  {
    key: "media",
    title: "媒资归档",
    items: [
      { index: "/transcode-tasks", label: "转码任务", icon: Collection },
      { index: "/upload-tasks", label: "上传任务", icon: Upload },
      { index: "/media-browser", label: "文件库", icon: FolderOpened }
    ]
  },
  {
    key: "analysis",
    title: "分析",
    items: [
      { index: "/daily-reviews", label: "回顾日报", icon: Document },
      { index: "/logs", label: "系统日志", icon: Tickets }
    ]
  },
  {
    key: "system",
    title: "系统",
    items: [
      { index: "/settings", label: "系统设置", icon: Setting }
    ]
  }
];

const userDisplayName = computed(() => authStore.user?.displayName || authStore.user?.username || "管理员");
const userAvatarText = computed(() => userDisplayName.value.trim().slice(0, 1).toUpperCase() || "录");

const isDark = ref(false);
try { isDark.value = localStorage.getItem("lr-theme") === "dark"; } catch { /* noop */ }
function toggleTheme() {
  isDark.value = !isDark.value;
  document.documentElement.dataset.theme = isDark.value ? "dark" : "light";
  try { localStorage.setItem("lr-theme", isDark.value ? "dark" : "light"); } catch { /* noop */ }
}

function isNavItemActive(index: string) {
  return route.path === index || route.path.startsWith(`${index}/`);
}
function navigate(index: string) { void router.push(index); }

const pageBreadcrumb = computed(() => {
  const m: Record<string, string> = {
    dashboard: "总览 / 仪表盘",
    "live-rooms": "监控录制 / 直播间",
    "record-tasks": "监控录制 / 录制任务",
    "transcode-tasks": "媒资归档 / 转码任务",
    "upload-tasks": "媒资归档 / 上传任务",
    "media-browser": "媒资归档 / 文件库",
    "record-task-detail": "监控录制 / 录制任务 / 分片详情",
    "record-session-detail": "监控录制 / 录制任务 / 会话详情",
    "daily-reviews": "分析 / 回顾日报",
    logs: "分析 / 系统日志",
    recovery: "监控录制 / 恢复中心",
    settings: "系统 / 系统设置"
  };
  return m[String(route.name)] || "控制台";
});

async function handleLogout() {
  mobileNavVisible.value = false;
  await authStore.logout();
  await router.push({ name: "login" });
}

function openMobileNav() { mobileNavVisible.value = true; }
function closeMobileNav() { mobileNavVisible.value = false; }

watch(() => route.fullPath, () => { mobileNavVisible.value = false; });

// sync dark class on mount
watch(isDark, (v) => { document.documentElement.dataset.theme = v ? "dark" : "light"; }, { immediate: true });
</script>

<template>
  <div class="app-shell">
    <!-- mobile scrim -->
    <div
      class="scrim"
      :class="{ open: mobileNavVisible }"
      @click="closeMobileNav"
    />

    <!-- sidebar -->
    <aside class="app-sidebar" :class="{ collapsed: sidebarCollapsed, 'mobile-open': mobileNavVisible }">
      <div class="app-brand">
        <div class="app-brand__mark">
          <svg width="22" height="22" viewBox="0 0 24 24" fill="none">
            <rect x="1.5" y="6" width="14" height="12" rx="2.4" stroke="currentColor" stroke-width="1.8"/>
            <path d="M15.5 10.2 21 7.2c.5-.3 1.1.06 1.1.64v8.32c0 .58-.6.94-1.1.64l-5.5-3" stroke="currentColor" stroke-width="1.8" stroke-linejoin="round"/>
            <circle cx="6" cy="12" r="2.6" stroke="currentColor" stroke-width="1.6"/>
            <circle cx="11.4" cy="9.2" r="1.5" fill="#ef4444"/>
          </svg>
        </div>
        <div v-if="!sidebarCollapsed" class="app-brand__copy">
          <div class="app-brand__name">Live Recorder</div>
          <div class="app-brand__sub">直播监控录制平台</div>
        </div>
      </div>

      <nav class="app-nav">
        <section v-for="group in navigationGroups" :key="group.key" class="app-nav-group">
          <div v-if="!sidebarCollapsed" class="app-nav-group__title">{{ group.title }}</div>
          <div v-if="sidebarCollapsed" class="app-nav-icon-list">
            <el-tooltip
              v-for="item in group.items" :key="item.index"
              :content="item.label" placement="right" :show-after="120"
            >
              <button
                type="button"
                class="app-nav-icon-item"
                :class="{ 'is-active': isNavItemActive(item.index) }"
                @click="navigate(item.index)"
              >
                <el-icon :size="18"><component :is="item.icon" /></el-icon>
              </button>
            </el-tooltip>
          </div>
          <template v-else>
            <button
              v-for="item in group.items" :key="item.index"
              type="button"
              class="app-nav-item"
              :class="{ 'is-active': isNavItemActive(item.index) }"
              @click="navigate(item.index)"
            >
              <el-icon :size="18"><component :is="item.icon" /></el-icon>
              <span class="app-nav-item__label">{{ item.label }}</span>
            </button>
          </template>
        </section>
      </nav>

      <div class="app-sidebar__foot">
        <div class="app-health" :class="{ 'is-danger': backendUnavailable }">
          <span class="app-health__dot" />
          <span v-if="!sidebarCollapsed" class="app-health__txt">
            {{ backendUnavailable ? "后端连接异常" : "系统状态正常" }}
          </span>
        </div>
      </div>
    </aside>

    <!-- main -->
    <div class="app-main-col">
      <header class="app-topbar">
        <button class="app-topbar__menu-btn" @click="isMobile ? openMobileNav() : toggleSidebarCollapsed()">
          <el-icon :size="20"><Menu /></el-icon>
        </button>
        <div class="app-breadcrumb">{{ pageBreadcrumb }}</div>

        <div class="app-topbar__spacer" />

        <button class="app-topbar__icon-btn" title="切换主题" @click="toggleTheme">
          <el-icon :size="17"><component :is="isDark ? Sunny : Moon" /></el-icon>
        </button>
        <button class="app-topbar__icon-btn" @click="router.push({ name: 'logs' })">
          <el-icon :size="17"><Bell /></el-icon>
        </button>

        <el-dropdown trigger="click">
          <button type="button" class="app-user-btn">
            <span class="app-user-btn__avatar">{{ userAvatarText }}</span>
            <span class="app-user-btn__name desktop-only">{{ userDisplayName }}</span>
          </button>
          <template #dropdown>
            <el-dropdown-menu>
              <el-dropdown-item @click="router.push({ name: 'settings' })">系统设置</el-dropdown-item>
              <el-dropdown-item divided @click="handleLogout">退出登录</el-dropdown-item>
            </el-dropdown-menu>
          </template>
        </el-dropdown>
      </header>

      <main class="app-main">
        <el-alert
          v-if="backendUnavailable && route.name !== 'record-tasks'"
          class="backend-alert"
          type="error" :closable="false" show-icon
          title="后端服务暂时不可用" :description="backendMessage"
        />
        <router-view />
      </main>
    </div>
  </div>
</template>

<style scoped>
/* ==================== Shell ==================== */
.app-shell { display: flex; min-height: 100vh; }
.scrim { position: fixed; inset: 0; background: rgba(15,23,42,.5); z-index: 39; opacity: 0; pointer-events: none; transition: opacity .2s; }
.scrim.open { opacity: 1; pointer-events: auto; }

/* ==================== Sidebar ==================== */
.app-sidebar {
  position: fixed; inset: 0 auto 0 0; z-index: 30;
  width: var(--sidebar-w); display: flex; flex-direction: column;
  background: var(--side-bg); border-right: 1px solid var(--side-border);
  transition: width .2s ease;
}
.app-sidebar.collapsed { width: var(--sidebar-w-collapsed); }

.app-brand { display: flex; align-items: center; gap: 11px; height: var(--topbar-h); padding: 0 18px; flex-shrink: 0; border-bottom: 1px solid var(--side-border); }
.app-brand__mark { width: 36px; height: 36px; flex-shrink: 0; border-radius: 8px; display: grid; place-items: center; color: #fff; background: var(--accent); box-shadow: 0 2px 8px rgba(26,86,219,.25); }
html[data-theme="dark"] .app-brand__mark { background: #1a2438; box-shadow: 0 2px 8px rgba(0,0,0,.5); }
.app-brand__name { font-weight: 800; font-size: 16px; letter-spacing: -.02em; color: var(--text-primary); white-space: nowrap; }
html[data-theme="dark"] .app-brand__name { color: #eaf0fb; }
.app-brand__sub { font-size: 11px; color: var(--side-title); white-space: nowrap; margin-top: 1px; }
.collapsed .app-brand__copy { display: none; }

.app-nav { flex: 1; overflow-y: auto; padding: 14px 12px 8px; }
.app-nav-group { margin-bottom: 16px; }
.app-nav-group__title { padding: 6px 10px; font-size: 11px; font-weight: 700; letter-spacing: .09em; text-transform: uppercase; color: var(--side-title); }
.collapsed .app-nav-group__title { font-size: 0; padding: 6px 0; text-align: center; }
.collapsed .app-nav-group__title::after { content: "•"; font-size: 13px; }

.app-nav-item {
  display: flex; align-items: center; gap: 11px; width: 100%;
  padding: 9px 11px; margin-bottom: 2px; border: 0; border-radius: 6px;
  background: transparent; color: var(--side-item); font-weight: 600; font-size: 14px;
  text-align: left; cursor: pointer; transition: background .15s, color .15s;
}
.app-nav-item:hover { background: var(--side-item-hover-bg); color: var(--side-item-hover); }
.app-nav-item.is-active { background: var(--side-active-bg); color: var(--side-active); }

.app-nav-icon-list { display: grid; gap: 8px; }
.app-nav-icon-item {
  display: grid; place-items: center; min-height: 46px; border: 0; border-radius: 6px;
  background: transparent; color: var(--side-item); cursor: pointer;
}
.app-nav-icon-item:hover { background: var(--side-item-hover-bg); color: var(--side-item-hover); }
.app-nav-icon-item.is-active { background: var(--side-active-bg); color: var(--side-active); }

.app-sidebar__foot { padding: 12px; border-top: 1px solid var(--side-border); }
.app-health { display: flex; align-items: center; gap: 10px; padding: 10px 12px; border-radius: 6px; background: rgba(22,163,74,.10); border: 1px solid rgba(22,163,74,.20); }
html[data-theme="dark"] .app-health { background: rgba(52,211,153,.12); border-color: rgba(52,211,153,.22); }
.app-health.is-danger { background: var(--danger-soft); border-color: color-mix(in srgb, var(--danger) 30%, transparent); }
.app-health__dot { width: 8px; height: 8px; border-radius: 99px; background: #16a34a; box-shadow: 0 0 0 3px rgba(22,163,74,.18); }
html[data-theme="dark"] .app-health__dot { background: #34d399; box-shadow: 0 0 0 3px rgba(52,211,153,.22); }
.app-health.is-danger .app-health__dot { background: var(--danger); box-shadow: 0 0 0 3px var(--danger-soft); }
.app-health__txt { font-size: 12.5px; font-weight: 600; color: #15803d; }
html[data-theme="dark"] .app-health__txt { color: #6ee7b7; }
.app-health.is-danger .app-health__txt { color: var(--danger); }
.collapsed .app-health__txt { display: none; }
.collapsed .app-health { justify-content: center; padding: 10px 0; }

/* ==================== Main column ==================== */
.app-main-col { flex: 1; margin-left: var(--sidebar-w); min-width: 0; transition: margin .2s ease; }
.app-sidebar.collapsed ~ .app-main-col { margin-left: var(--sidebar-w-collapsed); }

/* ==================== Topbar ==================== */
.app-topbar {
  position: sticky; top: 0; z-index: 20;
  height: var(--topbar-h); display: flex; align-items: center; gap: 12px;
  padding: 0 24px;
  background: color-mix(in srgb, var(--surface) 70%, transparent);
  backdrop-filter: blur(14px); -webkit-backdrop-filter: blur(14px);
  border-bottom: 1px solid rgba(15,23,42,.07);
}
html[data-theme="dark"] .app-topbar { border-bottom-color: rgba(255,255,255,.06); }
.app-topbar__menu-btn { width: 36px; height: 36px; flex-shrink: 0; display: grid; place-items: center; border: 0; border-radius: var(--radius-sm); background: transparent; color: var(--text-secondary); cursor: pointer; }
.app-topbar__menu-btn:hover { background: var(--surface-hover); color: var(--text-primary); }
.app-breadcrumb { font-size: 13.5px; color: var(--text-muted); min-width: 0; overflow: hidden; white-space: nowrap; text-overflow: ellipsis; }
.app-topbar__spacer { flex: 1; }
.app-topbar__icon-btn { width: 36px; height: 36px; flex-shrink: 0; display: grid; place-items: center; border: 1px solid transparent; border-radius: var(--radius-sm); background: transparent; color: var(--text-secondary); cursor: pointer; }
.app-topbar__icon-btn:hover { background: var(--surface-hover); color: var(--text-primary); }
.app-user-btn { display: flex; align-items: center; gap: 9px; padding: 4px 10px 4px 4px; border: 1px solid var(--border-subtle); border-radius: 99px; background: var(--surface); cursor: pointer; }
.app-user-btn:hover { background: var(--surface-hover); }
.app-user-btn__avatar { width: 30px; height: 30px; flex-shrink: 0; border-radius: 99px; display: grid; place-items: center; color: #fff; font-weight: 700; font-size: 13px; background: var(--accent); }
.app-user-btn__name { font-size: 13px; font-weight: 700; }

/* ==================== Main ==================== */
.app-main { padding: 28px 32px; overflow-x: hidden; }
.backend-alert { width: min(100%, var(--page-max)); margin: 0 auto 18px; border-radius: var(--radius-md); }

/* ==================== Responsive ==================== */
@media (max-width: 768px) {
  .app-sidebar { transform: translateX(-100%); transition: transform .24s cubic-bezier(.4,0,.2,1); }
  .app-sidebar.mobile-open { transform: translateX(0); width: 280px; z-index: 50; }
  .app-sidebar:not(.mobile-open) .app-brand { display: none; }
  .app-sidebar:not(.mobile-open) .app-sidebar__foot { display: none; }
  .app-main-col { margin-left: 0 !important; }
  .app-main { padding: 12px 12px; }
  .app-topbar { padding: 0 10px; gap: 6px; }
  .app-topbar__menu-btn { display: grid; }
  .app-breadcrumb { font-size: 11.5px; max-width: 130px; }
  .app-user-btn__name { display: none; }
}
</style>
