<script setup lang="ts">
import { computed, ref } from 'vue'
import { http } from '@/api/client'
import type { SiteProfileVersion } from '@/api/types'
import AsyncState from '@/components/ui/AsyncState.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import { useLoadable } from '@/stores/loadable'
import { actorText, formatDateTime, formatNumber, formatRatio } from '@/utils/format'
import { PLATFORM } from '@/utils/labels'

// A site profile's versions, newest first by number (admin design §5.8): how each was made and by whom, when it was put to
// use, a learned one's check and why it was not used at once, and the run it was learned after. The parent keys it by profile.
const props = defineProps<{ profileId: string }>()
const L = PLATFORM.siteProfiles.history
/** The actor of what the worker does by itself. */
const WORKER = 'system:worker'
const FIRST = 5

const versions = useLoadable<SiteProfileVersion[]>([])
const all = ref(false)
const load = () => versions.run(() => http.get<SiteProfileVersion[]>(`/api/site-profiles/${props.profileId}/versions`))
void load()

const shown = computed(() => (all.value ? versions.data.value : versions.data.value.slice(0, FIRST)).map((v) => ({
  ...v,
  made: made(v),
  applied: v.appliedAt
    ? v.appliedBy === WORKER ? L.appliedItself(formatDateTime(v.appliedAt)) : L.applied(formatDateTime(v.appliedAt), actorText(v.appliedBy, v.appliedByName))
    : null,
  figures: v.check
    ? L.figures(formatRatio(v.check.largestLoss), formatNumber(v.check.emptyPages), formatRatio(v.check.boilerplateBefore), formatRatio(v.check.boilerplateAfter))
    : null,
  why: v.reasons.map((r) => PLATFORM.siteProfiles.reasons[r] ?? r).join('; '),
})))

function made(v: SiteProfileVersion): string {
  const when = formatDateTime(v.createdAt)
  if (v.origin === 'learned') return L.made.learned(when)
  return v.origin === 'preset' ? L.made.preset(when) : L.made.manual(when, actorText(v.createdBy, v.createdByName))
}
</script>

<template>
  <section aria-labelledby="site-profile-history" data-test="site-profile-history">
    <h3 id="site-profile-history" class="mb-2 font-medium">{{ L.title }}</h3>
    <AsyncState :loading="versions.loading.value" :error="versions.error.value" :empty="versions.data.value.length === 0" :empty-text="L.empty" @retry="load">
      <ol class="grid gap-3">
        <li v-for="v in shown" :key="v.number" class="grid gap-0.5 border-b border-border pb-3 text-small last:border-b-0" data-test="site-profile-version">
          <p class="flex flex-wrap items-center gap-2 text-body">
            <span class="font-medium">{{ L.version(v.number) }}</span>
            <UiBadge :label="L.states[v.state] ?? v.state" :tone="v.state === 'applied' ? 'ok' : v.state === 'proposed' ? 'warn' : 'neutral'" />
          </p>
          <p>{{ v.made }}</p>
          <p v-if="v.learnedFromRunId">
            {{ L.run }}
            <RouterLink v-if="v.learnedFromRunStartedAt" :to="{ name: 'run', params: { id: v.learnedFromRunId } }" class="text-accent-ink underline">{{ L.runLink(formatDateTime(v.learnedFromRunStartedAt)) }}</RouterLink>
            <template v-else>{{ L.runGone }}</template>
          </p>
          <p v-if="v.applied">{{ v.applied }}</p>
          <p v-if="v.why">{{ L.reasons }}: {{ v.why }}</p>
          <template v-if="v.check">
            <p>{{ L.check(v.check.againstVersion, v.check.passed) }}</p>
            <p class="tabular text-fg-2">{{ v.figures }}</p>
          </template>
        </li>
      </ol>
      <UiButton v-if="!all && versions.data.value.length > FIRST" class="mt-3" size="sm" data-test="all-versions" @click="all = true">{{ L.showAll(versions.data.value.length) }}</UiButton>
    </AsyncState>
  </section>
</template>
