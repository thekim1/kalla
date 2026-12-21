<script setup lang="ts">
import { useId } from 'vue'

/**
 * `hideLabel` keeps the label for screen readers only (a row checkbox whose row already shows the name); `describedby` names
 * elements outside the field that describe the checkbox too (its `aria-describedby`).
 */
defineProps<{ label: string; description?: string; modelValue: boolean; disabled?: boolean; hideLabel?: boolean; describedby?: string }>()
defineEmits<{ (e: 'update:modelValue', value: boolean): void }>()
const id = useId()
</script>

<template>
  <label :for="`c-${id}`" class="flex cursor-pointer items-start gap-3 rounded-control p-1">
    <input
      :id="`c-${id}`"
      type="checkbox"
      class="mt-px"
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
