import { describe, expect, it } from 'vitest'
import { createMemoryHistory } from 'vue-router'
import { ROLES } from '@/api/types'
import { ragRoles, useAuthStore } from '@/stores/auth'
import { createAppRouter, routes } from '.'
import { ALL_ROLES, FEEDBACK_ROLES, filterEntries, isNavItemActive, mobileTabs, navGroups, searchEntries } from './nav'
import { NAV_KEYWORDS, PAGE, PLATFORM } from '@/utils/labels'

describe('menu structure (copied checks)', () => {
  const items = navGroups.flatMap((g) => g.items)

  it('lists every page once, and every menu page exists as a route', () => {
    const names = items.map((i) => i.name)
    expect(new Set(names).size).toBe(names.length)
    for (const name of names) expect(routes.some((r) => r.name === name)).toBe(true)
    for (const tab of mobileTabs) expect(names).toContain(tab.name)
  })

  it('uses the page title as the menu label, so the menu and the page agree', () => {
    for (const item of items) expect(routes.find((r) => r.name === item.name)?.meta?.title).toBe(item.label)
  })

  it('gives every page the same roles in the menu and as a route', () => {
    for (const item of items) expect(routes.find((r) => r.name === item.name)?.meta?.roles).toEqual(item.roles)
  })
})

describe('search', () => {
  const entries = searchEntries(navGroups)

  it('finds pages by words people use that are not in the label', () => {
    expect(filterEntries(entries, 'cost centre').map((e) => e.id)).toEqual(['organisation'])
    expect(filterEntries(entries, 'permissions').map((e) => e.id)).toEqual(['overview'])
    // The knowledge bases (personal data in documents) and the Personal data settings section.
    expect(filterEntries(entries, 'personal data').map((e) => e.label)).toEqual([PLATFORM.settingsSections.pii, PAGE.collections.title])
  })

  it('finds the platform pages and the Organisation page\'s member groups and sharing by their words', () => {
    expect(filterEntries(entries, 'api keys').map((e) => e.id)).toEqual(['platform-clients'])
    expect(filterEntries(entries, 'embedding profiles').map((e) => e.id)).toContain('platform-models')
    for (const query of ['member groups', 'sharing', 'municipality']) expect(filterEntries(entries, query).map((e) => e.id)).toContain('organisation')
  })

  it('takes the platform pages\' search words from labels.ts, like every other page', () => {
    const items = navGroups.flatMap((g) => g.items)
    expect(items.find((i) => i.name === 'platform-models')?.keywords).toEqual([...NAV_KEYWORDS.models])
    expect(items.find((i) => i.name === 'platform-settings')?.keywords).toEqual([...NAV_KEYWORDS.settings])
    expect(filterEntries(entries, 'retention').map((e) => e.id)).toContain('platform-settings')
  })

  it('opens the old addresses of the Platform objects pages where their content went', async () => {
    const router = createAppRouter(createMemoryHistory())
    const auth = useAuthStore()
    auth.user = { name: 'P', email: 'p@example.se', roles: ['rag-platform-admin'] } as never
    auth.status = 'authenticated'
    for (const [from, to] of [
      ['/plattform', '/plattform/settings'], ['/plattform/keys', '/plattform/clients?tab=keys'], ['/plattform/site-profiles', '/plattform/settings/site-profiles'],
      ['/plattform/data-protection', '/plattform/settings/data-protection'], ['/plattform/organisation', '/organisation'],
    ]) {
      await router.push(from!)
      expect(router.currentRoute.value.fullPath).toBe(to)
    }
    // Each navigation loads the page's code: longer than the default 5 s under a full parallel run.
  }, 30_000)

  it('lists only pages without a query', () => {
    expect(filterEntries(entries, '').map((e) => e.id)).toEqual([
      'overview', 'collections', 'assistants', 'skills', 'tool-servers', 'feedback', 'costs', 'map', 'platform-clients', 'platform-models', 'platform-health', 'platform-settings', 'organisation', 'audit',
    ])
  })

  it('has Home alone at the top, then Build, Follow-up with the Map, and Administration (admin design §5.2, §5.10; B-81)', () => {
    expect(navGroups.map((g) => [g.label, g.hideLabel ?? false, g.items.map((i) => i.label)])).toEqual([
      ['Home', true, ['Home']],
      ['Build', false, ['Knowledge bases', 'Assistants', 'Skills', 'Tool servers']],
      ['Follow-up', false, ['Feedback', 'Costs', 'Map']],
      ['Administration', false, ['Apps and keys', 'Models', 'Health', 'Settings', 'Organisation', 'Audit log']],
    ])
    expect(navGroups[0]!.items[0]!.badge).toBe('attention')
    expect(filterEntries(entries, 'responsible').map((e) => e.id)).toEqual(['map'])
  })

  it('shows each role its groups in that order, without an empty group (B-81)', () => {
    const groupsFor = (roles: string[]) => {
      const auth = useAuthStore()
      auth.user = { isAuthenticated: true, name: 'A', email: null, roles, departmentCodes: [], departmentSources: [], sessionExpiresAt: null, signIn: { configured: true }, setup: { open: false }, openWebUi: { enabled: true } }
      auth.status = 'authenticated'
      // As the shell filters it (AppShell.vue): the items a role may open, and only the groups left with any.
      return navGroups.map((g) => [g.label, g.items.filter((i) => auth.canOpen(i)).map((i) => i.label)] as const).filter(([, items]) => items.length)
    }
    expect(groupsFor(['rag-platform-admin'])).toEqual([
      ['Home', ['Home']], ['Build', ['Knowledge bases', 'Assistants', 'Skills', 'Tool servers']], ['Follow-up', ['Feedback', 'Costs', 'Map']],
      ['Administration', ['Apps and keys', 'Models', 'Health', 'Settings', 'Organisation', 'Audit log']],
    ])
    // A department admin has no Health (K-1, platform admins only) and no other platform page.
    expect(groupsFor(['rag-department-admin'])).toEqual([
      ['Home', ['Home']], ['Build', ['Knowledge bases', 'Assistants', 'Skills', 'Tool servers']], ['Follow-up', ['Feedback', 'Costs', 'Map']],
      ['Administration', ['Organisation', 'Audit log']],
    ])
    // A pipeline editor does not see Skills (admin design §3.3).
    expect(groupsFor(['rag-pipeline-editor']).find(([g]) => g === 'Build')?.[1]).toEqual(['Knowledge bases', 'Assistants'])
    // Tool servers (admin design §3.3): platform and department admins and skill editors; an editor and a viewer do not see them.
    expect(groupsFor(['rag-skill-editor']).find(([g]) => g === 'Build')?.[1]).toEqual(['Knowledge bases', 'Assistants', 'Skills', 'Tool servers'])
    expect(groupsFor(['rag-viewer']).find(([g]) => g === 'Build')?.[1]).toEqual(['Knowledge bases', 'Assistants', 'Skills'])
    // An editor has no Feedback policy and no Manage: Follow-up keeps the Map only.
    expect(groupsFor(['rag-editor'])).toEqual([
      ['Home', ['Home']], ['Build', ['Knowledge bases', 'Assistants', 'Skills']], ['Follow-up', ['Map']], ['Administration', ['Organisation']],
    ])
  })
})

describe('the phone\'s bottom menu (admin design §5.2; B-74)', () => {
  const signIn = (roles: string[]) => {
    const auth = useAuthStore()
    auth.user = { isAuthenticated: true, name: 'A', email: null, roles, departmentCodes: [], departmentSources: [], sessionExpiresAt: null, signIn: { configured: true }, setup: { open: false }, openWebUi: { enabled: true } }
    auth.status = 'authenticated'
    return auth
  }
  const shown = (roles: string[]) => {
    const auth = signIn(roles)
    return mobileTabs.filter((t) => auth.canOpen(t)).map((t) => t.label)
  }

  it('holds Home, Knowledge bases, Assistants and Feedback, as the side menu has them (Menu comes after)', () => {
    expect(mobileTabs.map((t) => t.label)).toEqual(['Home', 'Knowledge bases', 'Assistants', 'Feedback'])
    const items = navGroups.flatMap((g) => g.items)
    for (const tab of mobileTabs) {
      const item = items.find((i) => i.name === tab.name)!
      expect([tab.icon, tab.roles, tab.badge]).toEqual([item.icon, item.roles, item.badge])
    }
    expect(mobileTabs.find((t) => t.name === 'feedback')?.roles).toEqual(FEEDBACK_ROLES)
    expect(mobileTabs.find((t) => t.name === 'overview')?.badge).toBe('attention')
  })

  it('filters the tabs by role as the side menu: no Feedback tab for an editor role', () => {
    expect(shown(['rag-editor'])).toEqual(['Home', 'Knowledge bases', 'Assistants'])
    expect(shown(['rag-viewer'])).toEqual(['Home', 'Knowledge bases', 'Assistants', 'Feedback'])
    expect(shown(['rag-department-admin'])).toEqual(['Home', 'Knowledge bases', 'Assistants', 'Feedback'])
  })

  it('leaves every other page to Menu', () => {
    for (const name of ['map', 'costs', 'organisation', 'audit', 'platform-settings']) expect(mobileTabs.some((t) => isNavItemActive(t, name))).toBe(false)
    expect(mobileTabs.some((t) => isNavItemActive(t, 'assistants'))).toBe(true)
  })
})

describe('roles', () => {
  it('counts only rag-* roles', () => {
    expect([...ragRoles(['rag-viewer', 'gateway-admin', 'offline_access'])]).toEqual(['rag-viewer'])
    expect(ALL_ROLES).toEqual([...ROLES])
  })

  it('opens the pages to any rag-* role and nothing to a user without one', () => {
    const auth = useAuthStore()
    auth.user = { isAuthenticated: true, name: 'A', email: null, roles: ['rag-viewer'], departmentCodes: [], departmentSources: [], sessionExpiresAt: null, signIn: { configured: true }, setup: { open: false }, openWebUi: { enabled: true } }
    auth.status = 'authenticated'
    expect(auth.canOpen({ roles: ALL_ROLES })).toBe(true)
    expect(auth.canOpen({ roles: ['rag-platform-admin'] })).toBe(false)
    auth.user = { ...auth.user, roles: ['some-other-app-role'] }
    expect(auth.hasAccess).toBe(false)
    expect(auth.canOpen({ roles: ALL_ROLES })).toBe(false)
    // The no-access page itself stays open, or the guard would redirect forever.
    expect(auth.canOpen(routes.find((r) => r.name === 'forbidden')!.meta!)).toBe(true)
  })
})

describe('Costs (admin design §3.3, §8.6; B-41)', () => {
  function signIn(roles: string[]) {
    const auth = useAuthStore()
    auth.user = { isAuthenticated: true, name: 'A', email: null, roles, departmentCodes: [], departmentSources: [], sessionExpiresAt: null, signIn: { configured: true }, setup: { open: false }, openWebUi: { enabled: true } }
    auth.status = 'authenticated'
    return auth
  }

  it('is in the menu for department and platform admins only', () => {
    const costs = navGroups.flatMap((g) => g.items).find((i) => i.name === 'costs')!
    expect(signIn(['rag-viewer']).canOpen(costs)).toBe(false)
    expect(signIn(['rag-editor']).canOpen(costs)).toBe(false)
    expect(signIn(['rag-department-admin']).canOpen(costs)).toBe(true)
    expect(signIn(['rag-platform-admin']).canOpen(costs)).toBe(true)
  })

  it('sends a viewer who opens /costs to /forbidden', async () => {
    signIn(['rag-viewer'])
    const router = createAppRouter(createMemoryHistory())
    await router.push('/costs')
    expect(router.currentRoute.value.name).toBe('forbidden')
    expect(router.currentRoute.value.query.from).toBe('/costs')
  })
})

describe('the menu item stays lit on a detail page (admin design §5.12, Every page)', () => {
  const item = (name: string) => navGroups.flatMap((g) => g.items).find((i) => i.name === name)!

  it('lights Knowledge bases on a knowledge base, a source, a run and a publication, and Assistants on an assistant', () => {
    for (const page of ['collections', 'collection', 'source', 'run', 'publication']) expect(isNavItemActive(item('collections'), page)).toBe(true)
    expect(isNavItemActive(item('assistants'), 'assistant')).toBe(true)
    expect(isNavItemActive(item('assistants'), 'collection')).toBe(false)
    for (const page of ['collection', 'source', 'assistant']) expect(routes.some((r) => r.name === page)).toBe(true)
  })
})
