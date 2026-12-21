<script setup lang="ts">
import { computed } from 'vue'
import type { PublishPlan, PublishPlanGroup } from '@/api/types'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import DetailRow from '@/components/ui/DetailRow.vue'
import { DASH, formatNumber, formatUsdCost, quietZero } from '@/utils/format'
import { PREVIEW, PUBLICATION } from '@/utils/labels'

// The publish plan as a table (admin design §6.6 step 2, engine §12.2; B-102): one row per group of the result in the
// result's order, the step it starts from under the pipeline form's step name, and a total line. A zero is a grey dash
// (§5.12 rule 8); a column whose every value is zero is left out (LLM tokens only when a group has any). Under the table
// the estimated cost (or that a model's price is unknown) and the documents that are only re-keyed; a plan without groups
// shows that sentence alone. The result carries codes and numbers only; every word is in labels.ts. Nothing in the table
// is a link.
const props = defineProps<{ plan: PublishPlan }>()

type Measure = Exclude<keyof PublishPlanGroup, 'fromStage'>
const MEASURES: Measure[] = ['documents', 'parserPages', 'embeddingTokens', 'llmTokens', 'estimatedMinutes']

interface Row { key: string; fromStage: string; values: Record<Measure, number> }

const rows = computed<Row[]>(() =>
  props.plan.groups.map((g, i) => ({
    key: `${i}-${g.fromStage}`,
    fromStage: PREVIEW.stageLabel[g.fromStage] ?? g.fromStage,
    values: Object.fromEntries(MEASURES.map((m) => [m, g[m]])) as Record<Measure, number>,
  })),
)

/** The total line: each column's sum over the groups (the contract's top-level sums, for the documents without the re-keyed ones). */
const total = computed<Row>(() => ({
  key: 'total',
  fromStage: PUBLICATION.total,
  values: Object.fromEntries(MEASURES.map((m) => [m, props.plan.groups.reduce((sum, g) => sum + g[m], 0)])) as Record<Measure, number>,
}))

/** The measures with a value above zero in some group: the others' columns are left out. */
const measures = computed(() => MEASURES.filter((m) => total.value.values[m] > 0))
const columns = computed<Column[]>(() => [
  { key: 'fromStage', label: PUBLICATION.planColumns.fromStage },
  ...measures.value.map((m): Column => ({ key: m, label: PUBLICATION.planColumns[m], align: 'right' })),
])

function cell(measure: Measure, value: number): string {
  if (value === 0) return DASH
  return measure === 'estimatedMinutes' ? PUBLICATION.time(value) : formatNumber(value)
}

const rekeyed = computed(() => props.plan.rekeyedOnly > 0 ? PUBLICATION.rekeyed(formatNumber(props.plan.rekeyedOnly), props.plan.rekeyedOnly) : null)
</script>

<template>
  <div data-test="plan-table">
    <template v-if="plan.groups.length">
      <DataTable :columns="columns" :rows="rows" :row-key="(r) => r.key" :caption="PUBLICATION.planCaption" :foot-row="total">
        <template #cell-fromStage="{ row }">{{ row.fromStage }}</template>
        <template v-for="m in measures" :key="m" #[`cell-${m}`]="{ row }">
          <span :class="quietZero(row.values[m])">{{ cell(m, row.values[m]) }}</span>
        </template>
      </DataTable>
      <dl class="mt-3 grid gap-1">
        <DetailRow :label="PUBLICATION.estimatedCost">{{ plan.estimatedCostUnknown ? PUBLICATION.estimatedCostUnknown : formatUsdCost(plan.estimatedCostUsd ?? 0) }}</DetailRow>
      </dl>
      <p v-if="rekeyed" class="mt-2" data-test="rekeyed">{{ rekeyed }}</p>
    </template>
    <p v-else data-test="rekeyed">{{ rekeyed ?? PUBLICATION.nothingToDo }}</p>
  </div>
</template>
