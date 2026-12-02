<script setup lang="ts">
import { computed, watch } from 'vue'
import { RouterLink, useRoute } from 'vue-router'
import { api } from '@/api'
import type { HandbookIndex } from '@/api/types'
import { parseDocument, type DocumentBlock } from '@/components/assistant/markdown'
import HelpDocument from '@/components/help/HelpDocument.vue'
import PageBreadcrumb from '@/components/layout/PageBreadcrumb.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import UiCard from '@/components/ui/UiCard.vue'
import { useLoadable } from '@/stores/loadable'
import { HELP_ROUTE, helpContents, helpLocation, pagePathOf, stripFrontMatter } from '@/utils/help'
import { APP, HELP, PAGE } from '@/utils/labels'
import { HELP_MESSAGES } from '@/utils/messages'

/**
 * Help (admin design §19.4): `/help` lists the handbook's pages by group, `/help/<page>` shows one, from the bundle kalla-admin
 * serves (`/api/handbook`). A page has its title as the page heading, its sections in a table of contents (a labelled nav,
 * beside the text from 1,024 px and above it below), and the handbook's version at the foot. A deployment without the
 * bundle says that Help is not available there; an address that names no page says so, with the way to the contents.
 */
const route = useRoute()
const index = useLoadable<HandbookIndex | null>(null)
const page = useLoadable<string | null>(null)

const path = computed(() => pagePathOf(route.params.page))
const handbook = computed(() => (index.data.value?.available ? index.data.value : null))
const file = computed(() => (path.value ? (handbook.value?.files.find((f) => f.path === path.value && f.path.endsWith('.md')) ?? null) : null))
const contents = computed(() => helpContents(handbook.value?.files ?? []))

const blocks = computed<DocumentBlock[]>(() => (page.data.value === null ? [] : parseDocument(stripFrontMatter(page.data.value))))
// The page's own # heading is the page header's title; the body starts after it.
const titleBlock = computed(() => blocks.value.find((b) => b.t === 'heading' && b.level === 1) ?? null)
const body = computed(() => blocks.value.filter((b) => b !== titleBlock.value))
const title = computed(() => (titleBlock.value?.t === 'heading' ? titleBlock.value.text : (file.value?.title ?? PAGE.help.title)))
// The table of contents: the page's questions (its ## headings).
const sections = computed(() => body.value.flatMap((b) => (b.t === 'heading' && b.level === 2 ? [{ id: b.id, text: b.text }] : [])))

function loadIndex(): void {
  void index.run(() => api.handbook.index())
}

function loadPage(): void {
  const current = file.value
  page.data.value = null
  if (current) void page.run(async () => (await api.handbook.page(current.path)) ?? '')
}

watch(file, (next, previous) => {
  if (next?.path !== previous?.path) loadPage()
})
// The browser tab names the page once it has loaded, and again after the router has named Help on a move within it (a
// section of the same page).
const pageTitle = computed(() => (file.value && page.data.value !== null ? title.value : null))
watch([pageTitle, () => route.fullPath], ([t]) => {
  if (t) document.title = `${t} · ${APP.titleSuffix}`
})
// Started before the first render, so the view opens on its loading state.
loadIndex()
</script>

<template>
  <AsyncState :loading="index.loading.value" :error="index.error.value" :empty="!index.loaded.value" @retry="loadIndex">
    <template v-if="!handbook">
      <PageHeader :title="PAGE.help.title" />
      <p class="max-w-[680px] rounded-card bg-sunken p-5 text-fg-2" data-test="help-unavailable">{{ HELP_MESSAGES.unavailable }}</p>
    </template>

    <template v-else-if="!path">
      <PageHeader :title="PAGE.help.title" :description="PAGE.help.description" />
      <div class="grid gap-6 lg:grid-cols-2" data-test="help-contents">
        <UiCard v-for="g in contents" :key="g.group" :title="HELP.groups[g.group]" :heading-id="`help-group-${g.group}`">
          <ul class="m-0 grid list-none gap-0.5 p-0">
            <li v-for="f in g.files" :key="f.path">
              <RouterLink :to="helpLocation(f.path)" class="inline-flex min-h-6 items-center underline-offset-2 hover:underline max-md:min-h-11">{{ f.title ?? f.path }}</RouterLink>
            </li>
          </ul>
        </UiCard>
      </div>
    </template>

    <template v-else-if="!file">
      <PageBreadcrumb :items="[{ label: PAGE.help.title, to: { name: HELP_ROUTE } }]" />
      <PageHeader :title="PAGE.help.title" />
      <div class="max-w-[680px] rounded-card bg-sunken p-5 text-fg-2" data-test="help-unknown">
        <p>{{ HELP_MESSAGES.unknownPage }}</p>
        <RouterLink :to="{ name: HELP_ROUTE }" class="mt-2 inline-flex min-h-6 items-center underline underline-offset-2 max-md:min-h-11">{{ HELP.allPages }}</RouterLink>
      </div>
    </template>

    <template v-else>
      <PageBreadcrumb :items="[{ label: PAGE.help.title, to: { name: HELP_ROUTE } }]" />
      <AsyncState :loading="page.loading.value" :error="page.error.value" :empty="page.data.value === null" :busy-label="HELP.loadingPage" @retry="loadPage">
        <PageHeader :title="title" />
        <div class="grid gap-6 lg:grid-cols-[minmax(0,1fr)_240px] lg:items-start">
          <nav v-if="sections.length" aria-labelledby="help-toc-title" class="rounded-card bg-sunken p-4 lg:sticky lg:top-6 lg:order-2" data-test="help-toc">
            <h2 id="help-toc-title" class="mb-2 text-small font-semibold text-fg-2">{{ HELP.onThisPage }}</h2>
            <ul class="m-0 grid list-none gap-0.5 p-0 text-small">
              <li v-for="s in sections" :key="s.id">
                <RouterLink :to="helpLocation(file.path, s.id)" class="inline-flex min-h-6 items-center underline-offset-2 hover:underline max-md:min-h-11">{{ s.text }}</RouterLink>
              </li>
            </ul>
          </nav>
          <article class="min-w-0 max-w-[72ch]">
            <HelpDocument :blocks="body" :file="file" :files="handbook.files" />
          </article>
        </div>
      </AsyncState>
    </template>

    <footer v-if="handbook?.version" class="mt-10 border-t border-border pt-4 text-small text-fg-3" data-test="help-version">{{ HELP.version(handbook.version) }}</footer>
  </AsyncState>
</template>
