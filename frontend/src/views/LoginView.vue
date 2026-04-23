<script setup lang="ts">
import { reactive, ref } from "vue";
import { useRouter } from "vue-router";
import { ElMessage } from "element-plus";
import { Lock, User } from "@element-plus/icons-vue";
import { getApiErrorMessage, isBackendUnavailableError } from "@/api/client";
import { useBackendStatus } from "@/composables/useBackendStatus";
import { useAuthStore } from "@/stores/auth";

const router = useRouter();
const authStore = useAuthStore();
const loading = ref(false);
const { backendUnavailable, backendMessage } = useBackendStatus();

const form = reactive({
  username: "admin",
  password: "Admin@123"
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
        : "登录失败，请检查账号密码"
    );
  } finally {
    loading.value = false;
  }
}
</script>

<template>
  <div class="login-page">
    <div class="login-copy">
      <div class="login-copy__eyebrow">Live Recorder</div>
      <h1>把直播录制做成可长期维护的系统，而不是一次性的脚本。</h1>
      <p>
        平台适配、后台巡检、录制任务、系统日志和设置统一管理。
        默认账号为 <span class="monospace">admin / Admin@123</span>。
      </p>
      <div class="login-copy__list">
        <span>多平台直播适配</span>
        <span>自动开播巡检</span>
        <span>ffmpeg 录制编排</span>
        <span>邮件与异常通知</span>
      </div>
    </div>

    <el-card class="login-card surface-card" shadow="never">
      <el-alert
        v-if="backendUnavailable"
        class="login-card__alert"
        type="error"
        :closable="false"
        show-icon
        title="后端服务不可用"
        :description="backendMessage"
      />

      <h3 class="section-title">登录</h3>
      <p class="section-subtitle">登录后即可进入控制台，管理直播间、录制任务、系统日志和基础设置。</p>

      <el-form label-position="top" @submit.prevent="handleLogin">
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

        <el-button class="login-card__submit" type="primary" :loading="loading" @click="handleLogin">
          登录
        </el-button>
      </el-form>
    </el-card>
  </div>
</template>

<style scoped>
.login-page {
  position: relative;
  overflow: hidden;
  min-height: 100vh;
  display: grid;
  grid-template-columns: minmax(0, 1.2fr) minmax(360px, 0.8fr);
  align-items: center;
  gap: 56px;
  padding: 56px 64px;
}

.login-page::before {
  content: "";
  position: absolute;
  inset: 0;
  background:
    radial-gradient(circle at 15% 20%, rgba(62, 95, 124, 0.08), transparent 28%),
    radial-gradient(circle at 84% 18%, rgba(255, 255, 255, 0.72), transparent 22%),
    radial-gradient(circle at 65% 82%, rgba(62, 95, 124, 0.05), transparent 24%);
  pointer-events: none;
}

.login-copy,
.login-card {
  position: relative;
  z-index: 1;
}

.login-copy__eyebrow {
  display: inline-flex;
  padding: 8px 12px;
  border-radius: 999px;
  background: rgba(62, 95, 124, 0.08);
  color: #3e5f7c;
  font-size: 12px;
  font-weight: 700;
  letter-spacing: 0.08em;
  text-transform: uppercase;
}

.login-copy h1 {
  max-width: 720px;
  margin: 26px 0 16px;
  font-size: clamp(38px, 5vw, 64px);
  line-height: 1;
  letter-spacing: -0.05em;
  color: #171614;
}

.login-copy p {
  max-width: 600px;
  color: #676158;
  line-height: 1.85;
  font-size: 16px;
}

.login-copy__list {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
  max-width: 520px;
  margin-top: 28px;
}

.login-copy__list span {
  display: flex;
  align-items: center;
  min-height: 52px;
  padding: 0 16px;
  border-radius: 12px;
  background: rgba(255, 255, 255, 0.72);
  border: 1px solid rgba(82, 74, 63, 0.08);
  color: #4f4a42;
  font-size: 13px;
  box-shadow: 0 12px 24px rgba(31, 24, 18, 0.04);
  transition:
    transform 0.2s ease,
    box-shadow 0.2s ease,
    border-color 0.2s ease;
}

.login-copy__list span:hover {
  transform: translateY(-2px);
  border-color: rgba(62, 95, 124, 0.18);
  box-shadow: 0 18px 32px rgba(31, 24, 18, 0.08);
}

.login-card {
  max-width: 440px;
  width: 100%;
  margin-left: auto;
  padding: 14px;
}

.login-card__alert {
  margin-bottom: 16px;
  border-radius: 14px;
}

.login-card__submit {
  width: 100%;
  margin-top: 12px;
  height: 46px;
}

@media (max-width: 960px) {
  .login-page {
    grid-template-columns: 1fr;
    gap: 28px;
    padding: 28px 22px;
  }

  .login-copy__list {
    grid-template-columns: 1fr;
  }

  .login-card {
    margin: 0;
  }
}

@media (max-width: 640px) {
  .login-page {
    gap: 22px;
    padding: 22px 14px;
  }

  .login-copy h1 {
    margin-top: 18px;
    font-size: clamp(30px, 10vw, 40px);
  }

  .login-copy p {
    font-size: 14px;
    line-height: 1.75;
  }

  .login-card {
    padding: 8px;
  }
}
</style>
