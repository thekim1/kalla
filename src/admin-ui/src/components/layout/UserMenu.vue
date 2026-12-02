<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import type { Role } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { isTheme, THEMES, useUiStore } from '@/stores/ui'
import { initials } from '@/utils/format'
import { HELP_ROUTE } from '@/utils/help'
import { OVERVIEW, PAGE, ROLE_LABEL, SHELL, THEME_LABEL } from '@/utils/labels'
import AppIcon from '@/components/ui/AppIcon.vue'
import MenuButton, { type MenuItem } from '@/components/ui/MenuButton.vue'
import AccessDialog from './AccessDialog.vue'

/**
 * The user card at the bottom of the side menu (and of the phone's Menu sheet) as a menu button (B-112, as Fors #129;
 * admin design §5.2): the theme, *Your access* and *Sign out*, everything about the person in one place, and *Help*, the
 * handbook's contents (admin design §19.4; user, 2026-12-02). On a phone the menu is a bottom sheet (MenuButton).
 */
const props = withDefaults(defineProps<{ signingOut?: boolean; place?: 'sidebar' | 'sheet' }>(), { signingOut: false, place: 'sidebar' })
const emit = defineEmits<{ (e: 'sign-out'): void }>()

const auth = useAuthStore()
const ui = useUiStore()
const router = useRouter()
const accessOpen = ref(false)

const name = computed(() => auth.user?.name ?? auth.user?.email ?? '')
/** The first rag-* role, under the user's name. */
const role = computed(() => auth.roles.map((r) => ROLE_LABEL[r as Role]).find(Boolean) ?? SHELL.noRole)

const items = computed<MenuItem[]>(() => [
  ...THEMES.map((t) => ({ key: t, label: THEME_LABEL[t], group: SHELL.theme, checked: ui.theme === t })),
  { key: 'access', label: OVERVIEW.access, icon: 'badge' },
  { key: 'help', label: PAGE.help.title, icon: 'info' },
  { key: 'sign-out', label: SHELL.signOut, icon: 'logout', disabled: props.signingOut },
])

function onSelect(key: string): void {
  if (isTheme(key)) ui.setTheme(key)
  else if (key === 'access') accessOpen.value = true
  else if (key === 'help') void router.push({ name: HELP_ROUTE })
  else if (key === 'sign-out') emit('sign-out')
}
</script>

<template>
  <MenuButton
    :label="SHELL.accountMenu"
    :items="items"
    align="start"
    :button-class="
      place === 'sidebar'
        ? 'flex w-full items-center gap-2.5 rounded-[12px] bg-surface p-2 text-left shadow-1 hover:bg-surface-2 max-lg:justify-center max-lg:px-1'
        : 'flex w-full items-center gap-3 rounded-[12px] bg-surface p-2.5 text-left shadow-1 hover:bg-surface-2'
    "
    class="w-full"
    data-test="user-menu"
    @select="onSelect"
  >
    <span
      class="flex shrink-0 items-center justify-center rounded-full bg-accent-soft text-caption font-semibold text-accent-ink"
      :class="place === 'sidebar' ? 'size-8' : 'size-9'"
      aria-hidden="true"
    >{{ initials(name || '?') }}</span>
    <span class="min-w-0 flex-1" :class="place === 'sidebar' ? 'leading-4 max-lg:sr-only' : 'leading-5'">
      <span class="block truncate font-medium text-fg" :class="place === 'sidebar' ? 'text-[13px]' : 'text-body'" lang="sv">{{ name }}</span>
      <span class="block truncate text-caption text-fg-3">{{ role }}<span class="sr-only">{{ SHELL.accountMenuHint }}</span></span>
    </span>
    <AppIcon name="unfold_more" class="shrink-0 text-fg-3" :class="{ 'max-lg:hidden': place === 'sidebar' }" />
  </MenuButton>
  <AccessDialog v-model:open="accessOpen" />
</template>
