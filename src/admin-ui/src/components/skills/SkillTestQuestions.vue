<script setup lang="ts">
import { computed, useId } from 'vue'
import type { SkillEval } from '@/api/types'
import CheckField from '@/components/ui/CheckField.vue'
import TextAreaField from '@/components/ui/TextAreaField.vue'
import TextField from '@/components/ui/TextField.vue'
import UiButton from '@/components/ui/UiButton.vue'
import { SKILL } from '@/utils/labels'
import { countQuestions, SKILL_LIMITS } from '@/utils/skills'

// A skill's test questions (tools design §3.2, §3.4): `evals/evals.json`'s questions, each with its expected answer and
// whether the skill should answer it at all (`kalla.expect_skill: false` is a negative case). The other members of a
// question (assertions, expected documents and tools) are kept as loaded. The count says what publishing needs.
const props = defineProps<{ modelValue: SkillEval[]; disabled?: boolean }>()
const emit = defineEmits<{ (e: 'update:modelValue', value: SkillEval[]): void }>()
const uid = useId()
const count = computed(() => countQuestions(props.modelValue))
const enough = computed(() => count.value.total >= SKILL_LIMITS.questionsToPublish && count.value.negative >= 1)

function update(index: number, change: (q: SkillEval) => SkillEval): void {
  emit('update:modelValue', props.modelValue.map((q, i) => (i === index ? change(q) : q)))
}

function setExpected(index: number, text: string): void {
  update(index, (q) => {
    const next: SkillEval = { ...q, expected_output: text }
    if (!text) Reflect.deleteProperty(next, 'expected_output')
    return next
  })
}

function setNegative(index: number, negative: boolean): void {
  update(index, (q) => ({ ...q, kalla: { ...(q.kalla ?? {}), expect_skill: !negative } }))
}

function add(): void {
  const id = Math.max(0, ...props.modelValue.map((q) => q.id)) + 1
  emit('update:modelValue', [...props.modelValue, { id, prompt: '', kalla: { expect_skill: true } }])
}

function remove(index: number): void {
  emit('update:modelValue', props.modelValue.filter((_, i) => i !== index))
}
</script>

<template>
  <fieldset class="grid gap-2" data-test="questions">
    <legend class="mb-1 font-medium">{{ SKILL.questions }}</legend>
    <p class="text-small text-fg-2">{{ SKILL.questionsHint }}</p>
    <p class="text-small tabular" :class="enough ? 'text-fg-2' : 'text-warn'" data-test="questions-count">{{ SKILL.questionsCount(count.total, count.negative) }}</p>
    <p v-if="modelValue.length === 0" class="text-fg-3">{{ SKILL.noQuestions }}</p>
    <ol v-else class="grid gap-3">
      <li v-for="(q, i) in modelValue" :key="q.id" class="grid gap-3 rounded-card border border-border p-3" :data-test="`question-${i}`">
        <TextAreaField
          :id="`${uid}-prompt-${i}`" :model-value="q.prompt" :label="`${SKILL.question(i + 1)}: ${SKILL.prompt}`" :rows="2" :disabled="disabled"
          @update:model-value="update(i, (x) => ({ ...x, prompt: $event }))"
        />
        <TextField
          :id="`${uid}-expected-${i}`" :model-value="q.expected_output ?? ''" :label="SKILL.expected" :disabled="disabled || q.kalla?.expect_skill === false"
          @update:model-value="setExpected(i, $event)"
        />
        <CheckField
          :model-value="q.kalla?.expect_skill === false" :label="SKILL.negative" :disabled="disabled" :data-test="`negative-${i}`"
          @update:model-value="setNegative(i, $event)"
        />
        <div v-if="!disabled">
          <UiButton size="sm" variant="quiet" icon="delete" :data-test="`remove-question-${i}`" @click="remove(i)">{{ SKILL.removeQuestion(i + 1) }}</UiButton>
        </div>
      </li>
    </ol>
    <div v-if="!disabled"><UiButton icon="add" data-test="add-question" @click="add">{{ SKILL.addQuestion }}</UiButton></div>
  </fieldset>
</template>
