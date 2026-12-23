<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api } from '@/api'
import type { Collection, Source } from '@/api/types'
import ClosedFields from '@/components/sources/ClosedFields.vue'
import { type ClosedForm, closedAnswers, closedErrors, closedFieldIds, newClosedForm, refusedReaders, todayInSweden } from '@/components/sources/closed'
import InlineError from '@/components/ui/InlineError.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'
import { useFormErrors } from '@/composables/useFormErrors'
import { CLOSED, COMMON } from '@/utils/labels'
import { ERROR_MESSAGES } from '@/utils/messages'

// Marks a source that exists as a website that isn't open to everyone (Manage). Its level and its knowledge base's must be Internal or
// higher first; the drawer says so before anything is filled in.
const props = defineProps<{ open: boolean; source: Source; collection: Collection | null }>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void; (e: 'saved', source: Source): void }>()
const answers = ref<ClosedForm>(newClosedForm())
const saving = ref(false)
const form = useFormErrors(closedFieldIds('close'))
const isPublic = computed(() => props.source.classification === 'public' || props.collection?.classification === 'public')

watch(() => props.open, (open) => {
  if (!open) return
  answers.value = newClosedForm()
  form.clear()
})

async function save(): Promise<void> {
  if (isPublic.value || refusedReaders(answers.value.readers) || !form.validate(closedErrors(answers.value, todayInSweden()))) return
  saving.value = true
  try {
    emit('saved', await api.sources.close(props.source.id, { closed: closedAnswers(answers.value), version: props.source.version }))
    emit('update:open', false)
  } catch (e) {
    form.applyServerError(e)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <UiDrawer :open="open" :title="CLOSED.markTitle" :subtitle="source.name" wide @update:open="emit('update:open', $event)">
    <p v-if="isPublic" role="alert" class="rounded-card border border-danger p-3 text-danger" data-test="closed-public">{{ ERROR_MESSAGES.closed_never_public }}</p>
    <form v-else id="source-close" class="grid gap-5" novalidate @submit.prevent="save">
      <p>{{ CLOSED.markLead }}</p>
      <ClosedFields v-model="answers" id-prefix="close" :errors="form.errors" />
      <InlineError v-if="form.formError.value" :message="form.formError.value" />
    </form>
    <template #footer>
      <UiButton v-if="!isPublic" variant="primary" type="submit" form="source-close" :loading="saving" :disabled="refusedReaders(answers.readers)" data-test="save-closed">{{ CLOSED.mark }}</UiButton>
      <UiButton variant="quiet" @click="emit('update:open', false)">{{ COMMON.cancel }}</UiButton>
    </template>
  </UiDrawer>
</template>
