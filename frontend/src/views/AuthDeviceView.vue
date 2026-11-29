<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { useRoute } from "vue-router";
import { buildApiUrl } from "@/api/client";

const route = useRoute();
const userCode = ref("");
const redirecting = ref(false);

const startUrl = computed(() =>
  buildApiUrl("/auth/oauth/start", {
    flow: "device",
    userCode: userCode.value
  })
);

function continueToProvider() {
  redirecting.value = true;
  window.location.href = startUrl.value;
}

onMounted(() => {
  userCode.value = route.query.code?.toString() ?? "";
});
</script>

<template>
  <div class="auth-device">
    <el-card class="auth-device__card surface-card" shadow="never">
      <h2>在浏览器中完成授权</h2>
      <p class="auth-device__lead">请确认 App 中显示的设备码与此处一致，然后继续登录。</p>
      <div class="auth-device__code">{{ userCode || "----" }}</div>
      <el-button type="primary" :loading="redirecting" @click="continueToProvider">
        继续前往身份提供方登录
      </el-button>
      <p class="auth-device__hint">授权完成后本页面会提示授权成功，届时请返回 Live Recorder App。</p>
    </el-card>
  </div>
</template>

<style scoped>
.auth-device { min-height: 100vh; display: grid; place-items: center; padding: 24px; background: var(--surface); }
.auth-device__card { width: min(100%, 460px); padding: 28px; text-align: center; }
.auth-device__card h2 { margin: 0 0 10px; color: var(--text-primary); }
.auth-device__lead { margin: 0 0 16px; color: var(--text-muted); font-size: 13px; }
.auth-device__code { font-size: 30px; font-weight: 800; letter-spacing: .22em; color: var(--accent); margin-bottom: 20px; }
.auth-device__hint { margin: 16px 0 0; color: var(--text-muted); font-size: 12px; }
</style>
