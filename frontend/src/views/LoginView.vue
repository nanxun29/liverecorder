<script setup lang="ts">
import { computed, onMounted, reactive, ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { ElMessage } from "element-plus";
import { ArrowRight, Lock, Monitor, Moon, Sunny, User, VideoCamera } from "@element-plus/icons-vue";
import apiClient, { getApiErrorMessage, isBackendUnavailableError } from "@/api/client";
import { useBackendStatus } from "@/composables/useBackendStatus";
import { useUiPreferences } from "@/composables/useUiPreferences";
import { useAuthStore } from "@/stores/auth";
import type { OAuthProviderInfo } from "@/types";

const router = useRouter();
const route = useRoute();
const authStore = useAuthStore();
const loading = ref(false);
const ssoLoading = ref(false);
const provider = ref<OAuthProviderInfo | null>(null);
const { backendUnavailable, backendMessage } = useBackendStatus();
const { themeMode } = useUiPreferences();

const form = reactive({
  username: "admin",
  password: "",
  rememberMe: false
});

const ssoEnabled = computed(() => Boolean(provider.value?.enabled));
const localLoginEnabled = computed(() => provider.value?.allowLocalPasswordLogin ?? true);
const returnUrl = computed(() => {
  const value = route.query.returnUrl?.toString() ?? "";
  return value.startsWith("/") ? value : "";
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

function buildSsoUrl() {
  const params = new URLSearchParams();
  if (returnUrl.value) {
    params.set("returnUrl", returnUrl.value);
  }

  if (form.rememberMe) {
    params.set("rememberMe", "true");
  }

  const query = params.toString();
  return `/api/auth/oauth/start${query ? `?${query}` : ""}`;
}

function startSso() {
  ssoLoading.value = true;
  window.location.href = buildSsoUrl();
}

onMounted(async () => {
  try {
    const { data } = await apiClient.get<OAuthProviderInfo>("/auth/oauth/provider");
    provider.value = data;
    if (data.enabled && data.autoRedirect) {
      startSso();
    }
  } catch {
    provider.value = null;
  }
});

async function handleLogin() {
  loading.value = true;

  try {
    await authStore.login(form.username, form.password, form.rememberMe);
    ElMessage.success("登录成功");
    await router.push(returnUrl.value || { name: "dashboard" });
  } catch (error) {
    ElMessage.error(
      isBackendUnavailableError(error)
        ? getApiErrorMessage(error)
        : getApiErrorMessage(error, "登录失败，请检查账号和密码")
    );
  } finally {
    loading.value = false;
  }
}
</script>

<template>
  <div class="login-screen">
    <section class="login-brand" aria-label="Live Recorder 产品介绍">
      <div class="login-brand__logo">
        <span><el-icon :size="22"><VideoCamera /></el-icon></span>
        <strong>Live Recorder</strong>
      </div>
      <div class="login-brand__message">
        <span class="login-brand__status"><i />本地服务运行正常</span>
        <h1>让每一次开播，<br>都有迹可循。</h1>
        <p>集中监控直播状态、自动完成录制与归档，并在异常发生时第一时间告诉你。</p>
      </div>
      <div class="login-brand__meta">SELF-HOSTED · PRIVATE · RELIABLE</div>
    </section>

    <section class="login-panel">
      <div class="login-panel__toolbar">
        <el-select v-model="themeMode" size="small" aria-label="界面主题" class="login-panel__theme-select">
          <template #prefix>
            <el-icon><component :is="currentThemeIcon" /></el-icon>
          </template>
          <el-option label="跟随系统" value="system" />
          <el-option label="浅色" value="light" />
          <el-option label="深色" value="dark" />
        </el-select>
      </div>

      <div class="login-card surface-card">
        <div class="login-card__header">
          <div class="login-panel__eyebrow">LIVE RECORDER</div>
          <h2 class="login-panel__title">欢迎回来</h2>
          <p>登录后进入 Live Recorder 运行中心</p>
        </div>

        <el-alert
          v-if="backendUnavailable"
          class="login-panel__alert"
          type="error"
          :closable="false"
          show-icon
          title="后端服务暂时不可用"
          :description="backendMessage"
        />

        <el-alert
          v-if="provider?.misconfigured"
          class="login-panel__alert"
          type="warning"
          :closable="false"
          show-icon
          title="单点登录配置不完整"
          :description="provider.misconfiguredReason ?? '请联系管理员检查单点登录设置。'"
        />

        <template v-if="ssoEnabled">
          <el-button
            class="login-form__submit"
            type="primary"
            plain
            :loading="ssoLoading"
            @click="startSso"
          >
            使用 {{ provider?.displayName || "单点登录" }} 登录
          </el-button>
          <div v-if="localLoginEnabled" class="login-panel__divider">
            <span>或使用本地账号</span>
          </div>
        </template>

        <el-form v-if="localLoginEnabled" label-position="top" class="login-form" autocomplete="on" @submit.prevent="handleLogin">
          <el-form-item label="用户名">
            <el-input
              v-model="form.username"
              id="username"
              name="username"
              :prefix-icon="User"
              autocomplete="username"
              spellcheck="false"
            />
          </el-form-item>

          <el-form-item label="密码">
            <el-input
              v-model="form.password"
              id="password"
              name="password"
              :prefix-icon="Lock"
              type="password"
              autocomplete="current-password"
              show-password
              @keyup.enter="handleLogin"
            />
          </el-form-item>

          <el-checkbox v-model="form.rememberMe" name="rememberMe">记住登录状态（30 天）</el-checkbox>

          <el-button class="login-form__submit" native-type="submit" type="primary" :loading="loading">
            登录控制台 <el-icon class="el-icon--right"><ArrowRight /></el-icon>
          </el-button>
        </el-form>
      </div>
    </section>
  </div>
</template>

<style scoped>
.login-screen {
  min-height: 100vh;
  display: grid;
  grid-template-columns: minmax(420px, .95fr) minmax(480px, 1.05fr);
  background: var(--surface);
}
.login-brand { position: relative; display: flex; flex-direction: column; min-height: 100vh; overflow: hidden; padding: clamp(32px, 5vw, 68px); border-right: 1px solid var(--border-subtle); background: radial-gradient(circle at 12% 8%, rgba(86,137,255,.18), transparent 34%), radial-gradient(circle at 92% 88%, rgba(146,119,255,.16), transparent 36%), linear-gradient(145deg, var(--accent-soft-2), var(--surface) 58%, var(--purple-soft)); }
.login-brand::after { content: ""; position: absolute; right: -170px; bottom: -180px; width: 480px; height: 480px; border: 75px solid color-mix(in srgb, var(--accent) 7%, transparent); border-radius: 50%; }
.login-brand__logo { position: relative; z-index: 1; display: flex; align-items: center; gap: 12px; color: var(--text-primary); font-size: 15px; }
.login-brand__logo > span { width: 38px; height: 38px; display: grid; place-items: center; border-radius: 11px; color: #fff; background: var(--action); box-shadow: 0 9px 24px color-mix(in srgb, var(--action) 26%, transparent); }
.login-brand__message { position: relative; z-index: 1; width: min(100%, 570px); margin: auto 0; }
.login-brand__status { display: inline-flex; align-items: center; gap: 9px; color: var(--success); font-size: 11px; font-weight: 750; }
.login-brand__status i { width: 8px; height: 8px; border-radius: 50%; background: var(--success); box-shadow: 0 0 0 5px color-mix(in srgb, var(--success) 14%, transparent); }
.login-brand__message h1 { margin: 24px 0 0; color: var(--text-primary); font-size: clamp(40px, 5vw, 66px); font-weight: 800; letter-spacing: -.065em; line-height: 1.08; }
.login-brand__message p { max-width: 500px; margin: 24px 0 0; color: var(--text-secondary); font-size: 14px; line-height: 1.8; }
.login-brand__meta { position: relative; z-index: 1; color: var(--text-muted); font-size: 9px; font-weight: 750; letter-spacing: .18em; }
.login-panel { position: relative; display: grid; place-items: center; min-height: 100vh; padding: 70px clamp(24px, 7vw, 96px); background: var(--surface); }
.login-panel__toolbar { position: absolute; top: 24px; right: 28px; }
.login-card { width: min(100%, 420px); padding: 30px; box-shadow: var(--shadow-sm); }
.login-card__header { margin-bottom: 24px; }
.login-card__header p { margin: 8px 0 0; color: var(--text-muted); font-size: 12px; }
.login-panel__eyebrow { color: var(--accent); font-size: 10px; font-weight: 800; letter-spacing: .12em; }
.login-panel__title { margin: 7px 0 0; color: var(--text-primary); font-size: 28px; font-weight: 780; letter-spacing: -.045em; }
.login-panel__theme-select { width: 122px; }
.login-panel__alert { margin-bottom: 18px; }
.login-form__submit { width: 100%; margin-top: 8px; }
.login-panel__divider { display: flex; align-items: center; gap: 12px; margin: 18px 0 6px; color: var(--text-muted); font-size: 12px; }
.login-panel__divider::before,
.login-panel__divider::after { content: ""; flex: 1; height: 1px; background: var(--border-subtle); }
:global(html[data-theme="dark"]) .login-brand { background: radial-gradient(circle at 12% 8%, rgba(58,112,220,.22), transparent 34%), radial-gradient(circle at 92% 88%, rgba(119,88,207,.19), transparent 36%), linear-gradient(145deg, #111d30, #172235 58%, #1c223b); }
@media (max-width: 900px) {
  .login-screen { grid-template-columns: 1fr; min-height: 100dvh; }
  .login-brand { min-height: 240px; padding: 26px 24px 30px; }
  .login-brand__message { margin: 38px 0 0; }
  .login-brand__message h1 { margin-top: 16px; font-size: 34px; }
  .login-brand__message p { margin-top: 13px; font-size: 12px; line-height: 1.65; }
  .login-brand__meta { display: none; }
  .login-panel { min-height: 0; padding: 70px 18px 28px; }
  .login-panel__toolbar { top: 18px; right: 18px; }
}
@media (max-width: 520px) {
  .login-brand { min-height: 218px; padding: 21px 18px 26px; }
  .login-brand__logo > span { width: 34px; height: 34px; }
  .login-brand__message { margin-top: 30px; }
  .login-brand__status { display: none; }
  .login-brand__message h1 { margin-top: 0; font-size: 29px; }
  .login-brand__message p { display: none; }
  .login-panel { padding-inline: 14px; }
  .login-card { padding: 22px 18px; }
}
</style>
