<script setup lang="ts">
import { useUiPreferences } from "@/composables/useUiPreferences";

useUiPreferences();
</script>

<template>
  <router-view />
</template>
