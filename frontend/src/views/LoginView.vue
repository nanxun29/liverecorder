<script setup lang="ts">
import { computed, reactive, ref } from "vue";
import { useRouter } from "vue-router";
import { ElMessage } from "element-plus";
import { Lock, Monitor, Moon, Sunny, User } from "@element-plus/icons-vue";
import { getApiErrorMessage, isBackendUnavailableError } from "@/api/client";
import { useBackendStatus } from "@/composables/useBackendStatus";
import { useUiPreferences } from "@/composables/useUiPreferences";
import { useAuthStore } from "@/stores/auth";

const router = useRouter();
const authStore = useAuthStore();
const loading = ref(false);
const { backendUnavailable, backendMessage } = useBackendStatus();
const { themeMode, resolvedTheme } = useUiPreferences();

const form = reactive({
  username: "admin",
  password: "Admin@123"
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

async function handleLogin() {
  loading.value = true;

  try {
    await authStore.login(form.username, form.password);
    ElMessage.success("登录成功");
    await router.push({ name: "live-rooms" });
  } catch (error) {
    ElMessage.error(
      isBackendUnavailableError(error)
        ? getApiErrorMessage(error)
        : "登录失败，请检查账号和密码"
    );
  } finally {
    loading.value = false;
  }
}
</script>

<template>
  <div class="login-screen">
    <section class="login-hero">
      <div class="login-hero__eyebrow">Live Recorder</div>
      <h1 class="login-hero__title">把直播录制做成可长期维护的专业控制台。</h1>
      <p class="login-hero__subtitle">
        统一管理直播间、自动开录、恢复流程、系统日志、事件脚本和日报回顾，让录制系统像真正的运维平台一样稳定工作。
      </p>

      <div class="login-hero__grid">
        <article class="login-hero__tile">
          <strong>实时监控</strong>
          <span>直播间、自动开录决策、会话与分片状态集中可见。</span>
        </article>
        <article class="login-hero__tile">
          <strong>恢复能力</strong>
          <span>中断转码、暂停录制、重启恢复都有统一入口。</span>
        </article>
        <article class="login-hero__tile">
          <strong>自动化</strong>
          <span>邮件、Webhook、事件脚本与自定义日志全部贯通。</span>
        </article>
        <article class="login-hero__tile">
          <strong>回顾分析</strong>
          <span>时间轴和日报帮助我们快速复盘每一场直播。</span>
        </article>
      </div>
    </section>

    <section class="login-panel surface-card">
      <div class="login-panel__header">
        <div>
          <div class="login-panel__kicker">Sign In</div>
          <h2 class="login-panel__title">进入控制台</h2>
          <p class="login-panel__subtitle">默认账户为 <span class="monospace">admin / Admin@123</span></p>
        </div>

        <el-select v-model="themeMode" size="small" class="login-panel__theme-select">
          <template #prefix>
            <el-icon><component :is="currentThemeIcon" /></el-icon>
          </template>
          <el-option label="跟随系统" value="system" />
          <el-option label="浅色" value="light" />
          <el-option label="深色" value="dark" />
        </el-select>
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

      <el-form label-position="top" class="login-form" @submit.prevent="handleLogin">
        <el-form-item label="用户名">
          <el-input v-model="form.username" :prefix-icon="User" />
        </el-form-item>

        <el-form-item label="密码">
          <el-input
            v-model="form.password"
            :prefix-icon="Lock"
            type="password"
            show-password
            @keyup.enter="handleLogin"
          />
        </el-form-item>

        <el-button class="login-form__submit" type="primary" :loading="loading" @click="handleLogin">
          登录控制台
        </el-button>
      </el-form>

      <div class="login-panel__footer">
        <span>当前主题：{{ resolvedTheme === "dark" ? "深色" : "浅色" }}</span>
        <span>双端适配：Web / Mobile</span>
      </div>
    </section>
  </div>
</template>

<style scoped>
.login-screen {
  min-height: 100vh;
  display: grid;
  grid-template-columns: minmax(0, 1.2fr) minmax(360px, 440px);
  gap: 48px;
  padding: 48px 56px;
}

.login-hero {
  display: grid;
  align-content: center;
  gap: 24px;
}

.login-hero__eyebrow,
.login-panel__kicker {
  color: var(--accent);
  font-size: 11px;
  font-weight: 700;
  letter-spacing: 0.12em;
  text-transform: uppercase;
}

.login-hero__title {
  margin: 0;
  max-width: 11ch;
  color: var(--text-primary);
  font-size: clamp(44px, 5vw, 72px);
  font-weight: 780;
  letter-spacing: -0.065em;
  line-height: 0.94;
}

.login-hero__subtitle {
  max-width: 60ch;
  margin: 0;
  color: var(--text-secondary);
  font-size: 16px;
  line-height: 1.85;
}

.login-hero__grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
  max-width: 720px;
}

.login-hero__tile {
  display: grid;
  gap: 8px;
  padding: 18px;
  border-radius: 10px;
  border: 1px solid var(--border-subtle);
  background: rgba(255, 255, 255, 0.42);
  box-shadow: var(--shadow-soft);
}

:global(html[data-theme="dark"]) .login-hero__tile {
  background: rgba(255, 255, 255, 0.02);
}

.login-hero__tile strong {
  color: var(--text-primary);
  font-size: 14px;
}

.login-hero__tile span {
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.65;
}

.login-panel {
  align-self: center;
  padding: 24px;
}

.login-panel__header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 16px;
  margin-bottom: 18px;
}

.login-panel__title {
  margin: 6px 0 0;
  color: var(--text-primary);
  font-size: 28px;
  font-weight: 750;
  letter-spacing: -0.045em;
}

.login-panel__subtitle {
  margin: 10px 0 0;
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.6;
}

.login-panel__theme-select {
  width: 122px;
}

.login-panel__alert {
  margin-bottom: 18px;
}

.login-form__submit {
  width: 100%;
  margin-top: 8px;
}

.login-panel__footer {
  display: flex;
  justify-content: space-between;
  gap: 12px;
  margin-top: 18px;
  padding-top: 16px;
  border-top: 1px solid var(--border-subtle);
  color: var(--text-muted);
  font-size: 12px;
}

@media (max-width: 1100px) {
  .login-screen {
    grid-template-columns: 1fr;
    gap: 28px;
    padding: 28px 20px;
  }

  .login-hero__grid {
    grid-template-columns: 1fr;
    max-width: none;
  }

  .login-panel {
    width: 100%;
    max-width: 480px;
  }
}

@media (max-width: 767px) {
  .login-screen {
    padding: 18px 14px 24px;
  }

  .login-hero {
    gap: 18px;
  }

  .login-hero__title {
    max-width: none;
    font-size: clamp(34px, 12vw, 48px);
  }

  .login-hero__subtitle {
    font-size: 14px;
  }

  .login-panel {
    padding: 18px;
  }

  .login-panel__header,
  .login-panel__footer {
    flex-direction: column;
  }

  .login-panel__theme-select {
    width: 100%;
  }
}
</style>
