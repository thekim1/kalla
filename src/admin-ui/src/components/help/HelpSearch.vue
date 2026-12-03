<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { RouterLink, useRoute } from 'vue-router'
import { api } from '@/api'
import type { HelpSearchResult } from '@/api/types'
import InlineError from '@/components/ui/InlineError.vue'
import UiButton from '@/components/ui/UiButton.vue'
import { HELP } from '@/utils/labels'
import { HELP_MESSAGES } from '@/utils/messages'
import { problemMessage } from '@/utils/problem'

/**
 * Help's search box (admin design §19.4): the handbook's search without a model, on submit (Enter or the button), never per
 * keystroke. The words stay in this component: not in the address, not in browser storage, and the API takes them in a body.
 * The results are links to their sections (`/help/<page>#<section>`), each with the page's title, the section and a short excerpt;
 * the count is announced in a polite live region. A move to another page clears them.
 */
const route = useRoute()
const query = ref('')
const searching = ref(false)
const error = ref<unknown>(null)
const result = ref<HelpSearchResult | null>(null)
let latest = 0

const EXCERPT = 180

/** A section's text as a short plain excerpt: Markdown marks and links reduced to their words, cut at a word. */
function excerpt(text: string): string {
  const plain = text
    .replace(/!?\[([^\]]*)\]\([^)]*\)/g, '$1')
    .replace(/[`*_#>|]+/g, ' ')
    .replace(/\s+/g, ' ')
    .trim()
  if (plain.length <= EXCERPT) return plain
  const cut = plain.slice(0, EXCERPT)
  return `${cut.slice(0, Math.max(cut.lastIndexOf(' '), EXCERPT / 2)).trimEnd()}…`
}

const hits = computed(() => (result.value?.hits ?? []).map((h) => ({ ...h, excerpt: excerpt(h.text) })))
const status = computed(() => {
  if (searching.value) return HELP.searching
  if (!result.value) return ''
  return hits.value.length ? HELP.found(hits.value.length) : HELP_MESSAGES.noResults
})

async function submit(): Promise<void> {
  const q = query.value.trim()
  if (!q) return
  const mine = ++latest
  searching.value = true
  error.value = null
  try {
    const found = await api.handbook.search(q)
    if (mine === latest) result.value = found
  } catch (e) {
    if (mine === latest) {
      error.value = e
      result.value = null
    }
  } finally {
    if (mine === latest) searching.value = false
  }
}

watch(() => route.path, () => {
  latest++
  searching.value = false
  result.value = null
  error.value = null
})
</script>

<template>
  <div class="mb-6 max-w-[680px]" data-test="help-search">
    <form role="search" :aria-label="HELP.searchLabel" class="flex items-end gap-2" @submit.prevent="submit">
      <div class="min-w-0 flex-1">
        <label for="help-search-q" class="mb-1 block text-small font-medium text-fg-2">{{ HELP.searchLabel }}</label>
        <input
          id="help-search-q"
          v-model="query"
          type="search"
          name="help-search"
          autocomplete="off"
          enterkeyhint="search"
          maxlength="200"
          class="field-input"
          data-test="help-search-input"
        />
      </div>
      <UiButton type="submit" icon="search" :loading="searching" class="max-md:h-11" data-test="help-search-submit">{{ HELP.search }}</UiButton>
    </form>
    <p class="sr-only" role="status" aria-live="polite" data-test="help-search-status">{{ status }}</p>
    <InlineError v-if="error" :message="problemMessage(error)" class="mt-3" data-test="help-search-error" />
    <section v-else-if="result" class="mt-4" aria-labelledby="help-search-results" data-test="help-search-results">
      <h2 id="help-search-results" class="mb-2 text-heading">{{ HELP.results }}</h2>
      <p v-if="!hits.length" class="text-fg-2" data-test="help-search-empty">{{ HELP_MESSAGES.noResults }}</p>
      <template v-else>
        <p v-if="!result.found" class="mb-2 text-small text-fg-2" data-test="help-search-weak">{{ HELP_MESSAGES.weakResults }}</p>
        <ul class="m-0 grid list-none gap-3 p-0">
          <li v-for="(h, i) in hits" :key="`${h.route}-${i}`" class="rounded-card bg-sunken p-3">
            <RouterLink :to="h.route" class="font-medium underline underline-offset-2">
              {{ h.title === h.section ? h.title : `${h.title}: ${h.section}` }}
            </RouterLink>
            <p class="mt-1 text-small text-fg-2">{{ h.excerpt }}</p>
          </li>
        </ul>
      </template>
    </section>
  </div>
</template>
