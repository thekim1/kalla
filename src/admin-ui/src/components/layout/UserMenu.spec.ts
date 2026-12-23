import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import { routes } from '@/router'
import { api } from '@/api'
import type { BffUser } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { THEME_STORAGE_KEY, useUiStore } from '@/stores/ui'
import { bffUser, department } from '@/test/fixtures'
import { openMenu } from '@/test/helpers'
import { eventually } from '@/test/eventually'
import AppShell from './AppShell.vue'
import UserMenu from './UserMenu.vue'

// The user menu from the side menu's user card (B-112, as Fors #129; admin design §5.2).

function phone(on: boolean): void {
  vi.stubGlobal('matchMedia', (query: string) => ({ matches: on && query.includes('max-width'), addEventListener: () => undefined, removeEventListener: () => undefined }))
}

function signIn(user: Partial<BffUser> = {}): void {
  useAuthStore().user = bffUser({
    roles: ['rag-department-admin', 'rag-editor'],
    departmentCodes: ['1000', '3000'],
    departmentSources: [{ code: '1000', source: 'claim' }, { code: '3000', source: 'group' }],
    ...user,
  })
  useAuthStore().status = 'authenticated'
}

const card = (wrapper: ReturnType<typeof mount>) => wrapper.get('[data-test=user-menu] [data-test=menu-button]')
const text = () => document.activeElement?.textContent?.trim()

beforeEach(() => {
  setActivePinia(createPinia())
  HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) { this.open = true }
  HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) { this.open = false }
  localStorage.clear()
  vi.spyOn(api.organisation, 'departments').mockResolvedValue([department({ name: 'Bygg och miljö', costCenterCode: '1000' })])
})
afterEach(() => {
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
  document.body.innerHTML = ''
})

describe('UserMenu', () => {
  it('is the user card as a menu button: named by the person, their role and what it opens', () => {
    phone(false)
    signIn()
    const wrapper = mount(UserMenu, { attachTo: document.body })
    const button = card(wrapper)
    expect(button.element.tagName).toBe('BUTTON')
    expect(button.attributes('aria-haspopup')).toBe('menu')
    expect(button.attributes('aria-expanded')).toBe('false')
    expect(button.text()).toContain('Anna Andersson')
    expect(button.text()).toContain('Department administrator, account menu')
    wrapper.unmount()
  })

  it('opens from the card with the three themes, Your access, Help and Sign out', async () => {
    phone(false)
    signIn()
    useUiStore().setTheme('dark')
    const wrapper = mount(UserMenu, { attachTo: document.body })
    await card(wrapper).trigger('click')
    await flushPromises()
    const menu = openMenu()
    expect(menu.attributes('aria-label')).toBe('Your account')
    expect(card(wrapper).attributes('aria-expanded')).toBe('true')
    const themes = menu.get('[role=group]')
    expect(document.getElementById(themes.attributes('aria-labelledby')!)?.textContent).toBe('Theme')
    expect(themes.findAll('[role=menuitemradio]').map((i) => [i.attributes('data-test'), i.attributes('aria-checked')])).toEqual([
      ['menu-light', 'false'],
      ['menu-dark', 'true'],
      ['menu-lumen', 'false'],
    ])
    expect(menu.findAll('[role=menuitem]').map((i) => i.text())).toEqual(['badgeYour access', 'infoHelp', 'logoutSign out'])
    expect(text()).toBe('Light')
    wrapper.unmount()
  })

  it('switches the theme from the menu, kept under the same storage key, and returns focus to the card', async () => {
    phone(false)
    signIn()
    useUiStore().setTheme('light')
    const wrapper = mount(UserMenu, { attachTo: document.body })
    for (const theme of ['lumen', 'dark', 'light'] as const) {
      await card(wrapper).trigger('click')
      await flushPromises()
      await openMenu().get(`[data-test=menu-${theme}]`).trigger('click')
      await flushPromises()
      expect(useUiStore().theme).toBe(theme)
      expect(document.documentElement.dataset.theme).toBe(theme)
      expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe(theme)
      expect(document.activeElement).toBe(card(wrapper).element)
    }
    wrapper.unmount()
  })

  it('moves with the keyboard and Esc returns focus to the card', async () => {
    phone(false)
    signIn()
    const wrapper = mount(UserMenu, { attachTo: document.body })
    await card(wrapper).trigger('keydown', { key: 'ArrowUp' })
    await flushPromises()
    expect(text()).toBe('logoutSign out')
    await openMenu().trigger('keydown', { key: 'ArrowUp' })
    expect(text()).toBe('infoHelp')
    await openMenu().trigger('keydown', { key: 'ArrowUp' })
    expect(text()).toBe('badgeYour access')
    await openMenu().trigger('keydown', { key: 'Home' })
    expect(text()).toMatch(/^Light/)
    await openMenu().trigger('keydown', { key: 'ArrowDown' })
    expect(text()).toMatch(/^Dark/)
    await openMenu().trigger('keydown', { key: 'Escape' })
    await flushPromises()
    expect(document.body.querySelector('[role=menu]')).toBeNull()
    expect(document.activeElement).toBe(card(wrapper).element)
    wrapper.unmount()
  })

  it('names the running Källa and AI gateway versions under Your access, and the gateway as not reached before its first answer', async () => {
    phone(false)
    signIn({ versions: { kalla: '0.13.0', fors: '0.14.0' } })
    const wrapper = mount(UserMenu, { attachTo: document.body })
    await card(wrapper).trigger('click')
    await flushPromises()
    await openMenu().get('[data-test=menu-access]').trigger('click')
    await flushPromises()
    const versions = () => [...document.body.querySelectorAll('dialog [data-test=versions] li')].map((li) => li.textContent?.trim())
    expect(versions()).toEqual(['Källa 0.13.0', 'AI gateway (Fors) 0.14.0'])
    useAuthStore().user!.versions = { kalla: '0.13.0', fors: null }
    await flushPromises()
    expect(versions()).toEqual(['Källa 0.13.0', 'AI gateway (Fors): not reached yet'])
    // Without them in the user document (an older kalla-admin), the row is left out.
    useAuthStore().user!.versions = null
    await flushPromises()
    expect(document.body.querySelector('dialog [data-test=versions]')).toBeNull()
    wrapper.unmount()
  })

  it('shows Your access as Home does: the roles, the departments by name with where each came from; Close returns focus to the card', async () => {
    phone(false)
    signIn()
    const wrapper = mount(UserMenu, { attachTo: document.body })
    await card(wrapper).trigger('click')
    await flushPromises()
    await openMenu().get('[data-test=menu-access]').trigger('click')
    await flushPromises()
    const dialog = document.body.querySelector('dialog')!
    expect(dialog.querySelector('h2')?.textContent).toBe('Your access')
    expect(dialog.querySelector('[data-test=roles]')?.textContent).toBe('Department administratorEditor')
    const departments = [...dialog.querySelectorAll('[data-test=departments] li')].map((li) => li.textContent?.replace(/\s+/g, ' ').trim())
    expect(departments).toEqual(['Bygg och miljö 1000From your account', 'Unknown department (code 3000)Through a member group'])
    expect(api.organisation.departments).toHaveBeenCalledOnce()
    ;(dialog.querySelector('[data-test=access-close]') as HTMLButtonElement).click()
    await flushPromises()
    expect(document.body.querySelector('dialog')).toBeNull()
    expect(document.activeElement).toBe(card(wrapper).element)
    wrapper.unmount()
  })

  it('says when there is no role, without reading the departments, and that a platform administrator sees every department', async () => {
    phone(false)
    signIn({ roles: [], departmentCodes: [], departmentSources: [] })
    const wrapper = mount(UserMenu, { attachTo: document.body })
    expect(card(wrapper).text()).toContain('No role')
    await card(wrapper).trigger('click')
    await flushPromises()
    await openMenu().get('[data-test=menu-access]').trigger('click')
    await flushPromises()
    expect(document.body.querySelector('dialog')?.textContent).toContain('You have no role in Källa yet.')
    expect(api.organisation.departments).not.toHaveBeenCalled()
    wrapper.unmount()

    signIn({ roles: ['rag-platform-admin'], departmentCodes: [], departmentSources: [] })
    const admin = mount(UserMenu, { attachTo: document.body })
    await card(admin).trigger('click')
    await flushPromises()
    await openMenu().get('[data-test=menu-access]').trigger('click')
    await flushPromises()
    expect(document.body.querySelector('dialog')?.textContent).toContain('As a platform administrator you see all departments.')
    admin.unmount()
  })

  it('opens Help\'s contents from Help, in the menu and in the phone\'s sheet (admin design §19.4)', async () => {
    for (const onPhone of [false, true]) {
      phone(onPhone)
      signIn()
      const router = createRouter({ history: createMemoryHistory(), routes })
      await router.push('/collections')
      const wrapper = mount(UserMenu, { props: { place: onPhone ? 'sheet' : 'sidebar' }, global: { plugins: [router] }, attachTo: document.body })
      await card(wrapper).trigger('click')
      await flushPromises()
      const help = onPhone ? document.body.querySelector('dialog [data-test=menu-help]') as HTMLButtonElement : openMenu().get('[data-test=menu-help]').element as HTMLButtonElement
      expect(help.textContent).toContain('Help')
      help.click()
      await eventually(() => expect(router.currentRoute.value.fullPath).toBe('/help'))
      wrapper.unmount()
    }
  })

  it('emits sign-out, and keeps Sign out focusable but inactive while signing out', async () => {
    phone(false)
    signIn()
    const wrapper = mount(UserMenu, { attachTo: document.body })
    await card(wrapper).trigger('click')
    await flushPromises()
    await openMenu().get('[data-test=menu-sign-out]').trigger('click')
    expect(wrapper.emitted('sign-out')).toHaveLength(1)

    await wrapper.setProps({ signingOut: true })
    await card(wrapper).trigger('click')
    await flushPromises()
    expect(openMenu().get('[data-test=menu-sign-out]').attributes('aria-disabled')).toBe('true')
    await openMenu().get('[data-test=menu-sign-out]').trigger('click')
    expect(wrapper.emitted('sign-out')).toHaveLength(1)
    wrapper.unmount()
  })

  it('is a bottom sheet on a phone, with the themes as pressed buttons and a Close button', async () => {
    phone(true)
    signIn()
    useUiStore().setTheme('lumen')
    const wrapper = mount(UserMenu, { props: { place: 'sheet' }, attachTo: document.body })
    await card(wrapper).trigger('click')
    await flushPromises()
    expect(document.body.querySelector('[role=menu]')).toBeNull()
    const sheet = document.body.querySelector('dialog')!
    expect(sheet.querySelector('h2')?.textContent).toBe('Your account')
    expect([...sheet.querySelectorAll('[role=group] button')].map((b) => b.getAttribute('aria-pressed'))).toEqual(['false', 'false', 'true'])
    ;(sheet.querySelector('[data-test=menu-dark]') as HTMLButtonElement).click()
    await flushPromises()
    expect(useUiStore().theme).toBe('dark')
    await card(wrapper).trigger('click')
    await flushPromises()
    const again = document.body.querySelector('dialog')!
    expect(again.querySelector('[data-test=menu-sign-out]')).not.toBeNull()
    ;(again.querySelector('[data-test=menu-close]') as HTMLButtonElement).click()
    await flushPromises()
    expect(document.body.querySelector('dialog')).toBeNull()
    wrapper.unmount()
  })
})

describe('AppShell user menu', () => {
  async function shell() {
    const router = createRouter({ history: createMemoryHistory(), routes })
    await router.push('/')
    vi.spyOn(api, 'overview').mockRejectedValue(new Error('not needed'))
    return mount(AppShell, { global: { plugins: [router] }, attachTo: document.body })
  }

  it('has no theme switch or sign-out button of its own beside the card any more: the card is the side menu\'s one button', async () => {
    phone(false)
    signIn({ roles: ['rag-viewer'] })
    const wrapper = await shell()
    const aside = wrapper.get('aside')
    expect(aside.find('[role=radiogroup]').exists()).toBe(false)
    expect(aside.findAll('button').map((b) => b.attributes('aria-haspopup'))).toEqual(['menu'])
    wrapper.unmount()
  })

  it('signs out from the user menu', async () => {
    phone(false)
    signIn({ roles: ['rag-viewer'] })
    const logout = vi.spyOn(api.bff, 'logout').mockResolvedValue('https://idp.example.org/logout')
    const assign = vi.fn()
    vi.stubGlobal('location', { ...window.location, assign })
    const wrapper = await shell()
    await wrapper.get('aside [data-test=menu-button]').trigger('click')
    await flushPromises()
    await openMenu().get('[data-test=menu-sign-out]').trigger('click')
    await flushPromises()
    expect(logout).toHaveBeenCalledOnce()
    expect(assign).toHaveBeenCalledWith('https://idp.example.org/logout')
    wrapper.unmount()
  })
})
