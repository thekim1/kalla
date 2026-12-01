<script setup lang="ts">
import { ref, watch } from 'vue'
import { api } from '@/api'
import type { Department } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { COMMON, OVERVIEW, SHELL } from '@/utils/labels'
import UiButton from '@/components/ui/UiButton.vue'
import UiDialog from '@/components/ui/UiDialog.vue'
import AccessDetails from './AccessDetails.vue'

/**
 * *Your access* from the user menu (B-112, as Fors #129): the same facts as Home's Your access (AccessDetails). The
 * department names are read once, the first time it opens, for a user with a Källa role; a failure leaves the codes.
 */
const props = defineProps<{ open: boolean }>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void }>()

const auth = useAuthStore()
const synced = ref<Department[] | null>(null)
let requested = false
watch(
  () => props.open,
  (open) => {
    if (!open || requested || !auth.hasAccess) return
    requested = true
    void api.organisation.departments().then((d) => (synced.value = d)).catch(() => undefined)
  },
  { immediate: true },
)
</script>

<template>
  <UiDialog :open="open" :title="OVERVIEW.access" :description="SHELL.accessDescription" data-test="access-dialog" @update:open="emit('update:open', $event)">
    <AccessDetails :synced="synced" />
    <template #actions>
      <UiButton data-test="access-close" @click="emit('update:open', false)">{{ COMMON.close }}</UiButton>
    </template>
  </UiDialog>
</template>
