<script lang="ts">
import type { AdminAssistantEntityType } from '@/api/types'
import { ADMIN_ASSISTANT } from '@/utils/labels'

/**
 * At most four starter prompts (admin design §18.9), each answerable with §18.4's tools: the page's own two first on an
 * assistant's or a knowledge base's page, then *What needs attention today?*, then with `Manage` the one that fits the
 * page: who can use the assistant on an assistant's page (its audiences answer that; the access check itself needs a
 * user id, which only the user can give), the costs elsewhere.
 */
export function starterPrompts(entityType: AdminAssistantEntityType | undefined, canManage: boolean): string[] {
  const s = ADMIN_ASSISTANT.starters
  if (entityType === 'assistant') return [s.reviewInstructions, s.failsToAnswer, s.attention, ...(canManage ? [s.whoCanUse] : [])]
  if (entityType === 'collection') return [s.failedDocuments, s.pausedSources, s.attention, ...(canManage ? [s.costs] : [])]
  return [s.attention, ...(canManage ? [s.costs] : [])]
}
</script>

<script setup lang="ts">
import { computed } from 'vue'
import AppIcon from '@/components/ui/AppIcon.vue'
import { useAuthStore } from '@/stores/auth'

/** The empty transcript: one plain sentence and the starter prompts as quiet rows; choosing one asks it. */
const props = withDefaults(defineProps<{ entityType?: AdminAssistantEntityType; touch?: boolean }>(), { entityType: undefined, touch: false })
const emit = defineEmits<{ (e: 'ask', question: string): void }>()
const auth = useAuthStore()
const prompts = computed(() => starterPrompts(props.entityType, auth.can('manage')))
</script>

<template>
  <div class="grid gap-3" data-test="assistant-starters">
    <p class="text-fg-2">{{ ADMIN_ASSISTANT.empty }}</p>
    <ul :aria-label="ADMIN_ASSISTANT.startersLabel" class="-mx-2 grid gap-0.5">
      <li v-for="prompt in prompts" :key="prompt">
        <button
          type="button"
          class="flex w-full items-center gap-2.5 rounded-control px-2 py-1.5 text-left text-fg-2 hover:bg-hover hover:text-fg"
          :class="touch ? 'min-h-11' : 'min-h-ctl'"
          data-test="assistant-starter"
          @click="emit('ask', prompt)"
        >
          <AppIcon name="arrow_forward" :size="16" class="text-fg-3" />
          <span class="min-w-0 flex-1">{{ prompt }}</span>
        </button>
      </li>
    </ul>
  </div>
</template>
