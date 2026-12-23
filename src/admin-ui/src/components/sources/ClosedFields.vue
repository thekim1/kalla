<script setup lang="ts">
import type { SourceReaders } from '@/api/types'
import { type ClosedField, type ClosedForm, refusedReaders, todayInSweden } from '@/components/sources/closed'
import CheckField from '@/components/ui/CheckField.vue'
import TextField from '@/components/ui/TextField.vue'
import { CLOSED } from '@/utils/labels'
import { ERROR_MESSAGES } from '@/utils/messages'

// Who can read the pages of a website that isn't open to everyone, and the two confirmations, given once: on Add source and on
// the drawer that marks a source that exists. All three answers are shown; the two Källa can't follow say why at once, and
// the confirmations are not asked for then, since nothing can be saved.
defineProps<{ idPrefix: string; errors: Partial<Record<`closed.${ClosedField}`, string>> }>()
const form = defineModel<ClosedForm>({ required: true })
const READERS: SourceReaders[] = ['everyone', 'some', 'mixed']
</script>

<template>
  <div class="grid gap-5" data-test="closed-fields">
    <fieldset class="grid gap-2" :aria-describedby="errors['closed.readers'] ? `${idPrefix}-readers-error` : undefined">
      <legend class="mb-1 font-medium">{{ CLOSED.readersQuestion }}</legend>
      <label
        v-for="r in READERS" :key="r"
        class="flex cursor-pointer gap-3 rounded-card border border-border p-3 has-checked:bg-accent-soft has-checked:shadow-inset-selected"
      >
        <input
          :id="`${idPrefix}-readers-${r}`" v-model="form.readers" type="radio" :name="`${idPrefix}-readers`" :value="r" class="mt-1"
          :aria-describedby="refusedReaders(form.readers) && form.readers === r ? `${idPrefix}-readers-refused` : undefined"
        />
        <span class="font-medium">{{ CLOSED.readers[r] }}</span>
      </label>
      <p v-if="errors['closed.readers'] && !refusedReaders(form.readers)" :id="`${idPrefix}-readers-error`" class="text-small text-danger">{{ errors['closed.readers'] }}</p>
    </fieldset>
    <p v-if="refusedReaders(form.readers)" :id="`${idPrefix}-readers-refused`" role="alert" class="rounded-card border border-danger p-3 text-danger" data-test="readers-refused">
      {{ ERROR_MESSAGES[form.readers === 'some' ? 'closed_readers_some' : 'closed_readers_mixed'] }}
    </p>
    <fieldset v-else class="grid gap-3" data-test="closed-confirmations">
      <legend class="mb-1 font-medium">{{ CLOSED.confirmTitle }}</legend>
      <div>
        <CheckField
          :id="`${idPrefix}-everyone-gets`" v-model="form.everyoneGetsAnswers" :label="CLOSED.everyoneGets" :description="CLOSED.everyoneGetsHint"
          :describedby="errors['closed.everyoneGetsAnswers'] ? `${idPrefix}-everyone-gets-error` : undefined"
        />
        <p v-if="errors['closed.everyoneGetsAnswers']" :id="`${idPrefix}-everyone-gets-error`" class="ml-8 text-small text-danger">{{ errors['closed.everyoneGetsAnswers'] }}</p>
      </div>
      <div>
        <CheckField
          :id="`${idPrefix}-owner-agreed`" v-model="form.ownerAgreed" :label="CLOSED.ownerAgreed"
          :describedby="errors['closed.ownerAgreed'] ? `${idPrefix}-owner-agreed-error` : undefined"
        />
        <p v-if="errors['closed.ownerAgreed']" :id="`${idPrefix}-owner-agreed-error`" class="ml-8 text-small text-danger">{{ errors['closed.ownerAgreed'] }}</p>
      </div>
      <div class="ml-8 grid gap-4 sm:grid-cols-[1fr_auto]">
        <TextField
          :id="`${idPrefix}-agreed-by`" v-model="form.ownerAgreedBy" :label="CLOSED.agreedBy" :hint="CLOSED.agreedByHint" :error="errors['closed.ownerAgreedBy']"
        />
        <TextField
          :id="`${idPrefix}-agreed-on`" v-model="form.ownerAgreedOn" type="date" :label="CLOSED.agreedOn" :max="todayInSweden()" short :error="errors['closed.ownerAgreedOn']"
        />
      </div>
    </fieldset>
    <p v-if="!refusedReaders(form.readers)" class="rounded-card bg-sunken p-4" data-test="closed-stays">{{ CLOSED.stays }}</p>
  </div>
</template>
