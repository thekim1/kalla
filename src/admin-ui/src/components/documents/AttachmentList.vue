<script setup lang="ts">
import type { DocumentAttachment } from '@/api/types'
import UiBadge from '@/components/ui/UiBadge.vue'
import { DOCUMENT } from '@/utils/labels'
import { jobMessage } from '@/utils/messages'
import { attachmentName, documentRoute, outcomeText, outcomeTone } from './documents'

// An e-mail's attachments (B-104; connectors design §10): each with its name linking to its own document page, its outcome
// and the reason in plain words. No remove, replace or keep: an attachment follows its e-mail.
defineProps<{ attachments: DocumentAttachment[]; collectionId: string; label: string }>()
</script>

<template>
  <ul class="grid gap-2" :aria-label="label" data-test="attachments">
    <li v-for="a in attachments" :key="a.id" class="flex flex-wrap items-start justify-between gap-2 border-b border-border pb-2" :data-test="`attachment-${a.id}`">
      <span class="min-w-0 flex-1">
        <RouterLink
          :to="documentRoute(collectionId, a.id)" class="break-all text-accent-ink underline" lang="sv" :aria-label="DOCUMENT.openAttachment(attachmentName(a))"
          :data-test="`attachment-link-${a.id}`"
        >
          {{ attachmentName(a) }}
        </RouterLink>
        <span v-if="a.reason" class="block text-small text-fg-2" data-test="attachment-reason">{{ jobMessage(a.reason) }}</span>
      </span>
      <UiBadge :tone="outcomeTone(a)" :label="outcomeText(a)" data-test="attachment-outcome" />
    </li>
  </ul>
</template>
