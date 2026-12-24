<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api } from '@/api'
import type { Source, SourceApprovalReview } from '@/api/types'
import { todayInSweden } from '@/components/sources/closed'
import AsyncState from '@/components/ui/AsyncState.vue'
import CheckField from '@/components/ui/CheckField.vue'
import DetailRow from '@/components/ui/DetailRow.vue'
import InlineError from '@/components/ui/InlineError.vue'
import TextField from '@/components/ui/TextField.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'
import { useFormErrors } from '@/composables/useFormErrors'
import { useLoadable } from '@/stores/loadable'
import { formatDate, formatNumber } from '@/utils/format'
import { APPROVAL, CLOSED, COMMON } from '@/utils/labels'
import { isApiError } from '@/api/client'

// What a platform administrator approves for 12 months: the websites, how Källa is let in, who can read the pages and the owner's
// consent, which is given again at each renewal. The sources that would stop fetching a website are listed first, those whose knowledge
// base is Public before the others, since that content is public already; approving then takes a confirmation of its own.
const props = defineProps<{ open: boolean; source: Source }>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void; (e: 'saved', source: Source): void; (e: 'conflict'): void }>()
const review = useLoadable<SourceApprovalReview | null>(null)
const checked = ref(false)
const stop = ref(false)
const agreedBy = ref('')
const agreedOn = ref('')
const saving = ref(false)
const form = useFormErrors({ checked: 'approve-checked', conflictToken: 'approve-stop', ownerAgreedBy: 'approve-agreed-by', ownerAgreedOn: 'approve-agreed-on' })
const conflicts = computed(() => review.data.value?.conflicts ?? [])
const publicOnes = computed(() => conflicts.value.filter((c) => c.public))
const others = computed(() => conflicts.value.filter((c) => !c.public))

async function load(): Promise<void> {
  await review.run(() => api.sources.approval(props.source.id))
}
watch(() => props.open, (open) => {
  if (!open) return
  checked.value = false
  stop.value = false
  agreedBy.value = props.source.closed?.ownerAgreedBy ?? ''
  agreedOn.value = props.source.closed?.ownerAgreedOn ?? ''
  review.data.value = null
  form.clear()
  void load()
}, { immediate: true })

async function save(): Promise<void> {
  const current = review.data.value
  if (!current || !form.validate({
    ownerAgreedBy: !agreedBy.value.trim() && CLOSED.agreedByRequired,
    ownerAgreedOn: (!/^\d{4}-\d{2}-\d{2}$/.test(agreedOn.value) || agreedOn.value > todayInSweden()) && CLOSED.agreedOnRequired,
    conflictToken: conflicts.value.length > 0 && !stop.value && CLOSED.confirmRequired,
    checked: !checked.value && CLOSED.confirmRequired,
  })) return
  saving.value = true
  try {
    emit('saved', await api.sources.approve(props.source.id, {
      version: current.version, checked: true, ownerAgreedBy: agreedBy.value.trim(), ownerAgreedOn: agreedOn.value, conflictToken: current.conflictToken,
    }))
    emit('update:open', false)
  } catch (e) {
    form.applyServerError(e)
    // The source, or who fetches its websites, is another now: what is approved is read again, and confirmed again.
    if (isApiError(e) && (e.problem?.code === 'host_in_use' || e.problem?.code === 'concurrent_change')) {
      stop.value = false
      checked.value = false
      if (e.problem.code === 'concurrent_change') emit('conflict')
      await load()
    }
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <UiDrawer :open="open" :title="APPROVAL.approveTitle" :subtitle="source.name" wide @update:open="emit('update:open', $event)">
    <AsyncState :loading="review.loading.value && !review.data.value" :error="review.error.value" @retry="load">
      <form v-if="review.data.value" id="source-approve" class="grid gap-5" novalidate @submit.prevent="save">
        <p>{{ APPROVAL.approveLead(formatDate(review.data.value.until)) }}</p>
        <dl class="m-0">
          <DetailRow :label="APPROVAL.hosts"><span class="font-mono text-small" data-test="review-hosts">{{ review.data.value.hosts.join(', ') }}</span></DetailRow>
          <DetailRow v-if="review.data.value.newHosts.length && source.closed?.approval.approvedAt" :label="APPROVAL.newHosts">
            <span class="font-mono text-small" data-test="review-new-hosts">{{ review.data.value.newHosts.join(', ') }}</span>
          </DetailRow>
          <DetailRow :label="APPROVAL.method">{{ APPROVAL.methods[review.data.value.method] ?? review.data.value.method }}</DetailRow>
          <DetailRow :label="CLOSED.readersTitle">{{ CLOSED.readers[review.data.value.readers] }}</DetailRow>
        </dl>
        <section v-if="publicOnes.length" role="alert" class="rounded-card border border-danger p-4" data-test="conflicts-public">
          <p class="font-medium text-danger">{{ APPROVAL.publicTitle }}</p>
          <ul class="mt-2 grid gap-1">
            <li v-for="c in publicOnes" :key="`${c.sourceId}:${c.host}`">{{ APPROVAL.publicConflict(c.host, c.collectionName, c.departmentName, formatNumber(c.pages), c.pages) }}</li>
          </ul>
          <p class="mt-2">{{ APPROVAL.publicHint }}</p>
        </section>
        <section v-if="conflicts.length" class="rounded-card border border-warn p-4" data-test="conflicts">
          <p class="font-medium">{{ APPROVAL.conflictsTitle }}</p>
          <ul class="mt-2 grid gap-1">
            <li v-for="c in [...publicOnes, ...others]" :key="`${c.sourceId}:${c.host}`">{{ APPROVAL.conflict(c.host, c.sourceName, c.collectionName, c.departmentName) }}</li>
          </ul>
          <p class="mt-2 text-small text-fg-2">{{ APPROVAL.conflictsHint }}</p>
          <CheckField
            id="approve-stop" v-model="stop" class="mt-3" :label="APPROVAL.conflictsConfirm" :describedby="form.errors.conflictToken ? 'approve-stop-error' : undefined"
          />
          <p v-if="form.errors.conflictToken" id="approve-stop-error" class="ml-8 text-small text-danger">{{ form.errors.conflictToken }}</p>
        </section>
        <fieldset class="grid gap-3">
          <legend class="mb-1 font-medium">{{ CLOSED.owner }}</legend>
          <div class="grid gap-4 sm:grid-cols-[1fr_auto]">
            <TextField id="approve-agreed-by" v-model="agreedBy" :label="CLOSED.agreedBy" :hint="CLOSED.agreedByHint" :error="form.errors.ownerAgreedBy" />
            <TextField id="approve-agreed-on" v-model="agreedOn" type="date" :label="CLOSED.agreedOn" :max="todayInSweden()" short :error="form.errors.ownerAgreedOn" />
          </div>
        </fieldset>
        <div>
          <CheckField id="approve-checked" v-model="checked" :label="APPROVAL.checked" :describedby="form.errors.checked ? 'approve-checked-error' : undefined" />
          <p v-if="form.errors.checked" id="approve-checked-error" class="ml-8 text-small text-danger">{{ form.errors.checked }}</p>
        </div>
        <p v-if="review.data.value.own" class="rounded-card bg-sunken p-4" data-test="review-own">{{ APPROVAL.ownHint }}</p>
        <InlineError v-if="form.formError.value" :message="form.formError.value" />
      </form>
    </AsyncState>
    <template #footer>
      <UiButton variant="primary" type="submit" form="source-approve" :loading="saving" :disabled="!review.data.value" data-test="save-approval">{{ APPROVAL.approveAction }}</UiButton>
      <UiButton variant="quiet" @click="emit('update:open', false)">{{ COMMON.cancel }}</UiButton>
    </template>
  </UiDrawer>
</template>
