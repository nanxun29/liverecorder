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
const { themeMode } = useUiPreferences();

const form = reactive({
  username: "admin",
  password: ""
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
    <section class="login-panel surface-card">
      <div class="login-panel__header">
        <div>
          <div class="login-panel__eyebrow">Live Recorder</div>
          <h1 class="login-panel__title">登录</h1>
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
          <el-input
            v-model="form.username"
            :prefix-icon="User"
            autocomplete="username"
            spellcheck="false"
          />
        </el-form-item>

        <el-form-item label="密码">
          <el-input
            v-model="form.password"
            :prefix-icon="Lock"
            type="password"
            autocomplete="current-password"
            show-password
            @keyup.enter="handleLogin"
          />
        </el-form-item>

        <el-button class="login-form__submit" type="primary" :loading="loading" @click="handleLogin">
          登录
        </el-button>
      </el-form>
    </section>
  </div>
</template>

<style scoped>
.login-screen {
  min-height: 100vh;
  display: grid;
  place-items: center;
  padding: 24px;
}

.login-panel {
  width: min(100%, 420px);
  padding: 24px;
}

.login-panel__header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 16px;
  margin-bottom: 18px;
}

.login-panel__eyebrow {
  color: var(--accent);
  font-size: 11px;
  font-weight: 700;
  letter-spacing: 0.12em;
  text-transform: uppercase;
}

.login-panel__title {
  margin: 6px 0 0;
  color: var(--text-primary);
  font-size: 28px;
  font-weight: 750;
  letter-spacing: -0.045em;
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

@media (max-width: 767px) {
  .login-screen {
    padding: 18px 14px 24px;
  }

  .login-panel {
    padding: 18px;
  }

  .login-panel__header {
    flex-direction: column;
  }

  .login-panel__theme-select {
    width: 100%;
  }
}
</style>
