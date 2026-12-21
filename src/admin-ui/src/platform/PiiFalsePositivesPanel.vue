<script setup lang="ts">
import { computed, onMounted } from 'vue'
import { api } from '@/api'
import type { PiiFalsePositives } from '@/api/types'
import AsyncState from '@/components/ui/AsyncState.vue'
import UiCard from '@/components/ui/UiCard.vue'
import { documentRoute } from '@/components/documents/documents'
import { useLoadable } from '@/stores/loadable'
import { formatDate } from '@/utils/format'
import { PII_FALSE_POSITIVES as L, PII_RULES } from '@/utils/labels'
import { PII_FALSE_POSITIVE_MESSAGES as M } from '@/utils/messages'

// Settings → Personal data, below the flag rules (admin design §5.10; processing §9.5): per type, the documents a person
// marked as a false positive in the last 90 days, each with a link to its page and its source. A report for whoever tunes
// the rules: nothing here changes them. The Settings page is the platform admins' only, as the endpoint is.
const report = useLoadable<PiiFalsePositives | null>(null)
const load = () => report.run(() => api.piiFalsePositives())
onMounted(load)

const types = computed(() => report.data.value?.types ?? [])
const typeName = (type: string) => PII_RULES.types[type] ?? type
const documentName = (d: PiiFalsePositives['types'][number]['documents'][number]) => d.title ?? d.displayName ?? d.url ?? d.documentId
</script>

<template>
  <UiCard :title="L.title" heading-id="pii-false-positives-title" class="mt-8" data-test="pii-false-positives">
    <p class="mb-4 text-small text-fg-2">{{ M.explanation }}</p>
    <AsyncState :loading="report.loading.value" :error="report.error.value" :empty="!report.data.value" @retry="load()">
      <p v-if="types.length === 0" class="text-small text-fg-2" data-test="pii-false-positives-empty">{{ M.empty }}</p>
      <div v-else class="grid gap-6">
        <section v-for="t in types" :key="t.type" :aria-labelledby="`pii-fp-${t.type}`" :data-test="`pii-fp-${t.type}`">
          <h3 :id="`pii-fp-${t.type}`" class="mb-2 flex flex-wrap items-baseline gap-x-3 font-medium">
            <span>{{ typeName(t.type) }}</span>
            <span class="text-small font-normal text-fg-3 tabular" data-test="pii-fp-count">{{ L.count(t.count) }}</span>
          </h3>
          <ul class="grid gap-2" :aria-label="L.caption(typeName(t.type))">
            <li v-for="d in t.documents" :key="d.documentId" class="border-t border-border pt-2" data-test="pii-fp-document">
              <RouterLink :to="documentRoute(d.collectionId, d.documentId)" class="inline-flex min-h-6 items-center break-words text-accent-ink underline max-md:min-h-11" data-test="pii-fp-link">
                {{ documentName(d) }}
              </RouterLink>
              <p class="flex flex-wrap items-center gap-x-3 text-small text-fg-3">
                <RouterLink :to="{ name: 'source', params: { id: d.sourceId } }" class="inline-flex min-h-6 items-center break-words underline max-md:min-h-11" data-test="pii-fp-source">
                  {{ d.collectionName }} · {{ d.sourceName }}
                </RouterLink>
                <span>{{ L.decided(formatDate(d.decidedAt)) }}</span>
              </p>
            </li>
          </ul>
          <p v-if="t.count > t.documents.length" class="mt-2 text-small text-fg-3" data-test="pii-fp-more">{{ L.more(t.documents.length, t.count) }}</p>
        </section>
      </div>
    </AsyncState>
  </UiCard>
</template>
