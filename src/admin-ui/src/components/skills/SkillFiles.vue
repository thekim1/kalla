<script setup lang="ts">
import { ref, useId } from 'vue'
import TextAreaField from '@/components/ui/TextAreaField.vue'
import TextField from '@/components/ui/TextField.vue'
import UiButton from '@/components/ui/UiButton.vue'
import { formatNumber } from '@/utils/format'
import { SKILL } from '@/utils/labels'
import { SKILL_LIMITS } from '@/utils/skills'

// A skill's files (tools design §3.2, §3.4): text files under references/ or assets/, each folded to its path and size; open,
// its path and content are fields, and Remove takes it out. The admin API checks paths, types and sizes on save.
export interface FileRow {
  path: string
  content: string
}
const props = defineProps<{ modelValue: FileRow[]; disabled?: boolean }>()
const emit = defineEmits<{ (e: 'update:modelValue', value: FileRow[]): void }>()
const uid = useId()
/** The open rows, by position: a new file opens, and typing never folds it (the panel's state is not its content's). */
const opened = ref(new Set<number>())
function onToggle(index: number, event: Event): void {
  const open = (event.target as HTMLDetailsElement).open
  if (open === opened.value.has(index)) return
  const next = new Set(opened.value)
  if (open) next.add(index)
  else next.delete(index)
  opened.value = next
}

function update(index: number, change: Partial<FileRow>): void {
  emit('update:modelValue', props.modelValue.map((f, i) => (i === index ? { ...f, ...change } : f)))
}

function add(): void {
  opened.value = new Set([...opened.value, props.modelValue.length])
  emit('update:modelValue', [...props.modelValue, { path: 'references/', content: '' }])
}

function remove(index: number): void {
  opened.value = new Set([...opened.value].filter((i) => i !== index).map((i) => (i > index ? i - 1 : i)))
  emit('update:modelValue', props.modelValue.filter((_, i) => i !== index))
}
</script>

<template>
  <fieldset class="grid gap-2" data-test="files">
    <legend class="mb-1 font-medium">{{ SKILL.files }}</legend>
    <p class="text-small text-fg-2">{{ SKILL.filesHint }}</p>
    <p v-if="modelValue.length === 0" class="text-fg-3">{{ SKILL.noFiles }}</p>
    <ul v-else class="grid gap-2">
      <li v-for="(file, i) in modelValue" :key="i" :data-test="`file-${i}`">
        <details class="rounded-card border border-border" :open="opened.has(i)" @toggle="onToggle(i, $event)">
          <summary class="flex cursor-pointer flex-wrap items-center gap-x-3 px-3 py-2.5">
            <span class="min-w-0 flex-1 font-mono">{{ file.path || SKILL.newFile }}</span>
            <span class="text-small text-fg-2 tabular">{{ SKILL.fileSize(formatNumber(file.content.length)) }}</span>
          </summary>
          <div class="grid gap-4 border-t border-border p-3">
            <TextField
              :id="`${uid}-path-${i}`" :model-value="file.path" class="max-w-sm" :label="SKILL.filePath" :hint="SKILL.filePathHint" :disabled="disabled"
              autocomplete="off" @update:model-value="update(i, { path: $event })"
            />
            <TextAreaField
              :id="`${uid}-content-${i}`" :model-value="file.content" :label="SKILL.fileContent" :rows="8" mono :disabled="disabled"
              @update:model-value="update(i, { content: $event })"
            />
            <div v-if="!disabled">
              <UiButton size="sm" variant="quiet" icon="delete" :data-test="`remove-file-${i}`" @click="remove(i)">{{ SKILL.removeFile(file.path) }}</UiButton>
            </div>
          </div>
        </details>
      </li>
    </ul>
    <div v-if="!disabled && modelValue.length < SKILL_LIMITS.files">
      <UiButton icon="add" data-test="add-file" @click="add">{{ SKILL.addFile }}</UiButton>
    </div>
  </fieldset>
</template>
