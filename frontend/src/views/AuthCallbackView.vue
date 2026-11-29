<script setup lang="ts">
import { onMounted, ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { ElMessage } from "element-plus";
import { useAuthStore } from "@/stores/auth";
import { getApiErrorMessage } from "@/api/client";

const router = useRouter();
const route = useRoute();
const authStore = useAuthStore();
const errorMessage = ref("");
const loading = ref(true);

function readHashParams(): Record<string, string> {
  const raw = window.location.hash.startsWith("#") ? window.location.hash.slice(1) : window.location.hash;
  const params: Record<string, string> = {};
  for (const pair of raw.split("&")) {
    if (!pair) {
      continue;
    }

    const [key, value] = pair.split("=");
    if (!key) {
      continue;
    }

    params[decodeURIComponent(key)] = decodeURIComponent(value ?? "");
  }

  return params;
}

onMounted(async () => {
  const params = readHashParams();
  // Never keep the token in the visible url / history.
  window.history.replaceState(null, "", window.location.pathname);

  if (params.error) {
    errorMessage.value = params.error;
    loading.value = false;
    return;
  }

  if (!params.token) {
    errorMessage.value = "登录回调缺少令牌，请重新登录。";
    loading.value = false;
    return;
  }

  try {
    await authStore.completeOAuthLogin(
      params.token,
      params.expiresAt ?? new Date(Date.now() + 12 * 3600 * 1000).toISOString(),
      params.rememberMe === "1"
    );
    ElMessage.success("单点登录成功");
    const returnUrl = params.returnUrl && params.returnUrl.startsWith("/") ? params.returnUrl : "";
    await router.replace(returnUrl || route.query.returnUrl?.toString() || { name: "dashboard" });
  } catch (error) {
    errorMessage.value = getApiErrorMessage(error, "单点登录失败，请重新登录。");
  } finally {
    loading.value = false;
  }
});
</script>

<template>
  <div class="auth-callback">
    <el-card class="auth-callback__card surface-card" shadow="never">
      <template v-if="loading">
        <el-icon class="is-loading" :size="28"><i class="el-icon-loading" /></el-icon>
        <h2>正在完成单点登录…</h2>
        <p>请稍候，正在校验身份并创建会话。</p>
      </template>
      <template v-else-if="errorMessage">
        <h2>单点登录失败</h2>
        <el-alert type="error" :closable="false" show-icon :title="errorMessage" />
        <el-button class="auth-callback__action" type="primary" @click="router.replace({ name: 'login' })">
          返回登录页
        </el-button>
      </template>
    </el-card>
  </div>
</template>

<style scoped>
.auth-callback { min-height: 100vh; display: grid; place-items: center; padding: 24px; background: var(--surface); }
.auth-callback__card { width: min(100%, 460px); padding: 28px; text-align: center; }
.auth-callback__card h2 { margin: 14px 0 8px; color: var(--text-primary); }
.auth-callback__card p { margin: 0; color: var(--text-muted); font-size: 13px; }
.auth-callback__action { margin-top: 18px; }
</style>
