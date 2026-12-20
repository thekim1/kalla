<script setup lang="ts">
import { computed, inject } from 'vue'
import { routeLocationKey, routerKey } from 'vue-router'
import { usePageTab } from '@/composables/useAssistantContext'
import { helpLocation, helpPagePath } from '@/utils/help'
import { MENU } from '@/utils/labels'
import MenuButton, { type MenuItem } from './MenuButton.vue'

/**
 * A page's title, its description and its actions. The ⋯ menu on the right of the actions (layout rule 1) holds the page's
 * own rare actions (`menu`, a chosen one emitted as `select`) and, on every page with a handbook page, *Help*, which opens
 * that page (admin design §19.4): by the route's name, and on a page with tabs by `helpTab`, the tab it shows. *Help* goes
 * before the destructive items, so *Delete* stays last. Without a router (a component's unit test) there is no *Help*.
 * The same `helpTab` is the tab the admin assistant's page context sends (admin design §18.2), defaults included.
 */
const props = withDefaults(defineProps<{ title: string; description?: string; menu?: MenuItem[]; menuLabel?: string; helpTab?: string }>(), {
  description: undefined,
  menu: () => [],
  menuLabel: undefined,
  helpTab: undefined,
})
const emit = defineEmits<{ (e: 'select', key: string): void }>()

const HELP_KEY = 'help'
const router = inject(routerKey, null)
const route = inject(routeLocationKey, null)
usePageTab(() => route?.path, () => props.helpTab)
const helpPath = computed(() => (router && route ? helpPagePath(String(route.name ?? ''), props.helpTab) : null))
const items = computed<MenuItem[]>(() => {
  if (!helpPath.value) return props.menu
  const help: MenuItem = { key: HELP_KEY, label: MENU.help, icon: 'info' }
  const danger = props.menu.findIndex((i) => i.danger)
  return danger < 0 ? [...props.menu, help] : [...props.menu.slice(0, danger), help, ...props.menu.slice(danger)]
})

function onSelect(key: string): void {
  if (key === HELP_KEY && helpPath.value) void router?.push(helpLocation(helpPath.value))
  else emit('select', key)
}
</script>

<template>
  <header class="mb-8 flex flex-wrap items-end justify-between gap-6 max-md:mb-6">
    <div class="min-w-0">
      <h1 id="page-title" tabindex="-1" class="text-title-1 outline-none max-md:text-title-2">{{ title }}</h1>
      <p v-if="description || $slots.description" class="mt-1 text-fg-2"><slot name="description">{{ description }}</slot></p>
    </div>
    <div v-if="$slots.default || items.length" class="flex flex-wrap items-center gap-2">
      <slot />
      <MenuButton v-if="items.length" :label="menuLabel ?? MENU.more(title)" :items="items" data-test="page-menu" @select="onSelect" />
    </div>
  </header>
</template>
