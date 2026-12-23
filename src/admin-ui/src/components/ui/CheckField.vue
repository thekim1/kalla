<script setup lang="ts">
import { computed, useId } from 'vue'

/**
 * `hideLabel` keeps the label for screen readers only (a row checkbox whose row already shows the name); `describedby` names
 * elements outside the field that describe the checkbox too (its `aria-describedby`). `id` is the checkbox's own, for a form
 * that moves the focus to its first error.
 */
const props = defineProps<{ id?: string; label: string; description?: string; modelValue: boolean; disabled?: boolean; hideLabel?: boolean; describedby?: string }>()
defineEmits<{ (e: 'update:modelValue', value: boolean): void }>()
const own = useId()
const inputId = computed(() => props.id ?? `c-${own}`)
</script>

<template>
  <label :for="inputId" class="flex cursor-pointer items-start gap-3 rounded-control p-1">
    <input
      :id="inputId"
      type="checkbox"
      class="mt-px shrink-0"
      :checked="modelValue"
      :disabled="disabled"
      :aria-describedby="describedby"
      @change="$emit('update:modelValue', ($event.target as HTMLInputElement).checked)"
    />
    <span class="flex flex-col" :class="{ 'sr-only': hideLabel }">
      <span class="font-medium">{{ label }}</span>
      <span v-if="description" class="text-small text-fg-3">{{ description }}</span>
    </span>
  </label>
</template>
