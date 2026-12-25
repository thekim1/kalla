<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api } from '@/api'
import type { Source, StagePreviewResult } from '@/api/types'
import PreviewResult from '@/components/sources/PreviewResult.vue'
import InlineError from '@/components/ui/InlineError.vue'
import TextAreaField from '@/components/ui/TextAreaField.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'
import { useJobPoll } from '@/composables/useJobPoll'
import { APPROVAL, COMMON, SOURCE } from '@/utils/labels'
import { jobMessage } from '@/utils/messages'
import { problemMessage } from '@/utils/problem'

// A preview of an approved website that isn't open to everyone, for an administrator of its department: Add source has none for it,
// since nothing of it is fetched before the approval. Each preview, and each page of it that is opened, is in the audit log.
const props = defineProps<{ open: boolean; source: Source }>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void }>()
/** The worker previews at most 5 documents. */
const PREVIEW_URLS = 5
const preview = useJobPoll<StagePreviewResult>()
const urls = ref('')
const starting = ref(false)
const error = ref<string | null>(null)
const lines = computed(() => urls.value.split('\n').map((l) => l.trim()).filter(Boolean))
const invalid = computed(() => lines.value.length === 0 || lines.value.length > PREVIEW_URLS || lines.value.some((u) => !/^https?:\/\//.test(u)))
const tried = ref(false)
const result = computed(() => (preview.job.value?.state === 'succeeded' ? preview.job.value.result : null))
const problem = computed(() => error.value ?? (preview.error.value ? problemMessage(preview.error.value) : null)
  ?? (preview.job.value && preview.job.value.state !== 'succeeded' && preview.job.value.lastError ? jobMessage(preview.job.value.lastError) : null))

function reset(): void {
  preview.stop()
  preview.job.value = null
  error.value = null
  tried.value = false
}
watch(() => props.open, (open) => {
  reset()
  const settings = props.source.settings
  if (open) urls.value = ((settings.startUrls ?? settings.urls ?? []) as string[]).slice(0, PREVIEW_URLS).join('\n')
}, { immediate: true })

async function run(): Promise<void> {
  tried.value = true
  if (invalid.value) return
  reset()
  starting.value = true
  try {
    const started = await api.pipelines.preview(props.source.pipelineId, { collectionId: props.source.collectionId, sourceId: props.source.id, urls: lines.value })
    preview.start(started.jobId)
  } catch (e) {
    error.value = problemMessage(e)
  } finally {
    starting.value = false
  }
}
</script>

<template>
  <UiDrawer :open="open" :title="APPROVAL.check" :subtitle="source.name" wide @update:open="emit('update:open', $event)">
    <form id="source-check" class="grid gap-5" novalidate @submit.prevent="run">
      <p>{{ APPROVAL.checkLead }}</p>
      <TextAreaField id="check-urls" v-model="urls" :label="APPROVAL.checkAddresses" :hint="APPROVAL.checkHint" :error="tried && invalid ? APPROVAL.checkInvalid : undefined" mono />
      <section :aria-label="SOURCE.previewResult" aria-live="polite">
        <p v-if="preview.polling.value" class="text-small text-fg-2">{{ SOURCE.previewing }}</p>
        <InlineError v-if="problem" :message="problem" />
        <PreviewResult v-if="result && preview.job.value" :job-id="preview.job.value.id" :result="result" />
      </section>
    </form>
    <template #footer>
      <UiButton variant="primary" type="submit" form="source-check" :loading="starting || preview.polling.value" data-test="run-check">{{ SOURCE.preview }}</UiButton>
      <UiButton variant="quiet" @click="emit('update:open', false)">{{ COMMON.close }}</UiButton>
    </template>
  </UiDrawer>
</template>
