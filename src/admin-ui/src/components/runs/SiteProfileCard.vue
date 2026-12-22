<script setup lang="ts">
import { computed } from 'vue'
import type { MeasurePair, SiteProfileReportEntry } from '@/api/types'
import DetailRow from '@/components/ui/DetailRow.vue'
import UiCard from '@/components/ui/UiCard.vue'
import { DASH, formatDateTime, formatNumber, formatRatio } from '@/utils/format'
import { RUN_SITE_PROFILE } from '@/utils/labels'

// The run page's Site profile card (admin design §5.5.3): each website the run compared with its site profile, its three
// measures before and in the run, what changed, and what the run asked for with what is recorded about it. `profileIds` has
// a profile only for a platform admin, who alone can open it (Settings → Site profiles).
const props = defineProps<{ entries: SiteProfileReportEntry[]; profileIds: Record<string, string> }>()

/** Pages each side of a comparison needs (the worker's `SiteProfileRelearnTriggers.MinPages`): below it, no change is looked for. */
const MIN_PAGES = 5

const rows = computed(() => props.entries.map((e) => {
  // Without a page before the run, its zeros are no measurement.
  const pair = (p: MeasurePair | undefined, format: (n: number) => string) => (p ? `${e.baselinePages > 0 ? format(p.baseline) : DASH} → ${format(p.run)}` : DASH)
  const characters = (n: number) => formatNumber(Math.round(n))
  return {
    host: e.host,
    profileId: props.profileIds[e.host],
    emptyRootRate: pair(e.emptyRootRate, formatRatio),
    boilerplateShare: pair(e.boilerplateShare, formatRatio),
    textYield: RUN_SITE_PROFILE.yieldValue(pair(e.textYield, characters)),
    changes: changes(e),
    learned: learned(e),
  }
}))

function changes(e: SiteProfileReportEntry): string[] {
  const drop = e.drop ?? []
  if (drop.length === 0) return [e.pages < MIN_PAGES || e.baselinePages < MIN_PAGES ? RUN_SITE_PROFILE.tooFewPages(MIN_PAGES) : RUN_SITE_PROFILE.noChange]
  return drop.map((reason) => {
    if (reason === 'textYield') return e.textYield.run < e.textYield.baseline ? RUN_SITE_PROFILE.lessText : RUN_SITE_PROFILE.moreText
    return RUN_SITE_PROFILE.changeOf[reason] ?? reason
  })
}

/** What the run asked for and what is recorded about it, as sentences; never what may happen later. */
function learned(e: SiteProfileReportEntry): string[] {
  if (e.outcome) {
    const text = RUN_SITE_PROFILE.outcomes[e.outcome]
    if (!text) return [e.outcome]
    const version = typeof e.version === 'number' ? e.version : null
    if (e.outcome === 'applied' || e.outcome === 'proposed') return [text(RUN_SITE_PROFILE.newVersion(version))]
    if (e.outcome === 'rejectedBefore') return [text(version === null ? '' : RUN_SITE_PROFILE.rejectedAs(version))]
    // After a failure the version can be one an admin put to use during the learning: it did not stay.
    const inUse = e.outcome === 'failed' ? RUN_SITE_PROFILE.inUse : RUN_SITE_PROFILE.stayed
    return [text(version === null ? '' : inUse(version))]
  }
  if (e.relearn === 'enqueued') return [RUN_SITE_PROFILE.queued, RUN_SITE_PROFILE.noResult, RUN_SITE_PROFILE.sharedNote]
  if (e.relearn === 'scheduled') return [RUN_SITE_PROFILE.scheduled(e.relearnAfter ? formatDateTime(e.relearnAfter) : null), RUN_SITE_PROFILE.noResult, RUN_SITE_PROFILE.sharedNote]
  return [RUN_SITE_PROFILE.notAsked]
}
</script>

<template>
  <UiCard data-test="site-profiles">
    <h2 class="mb-1 font-medium">{{ RUN_SITE_PROFILE.title }}</h2>
    <p class="mb-3 text-small text-fg-2">{{ RUN_SITE_PROFILE.lead }}</p>
    <ul class="grid gap-5">
      <li v-for="r in rows" :key="r.host" data-test="site-profile-host">
        <h3 class="break-all font-mono text-small font-medium">{{ r.host }}</h3>
        <dl class="m-0">
          <DetailRow :label="RUN_SITE_PROFILE.emptyRootRate"><span class="tabular">{{ r.emptyRootRate }}</span></DetailRow>
          <DetailRow :label="RUN_SITE_PROFILE.boilerplateShare"><span class="tabular">{{ r.boilerplateShare }}</span></DetailRow>
          <DetailRow :label="RUN_SITE_PROFILE.textYield"><span class="tabular">{{ r.textYield }}</span></DetailRow>
          <DetailRow :label="RUN_SITE_PROFILE.change"><p v-for="c in r.changes" :key="c">{{ c }}</p></DetailRow>
          <DetailRow :label="RUN_SITE_PROFILE.learnedAgain">{{ r.learned.join(' ') }}</DetailRow>
        </dl>
        <RouterLink
          v-if="r.profileId" :to="{ name: 'platform-settings', params: { section: 'site-profiles' }, query: { open: r.profileId } }"
          class="mt-2 inline-flex items-center text-small text-accent-ink underline max-md:min-h-11" data-test="open-site-profile"
        >
          {{ RUN_SITE_PROFILE.openProfile(r.host) }}
        </RouterLink>
      </li>
    </ul>
  </UiCard>
</template>
