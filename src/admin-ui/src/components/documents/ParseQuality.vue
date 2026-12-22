<script setup lang="ts">
import { computed } from 'vue'
import type { ParseObservation } from '@/api/types'
import AppIcon from '@/components/ui/AppIcon.vue'
import DetailRow from '@/components/ui/DetailRow.vue'
import { formatDateTime, formatNumber, formatRatio } from '@/utils/format'
import { DOCUMENT } from '@/utils/labels'
import { methodLines, methodText, ruleText } from './documents'

// How a document was read (processing §3.5, admin design §4.5): the latest parse with its method and page shares, rule, score,
// OCR confidence, tables and empty pages, the older ones behind a disclosure. A fact that does not apply is left out: a web
// page has no rule, no pages and no OCR.
const props = defineProps<{ observations: ParseObservation[] }>()

const L = DOCUMENT.parseQuality
const latest = computed(() => props.observations[0] ?? null)
const older = computed(() => props.observations.slice(1))
const metric = (name: string): number | undefined => latest.value?.metrics[name]
</script>

<template>
  <section class="mt-5" data-test="parse-quality">
    <h3 class="mb-1 font-medium">{{ L.title }}</h3>
    <p v-if="!latest" class="text-small text-fg-2" data-test="parse-none">{{ L.none }}</p>
    <template v-else>
      <p class="mb-1 text-small text-fg-2">{{ L.lead }}</p>
      <dl class="m-0" data-test="parse-latest">
        <DetailRow :label="L.observed"><span class="tabular">{{ formatDateTime(latest.observedAt) }}</span></DetailRow>
        <DetailRow :label="L.method">
          <span class="grid gap-0.5" data-test="parse-method"><span v-for="line in methodLines(latest)" :key="line">{{ line }}</span></span>
        </DetailRow>
        <DetailRow v-if="latest.parseRule" :label="L.rule"><span data-test="parse-rule">{{ ruleText(latest.parseRule) }}</span></DetailRow>
        <DetailRow :label="L.score">
          <span class="grid gap-0.5">
            <span class="tabular" data-test="parse-score">{{ formatRatio(latest.score) }}</span>
            <span class="text-small text-fg-2" data-test="parse-score-hint">{{ L.scoreHint }}</span>
          </span>
        </DetailRow>
        <DetailRow v-if="metric('ocrConfidence') !== undefined" :label="L.ocrConfidence">
          <span class="tabular" data-test="parse-ocr">{{ formatRatio(metric('ocrConfidence')) }}</span>
        </DetailRow>
        <DetailRow v-if="metric('tables') !== undefined" :label="L.tables">
          <span class="tabular" data-test="parse-tables">{{ formatNumber(metric('tables')) }}</span>
        </DetailRow>
        <DetailRow v-if="metric('emptyPageRatio') !== undefined" :label="L.emptyPages">
          <span class="tabular" data-test="parse-empty">{{ formatRatio(metric('emptyPageRatio')) }}</span>
        </DetailRow>
      </dl>
      <details v-if="older.length" class="group mt-3 text-small" data-test="parse-older">
        <summary class="inline-flex min-h-6 cursor-pointer list-none items-center gap-1 rounded-control pr-1 text-fg-2 hover:text-fg [&::-webkit-details-marker]:hidden">
          <AppIcon name="chevron_right" :size="16" class="group-open:rotate-90" />{{ L.older(older.length) }}
        </summary>
        <ul class="mt-1 grid gap-2 pl-5">
          <li v-for="(o, i) in older" :key="i" class="grid min-w-0 gap-0.5 break-words">
            <span class="tabular">{{ formatDateTime(o.observedAt) }} · {{ L.olderScore(formatRatio(o.score)) }}</span>
            <span class="text-fg-2">{{ methodText(o.strategy) }}{{ o.parseRule ? ` · ${ruleText(o.parseRule)}` : '' }}</span>
          </li>
        </ul>
      </details>
    </template>
  </section>
</template>
