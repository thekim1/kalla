<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api } from '@/api'
import type { DocumentDetail } from '@/api/types'
import DetailRow from '@/components/ui/DetailRow.vue'
import InlineError from '@/components/ui/InlineError.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'
import { formatDateTime } from '@/utils/format'
import { COLLECTION, DOCUMENT, FILES } from '@/utils/labels'
import { jobMessage } from '@/utils/messages'
import { problemMessage } from '@/utils/problem'
import AttachmentList from './AttachmentList.vue'
import ParseQuality from './ParseQuality.vue'
import { documentRoute, outcomeText, outcomeTone } from './documents'

// A document's page (B-104), a panel over the knowledge base's Documents tab opened by `?document=` (a row's name, an
// e-mail's attachment, an attachment's e-mail): type, address or file name, whether it is searchable, its newest outcome,
// when it was fetched, its passages, and how its latest parses went (`ParseQuality`). An e-mail's attachment says "Attachment of <subject>", linking the e-mail; an e-mail
// lists its attachments with their outcomes, each linking its own page (connectors design §10). Nothing here removes,
// replaces or keeps a document: an attachment follows its e-mail, and an uploaded e-mail is changed on the Content tab.
const props = defineProps<{ collectionId: string; documentId: string | null }>()
const emit = defineEmits<{ (e: 'close'): void }>()

const document_ = ref<DocumentDetail | null>(null)
const loading = ref(false)
const error = ref<unknown>(null)
let request = 0

const title = computed(() => {
  const d = document_.value
  return d ? (d.title ?? d.displayName ?? d.url ?? DOCUMENT.fallbackTitle) : DOCUMENT.fallbackTitle
})
const passages = computed(() => document_.value?.chunkSets.find((s) => s.id === document_.value?.liveChunkSetId)?.chunkCount ?? 0)
/** In the search: the current set is live; a held set (personal data, or a rejected document) is not (processing §9.5). */
const searchable = computed(() => document_.value?.chunkSets.some((s) => s.id === document_.value?.liveChunkSetId && s.state === 'live') ?? false)
const latest = computed(() => document_.value?.runItems[0] ?? null)

async function load(id: string): Promise<void> {
  const mine = ++request
  loading.value = true
  error.value = null
  try {
    const loaded = await api.documents.get(id)
    if (mine === request) document_.value = loaded
  } catch (e) {
    if (mine === request) error.value = e
  } finally {
    if (mine === request) loading.value = false
  }
}

watch(
  () => props.documentId,
  (id) => {
    request++
    document_.value = null
    error.value = null
    loading.value = false
    if (id) void load(id)
  },
  { immediate: true },
)
</script>

<template>
  <UiDrawer :open="documentId !== null" :title="title" @update:open="!$event && emit('close')">
    <p v-if="loading" class="text-small text-fg-2" aria-live="polite">{{ DOCUMENT.loading }}</p>
    <InlineError v-else-if="error" :message="problemMessage(error)" />
    <template v-else-if="document_">
      <p v-if="document_.parentDocumentId" class="mb-1" data-test="attachment-of">
        {{ DOCUMENT.attachmentOf }}
        <RouterLink
          :to="documentRoute(collectionId, document_.parentDocumentId)" class="text-accent-ink underline" lang="sv"
          :aria-label="DOCUMENT.openEmail(document_.parentTitle ?? DOCUMENT.noSubject)" data-test="parent-link"
        >
          {{ document_.parentTitle ?? DOCUMENT.noSubject }}
        </RouterLink>
      </p>
      <p v-if="document_.parentDocumentId" class="mb-4 text-small text-fg-2" data-test="follows-email">{{ DOCUMENT.followsEmail }}</p>
      <dl class="m-0" data-test="document-details">
        <DetailRow v-if="document_.mediaType" :label="DOCUMENT.type"><span class="break-all">{{ document_.mediaType }}</span></DetailRow>
        <DetailRow v-if="document_.url" :label="DOCUMENT.address"><span class="break-all" data-test="document-url">{{ document_.url }}</span></DetailRow>
        <DetailRow v-else-if="document_.displayName" :label="DOCUMENT.fileName"><span class="break-all" lang="sv">{{ document_.displayName }}</span></DetailRow>
        <DetailRow :label="DOCUMENT.state">
          <UiBadge :tone="searchable ? 'ok' : 'neutral'" :label="searchable ? COLLECTION.live : COLLECTION.notLive" data-test="document-state" />
        </DetailRow>
        <DetailRow v-if="latest" :label="DOCUMENT.outcome">
          <span class="grid justify-items-start gap-1">
            <UiBadge :tone="outcomeTone(latest)" :label="outcomeText(latest)" />
            <span v-if="latest.reason" class="text-small text-fg-2">{{ jobMessage(latest.reason) }}</span>
          </span>
        </DetailRow>
        <DetailRow v-if="document_.fetchedAt" :label="DOCUMENT.fetched"><span class="tabular">{{ formatDateTime(document_.fetchedAt) }}</span></DetailRow>
        <DetailRow :label="DOCUMENT.passages">
          <span class="tabular">{{ passages === 0 ? FILES.details.noChunks : FILES.details.chunkCount(passages) }}</span>
        </DetailRow>
      </dl>
      <section v-if="document_.attachments.length" class="mt-5" data-test="document-attachments">
        <h3 class="mb-1 font-medium">{{ DOCUMENT.attachments }}</h3>
        <p class="mb-3 text-small text-fg-2">{{ DOCUMENT.attachmentsLead }}</p>
        <AttachmentList :attachments="document_.attachments" :collection-id="collectionId" :label="DOCUMENT.attachments" />
      </section>
      <ParseQuality :observations="document_.parseObservations" />
    </template>
  </UiDrawer>
</template>
