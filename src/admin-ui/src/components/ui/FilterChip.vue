<script setup lang="ts">
import { computed, nextTick, ref, useId } from 'vue'
import { FILTERS } from '@/utils/labels'

export interface ChipOption {
  value: string
  label: string
}

/**
 * One filter of a filter row (layout rules in docs/admin-ui.md, rule 2): a chip whose name says the filter and its value
 * ("Rating: Thumbs down"), a native select inside it, so the keyboard and screen readers get a real list box. A set chip
 * is coloured and has an × of its own ("Remove the rating filter"); unset, it shows the `any` text. The × goes with
 * its own click, so focus moves to the chip's select, not to the body (WCAG 2.4.3). The focus ring goes round the
 * whole chip, not the select inside it, so it doesn't cut through the name. A native select is as wide as its longest
 * option, so the chip is capped at 20rem and a long value ends in "…".
 */
const props = defineProps<{ label: string; modelValue: string; options: ChipOption[]; any: string; unset?: string }>()
const emit = defineEmits<{ (e: 'update:modelValue', value: string): void }>()
const id = `chip-${useId()}`
/** The value that means "not filtered" (empty by default). */
const unsetValue = computed(() => props.unset ?? '')
const set = computed(() => props.modelValue !== unsetValue.value)
const select = ref<HTMLSelectElement | null>(null)
function remove(): void {
  emit('update:modelValue', unsetValue.value)
  void nextTick(() => select.value?.focus())
}
</script>

<template>
  <span
    class="inline-flex h-ctl min-w-0 max-w-[min(100%,20rem)] items-center rounded-full text-small max-md:h-11 has-[select:focus-visible]:outline-2 has-[select:focus-visible]:outline-offset-2 has-[select:focus-visible]:outline-(--focus) has-[select:focus-visible]:outline-solid"
    :class="set ? 'bg-accent-soft text-accent-ink shadow-inset-selected' : 'bg-surface text-fg shadow-inset-input'"
    :data-test="`chip-${label}`"
  >
    <label :for="id" class="shrink-0 cursor-pointer pl-3 font-medium">{{ label }}:</label>
    <select
      :id="id" ref="select" :value="modelValue" class="h-full min-w-0 cursor-pointer appearance-none truncate rounded-full bg-transparent focus-visible:outline-none py-0 pl-1 text-small"
      :class="set ? 'pr-1' : 'pr-3'" data-test="chip-select"
      @change="emit('update:modelValue', ($event.target as HTMLSelectElement).value)"
    >
      <option :value="unsetValue">{{ any }}</option>
      <option v-for="o in options" :key="o.value" :value="o.value">{{ o.label }}</option>
    </select>
    <button
      v-if="set" type="button" class="mr-1 grid size-7 shrink-0 place-items-center rounded-full hover:bg-hover focus-visible:-outline-offset-2 max-md:size-11"
      :aria-label="FILTERS.remove(label)" data-test="chip-remove" @click="remove"
    >
      <span aria-hidden="true">×</span>
    </button>
  </span>
</template>
