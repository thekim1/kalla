import { expect, test, type Page } from '@playwright/test'
import { getJson, login, post, put, ready, scan, watchCsp } from '../helpers'

const themes = ['light', 'dark', 'lumen'] as const
const themeStorageKey = 'ume-theme'

/** Every page of src/admin-ui/src/router (and platform/routes.ts), plus the 404 page. Keep in sync with the router. */
const listPages = ['/', '/map', '/map?view=drawing', '/collections', '/assistants', '/skills', '/feedback', '/audit', '/organisation',
  '/plattform/clients', '/plattform/clients?tab=keys', '/plattform/settings', '/plattform/settings/crawl', '/plattform/settings/data-protection',
  '/plattform/settings/site-profiles', '/plattform/settings/admin-assistant', '/plattform/gateway-models', '/forbidden', '/no-such-page']

test.afterEach(async ({ page }) => { await page.close() })

/** The list pages plus one of each detail page, when the pilot journey (or earlier data) has made one. */
async function allPages(page: Page): Promise<string[]> {
  const pages = [...listPages]
  const first = async (path: string) => ((await getJson(page, path)).items ?? [])[0]
  const collection = await first('/api/collections')
  if (collection) {
    pages.push(`/collections/${collection.id}`)
    // Quality, with the evaluation trend once the knowledge base has two runs or more (§7.1, B-69).
    pages.push(`/collections/${collection.id}?tab=quality`)
    const sources = await getJson(page, `/api/collections/${collection.id}/sources`)
    if (sources[0]) {
      pages.push(`/sources/${sources[0].id}`)
      if (sources[0].lastRun) pages.push(`/runs/${sources[0].lastRun.id}`)
    }
  }
  const assistant = await first('/api/assistants')
  if (assistant) pages.push(`/assistants/${assistant.id}`)
  expect(pages.slice(listPages.length), 'detail pages to scan: knowledge base and its Quality, source, run, assistant (the pilot journey makes them)').toHaveLength(5)
  // A skill's tabs when one exists (the skills test below makes one).
  const skill = await first('/api/skills')
  if (skill) pages.push(`/skills/${skill.id}`, `/skills/${skill.id}?tab=versions`, `/skills/${skill.id}?tab=sharing`)
  return pages
}

for (const theme of themes) {
  test(`every page passes the WCAG A/AA axe rules and target size in ${theme}`, async ({ page }) => {
    const csp = watchCsp(page)
    await login(page, 'rag-platform-admin')
    await page.evaluate(([key, value]) => localStorage.setItem(key, value), [themeStorageKey, theme])
    for (const path of await allPages(page)) {
      await ready(page, path)
      await expect(page.locator('html')).toHaveAttribute('data-theme', theme)
      await scan(page, `${theme}: ${path}`)
    }
    expect(csp, 'Content-Security-Policy violations').toEqual([])
  })
}

test('drawers and dialogs pass axe', async ({ page }) => {
  await login(page, 'rag-department-admin')
  const open = async (label: string, trigger: () => Promise<void>, dialogName: string) => {
    await trigger()
    const dialog = page.getByRole('dialog', { name: dialogName })
    await expect(dialog).toBeVisible()
    await scan(page, label)
    await page.keyboard.press('Escape')
    await expect(dialog).toBeHidden()
  }
  await ready(page, '/collections')
  await open('create knowledge base drawer', () => page.getByRole('main').getByRole('button', { name: 'Create knowledge base' }).click(), 'Create knowledge base')
  await ready(page, '/assistants')
  await open('create assistant drawer', () => page.getByRole('main').getByRole('button', { name: 'Create assistant' }).click(), 'Create assistant')
  const collection = ((await getJson(page, '/api/collections')).items ?? [])[0]
  if (collection) {
    await ready(page, `/collections/${collection.id}`)
    await page.getByRole('tab', { name: /^Content/ }).click()
    await open('add source drawer', () => page.getByRole('main').getByRole('button', { name: 'Add source' }).click(), 'Add source')
  }
})

test('the ⋯ menu passes axe open, as a menu on a desktop and as a sheet on a phone, and Esc returns focus (admin design §5.12)', async ({ page }) => {
  await login(page, 'rag-department-admin')
  const assistant = ((await getJson(page, '/api/assistants')).items ?? [])[0]
  test.skip(!assistant, 'needs an assistant (the pilot journey makes one)')
  for (const width of [1280, 390]) {
    await page.setViewportSize({ width, height: 900 })
    await ready(page, `/assistants/${assistant.id}`)
    const more = page.getByRole('button', { name: /^More actions for / })
    await expect(more).toHaveAttribute('aria-haspopup', 'menu')
    await more.click()
    await expect(more).toHaveAttribute('aria-expanded', 'true')
    if (width === 1280) {
      const menu = page.getByRole('menu')
      await expect(menu).toBeVisible()
      await expect(menu.getByRole('menuitem').first()).toBeFocused()
    } else {
      await expect(page.getByRole('dialog', { name: /^More actions for / })).toBeVisible()
    }
    await scan(page, `the ⋯ menu at ${width}px`)
    await page.keyboard.press('Escape')
    await expect(more).toBeFocused()
    await expect(more).toHaveAttribute('aria-expanded', 'false')
    // A drawer opened from the menu returns focus to the ⋯ button when it closes (WCAG 2.4.3).
    await more.click()
    await (width === 1280 ? page.getByRole('menuitem', { name: 'Edit name and contact' }) : page.getByRole('button', { name: 'Edit name and contact' })).click()
    await expect(page.getByRole('dialog', { name: 'Edit assistant' })).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(more).toBeFocused()
  }
  // A row's menu is not clipped by its table: the oldest version's Restore is on screen.
  await page.setViewportSize({ width: 1280, height: 900 })
  await ready(page, `/assistants/${assistant.id}?tab=versions`)
  const rowMenus = page.getByRole('button', { name: /^More actions for version / })
  if (await rowMenus.count()) {
    await rowMenus.last().click()
    await expect(page.getByRole('menuitem', { name: /Restore/ })).toBeInViewport({ ratio: 1 })
    await page.keyboard.press('Escape')
  }
})

test('the user menu and Your access pass axe in each theme at 1,440, 390 and 320 px, and the theme is in reach from 768 to 1,024 px (B-112)', async ({ page }) => {
  await login(page, 'rag-department-admin')
  const card = page.getByRole('button', { name: /account menu$/ })
  for (const theme of themes) {
    await page.evaluate(([key, value]) => localStorage.setItem(key, value), [themeStorageKey, theme])
    for (const width of [1440, 390, 320]) {
      await page.setViewportSize({ width, height: 900 })
      await ready(page, '/')
      await expect(page.locator('html')).toHaveAttribute('data-theme', theme)
      const label = `${theme} at ${width}px`
      if (width === 1440) {
        // The card at the bottom of the side menu opens the menu on its first item.
        await card.click()
        const menu = page.getByRole('menu', { name: 'Your account' })
        await expect(menu).toBeVisible()
        await expect(menu.getByRole('menuitemradio', { name: 'Light' })).toBeFocused()
        await expect(menu.getByRole('menuitemradio', { checked: true })).toHaveAccessibleName(new RegExp(theme, 'i'))
        await scan(page, `the user menu, ${label}`)
        await menu.getByRole('menuitem', { name: 'Your access' }).click()
      } else {
        // On a phone the card is in the Menu sheet, and its menu is a sheet of its own with a Close button.
        await page.getByRole('navigation', { name: 'Quick access' }).getByRole('button', { name: 'Menu' }).click()
        await card.click()
        const sheet = page.getByRole('dialog', { name: 'Your account' })
        await expect(sheet).toBeVisible()
        await expect(sheet.getByRole('button', { name: 'Close' })).toBeVisible()
        await scan(page, `the user menu sheet, ${label}`)
        await sheet.getByRole('button', { name: 'Your access' }).click()
      }
      const access = page.getByRole('dialog', { name: 'Your access' })
      await expect(access).toBeVisible()
      await scan(page, `Your access, ${label}`)
      await page.keyboard.press('Escape')
      await expect(access).toBeHidden()
      await expect(card).toBeFocused()
    }
  }
  // Between 768 and 1,024 px the side menu is icons only: the card still opens the menu, and a theme can be chosen there.
  await page.setViewportSize({ width: 900, height: 900 })
  await ready(page, '/')
  await card.click()
  await page.getByRole('menu', { name: 'Your account' }).getByRole('menuitemradio', { name: 'Dark' }).click()
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark')
  await expect(card).toBeFocused()
})

test('the save bar passes axe, and a focused field is never hidden behind it (admin design §5.12, Saving)', async ({ page }) => {
  await login(page, 'rag-department-admin')
  const assistant = ((await getJson(page, '/api/assistants')).items ?? [])[0]
  test.skip(!assistant, 'needs an assistant (the pilot journey makes one)')
  for (const width of [1280, 390]) {
    await page.setViewportSize({ width, height: 700 })
    await ready(page, `/assistants/${assistant.id}`)
    // The page fills the draft form after its requests settle; an edit before that is overwritten.
    await page.waitForLoadState('networkidle')
    const prompt = page.getByRole('textbox', { name: 'Instructions' })
    await prompt.fill(`${await prompt.inputValue()} `)
    const bar = page.getByRole('region', { name: 'Unsaved changes' })
    await expect(bar).toBeVisible()
    await scan(page, `the save bar at ${width}px`)
    // The last field above the bar, focused: scrolled clear of the bar (scroll-padding-bottom).
    const fields = page.getByRole('main').locator('input:not([type=hidden]):not([type=checkbox]):not([type=radio]), textarea, select')
    const last = fields.filter({ visible: true }).last()
    await last.focus()
    const [field, barBox] = [await last.boundingBox(), await bar.boundingBox()]
    if (field && barBox) expect(field.y + field.height, `${width}px: the focused field ends above the bar`).toBeLessThanOrEqual(barBox.y + 1)
    await page.getByRole('button', { name: 'Discard' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Discard' }).click()
    await expect(bar).toBeHidden()
  }
})

test('the assistant page passes axe on each of its five tabs, and the test as a sheet on a phone (admin design §5.5.4, B-78)', async ({ page }) => {
  await login(page, 'rag-department-admin')
  const assistant = ((await getJson(page, '/api/assistants')).items ?? [])[0]
  test.skip(!assistant, 'needs an assistant (the pilot journey makes one)')
  await page.setViewportSize({ width: 1280, height: 900 })
  for (const tab of ['Build', 'Quality', 'Versions', 'Access', 'Usage']) {
    await ready(page, `/assistants/${assistant.id}${tab === 'Build' ? '' : `?tab=${tab.toLowerCase()}`}`)
    await expect(page.getByRole('tab', { name: tab, exact: true })).toHaveAttribute('aria-selected', 'true')
    await page.waitForLoadState('networkidle')
    await scan(page, `the assistant's ${tab} tab`)
  }
  // Build at 1,280 px: the test panel beside the draft; on a phone, Try the draft opens it as a sheet.
  await ready(page, `/assistants/${assistant.id}`)
  await expect(page.getByRole('textbox', { name: 'Question' })).toBeVisible()
  await page.setViewportSize({ width: 390, height: 844 })
  await expect(page.getByRole('textbox', { name: 'Question' })).toBeHidden()
  await page.getByRole('button', { name: 'Try the draft' }).click()
  const sheet = page.getByRole('dialog', { name: 'Try the draft' })
  await expect(sheet.getByRole('textbox', { name: 'Question' })).toBeVisible()
  await scan(page, 'the test sheet at 390px')
  await page.keyboard.press('Escape')
  await expect(page.getByRole('button', { name: 'Try the draft' })).toBeFocused()
})

test('the knowledge base page passes axe on each of its six tabs, and names a tab\'s dot (admin design §5.5.2, B-79)', async ({ page }) => {
  await login(page, 'rag-department-admin')
  const collection = ((await getJson(page, '/api/collections')).items ?? []).find((c: { shared?: boolean }) => !c.shared)
  test.skip(!collection, 'needs a knowledge base (the pilot journey makes one)')
  await page.setViewportSize({ width: 1280, height: 900 })
  for (const tab of ['Overview', 'Content', 'Documents', 'Topics', 'Quality', 'Sharing']) {
    await ready(page, `/collections/${collection.id}${tab === 'Overview' ? '' : `?tab=${tab.toLowerCase()}`}`)
    await expect(page.getByRole('tab', { name: new RegExp(`^${tab}`) })).toHaveAttribute('aria-selected', 'true')
    await page.waitForLoadState('networkidle')
    await scan(page, `the knowledge base's ${tab} tab`)
  }
  // A tab with a dot says so in its name; one without has no such name.
  for (const t of await page.getByRole('tab').all()) {
    const name = (await t.getAttribute('aria-label')) ?? ''
    const dot = await t.locator('.icon').count()
    expect(name.endsWith(', needs attention'), `${await t.innerText()}: the name and the dot agree`).toBe(dot > 0)
  }
})

test('the filter rows pass axe with a filter set and the period picker open on a custom range (admin design §5.12 Filters, B-80)', async ({ page }) => {
  await login(page, 'rag-department-admin')
  for (const path of ['/feedback?rating=down&period=custom', '/costs?kind=assistant&period=custom', '/audit?actor=anna&period=custom']) {
    for (const width of [1280, 390]) {
      await page.setViewportSize({ width, height: 900 })
      await ready(page, path)
      const filters = page.getByRole('search')
      await expect(filters.getByRole('combobox', { name: 'Period:' })).toHaveValue('custom')
      await expect(filters.getByLabel('From')).toBeVisible()
      await expect(filters.getByRole('button', { name: /^Remove the .* filter$/ }).first()).toBeVisible()
      await page.waitForLoadState('networkidle')
      await scan(page, `the filter row of ${path} at ${width}px`)
    }
  }
  // The Map has no period: its department and Show chips, one set.
  await page.setViewportSize({ width: 1280, height: 900 })
  await ready(page, '/map?show=shared')
  await expect(page.getByRole('search').getByRole('combobox', { name: 'Show:' })).toHaveValue('shared')
  await page.waitForLoadState('networkidle')
  await scan(page, 'the filter row of /map with a chip set')
})

// The admin assistant (admin design §18.9, B-111). Its two routes come with B-109, which is not merged yet: until it is,
// this test answers GET /api/admin-assistant/capabilities (on) and POST /api/admin-assistant/chat (one scripted answer
// with a status, a tool read with a link, deltas with a table and a link, and done) itself with page.route. With B-109
// in, drop the two routes and let the FakeGateway's scripted tool mode answer.
const assistantAnswer = [
  ['status', { step: 'admin-assistant-1', description: 'Checking assistants…', done: false }],
  ['tool_read', { callId: 'call-1', tool: 'list_assistants', summary: 'Listed the assistants', links: [{ name: 'Support', route: '/assistants/00000000-0000-0000-0000-000000000001' }], routes: ['/assistants/00000000-0000-0000-0000-000000000001'] }],
  ['delta', { text: 'Two need attention:\n\n| Assistant | Questions |\n|---|--:|\n' }],
  ['delta', { text: '| Support | 12 |\n| Bygglov | 3 |\n\nOpen [Support](/assistants/00000000-0000-0000-0000-000000000001) to see why, not [Bygglov](/assistants/00000000-0000-0000-0000-00000000000f).' }],
  ['done', { conversationId: '00000000-0000-0000-0000-0000000000c1', turnId: '00000000-0000-0000-0000-0000000000t1', outcome: 'answered', model: 'fors/chat-eu', residency: 'Eu', ceiling: 'Eu', inputTokens: 1200, outputTokens: 80, costUsd: 0.0021, costEstimated: true }],
].map(([event, data]) => `event: ${event}\ndata: ${JSON.stringify(data)}\n\n`).join('')

test('the assistant panel passes axe open, docked at 1,600 px and as a drawer at 1,440, 390 and 320 px, in the three themes (admin design §18.9)', async ({ page }) => {
  const csp = watchCsp(page)
  await login(page, 'rag-department-admin')
  await page.route('**/api/admin-assistant/capabilities', route => route.fulfill({ json: { enabled: true, model: 'fors/chat-eu', ceiling: 'Eu', tools: ['get_overview', 'list_assistants'] } }))
  await page.route('**/api/admin-assistant/chat', route => route.fulfill({ status: 200, contentType: 'text/event-stream', body: assistantAnswer }))
  for (const theme of themes) {
    await page.evaluate(([key, value]) => localStorage.setItem(key, value), [themeStorageKey, theme])
    for (const width of [1600, 1440, 390, 320]) {
      const docked = width >= 1536
      await page.setViewportSize({ width, height: 900 })
      await ready(page, '/assistants')
      await page.getByRole('button', { name: 'Assistant', exact: true }).click()
      const panel = docked ? page.getByRole('complementary', { name: 'Admin assistant' }) : page.getByRole('dialog', { name: 'Admin assistant' })
      const input = panel.getByRole('textbox', { name: 'Ask the assistant' })
      await expect(input).toBeFocused()
      await scan(page, `the assistant panel, empty, ${theme} at ${width}px`)

      await input.fill('What needs attention today?')
      await input.press('Enter')
      await expect(panel.getByRole('table')).toBeVisible()
      await expect(panel.getByRole('link', { name: 'Support' })).toHaveAttribute('href', '/assistants/00000000-0000-0000-0000-000000000001')
      // The link guard: a path no tool result gave is its label in text.
      await expect(panel.getByRole('link', { name: 'Bygglov' })).toHaveCount(0)
      await expect(panel.getByText(/fors\/chat-eu · EU · .* tokens/)).toBeVisible()
      await panel.getByText('Checked 1 item').click()
      await scan(page, `the assistant panel with an answer, ${theme} at ${width}px`)
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1)
      expect.soft(overflow, `${theme} at ${width}px: no sideways scrolling with the panel open`).toBe(false)

      // Scope is a disclosure: its line shows under the header, and Escape hides the line only.
      const scope = panel.getByRole('button', { name: 'Scope' })
      await scope.click()
      await expect(scope).toHaveAttribute('aria-expanded', 'true')
      await scan(page, `the assistant panel with the Scope line, ${theme} at ${width}px`)
      await page.keyboard.press('Escape')
      await expect(scope).toHaveAttribute('aria-expanded', 'false')
      await expect(panel).toBeVisible()

      // Escape closes the panel, docked or as a drawer, and focus is back on the top bar's button.
      await page.keyboard.press('Escape')
      await expect(panel).toBeHidden()
      await expect(page.getByRole('button', { name: 'Assistant', exact: true })).toBeFocused()
    }
  }
  expect(csp, 'Content-Security-Policy violations').toEqual([])
})

test('all pages reflow at 320px and at 200 percent text size', async ({ page }) => {
  await login(page, 'rag-platform-admin')
  const pages = await allPages(page)
  for (const width of [320, 640]) {
    await page.setViewportSize({ width, height: 900 })
    for (const path of pages) {
      await ready(page, path)
      if (width === 640) await page.evaluate(() => { document.documentElement.style.fontSize = '200%' })
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1)
      expect.soft(overflow, `${width}px: ${path}`).toBe(false)
    }
  }
})

test('keyboard: landmarks, page heading focus after navigation, the user menu, skip link', async ({ page }) => {
  await login(page, 'rag-department-admin')
  await ready(page, '/')
  await expect(page.getByRole('main')).toHaveCount(1)
  await expect(page.getByRole('navigation', { name: 'Main menu' })).toBeVisible()

  await page.getByRole('navigation', { name: 'Main menu' }).getByRole('link', { name: 'Knowledge bases' }).click()
  await expect(page.locator('#page-title')).toBeFocused()

  // The user menu (B-112, as Fors #129): an APG menu button. Enter opens it on the first item, the arrows move, Enter
  // chooses a theme and focus returns to the card; Esc closes it and returns focus too.
  const card = page.getByRole('button', { name: /account menu$/ })
  await expect(card).toHaveAttribute('aria-haspopup', 'menu')
  await card.focus()
  await page.keyboard.press('Enter')
  const menu = page.getByRole('menu', { name: 'Your account' })
  await expect(menu).toBeVisible()
  await expect(card).toHaveAttribute('aria-expanded', 'true')
  await expect(menu.getByRole('menuitemradio', { name: 'Light' })).toBeFocused()
  const before = await page.locator('html').getAttribute('data-theme')
  const next = before === 'dark' ? 'Lumen' : 'Dark'
  await page.keyboard.press('ArrowDown')
  if (next === 'Lumen') await page.keyboard.press('ArrowDown')
  await expect(menu.getByRole('menuitemradio', { name: next })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(menu).toBeHidden()
  await expect(page.locator('html')).toHaveAttribute('data-theme', next.toLowerCase())
  await expect(card).toBeFocused()
  await page.keyboard.press('ArrowDown')
  await expect(menu.getByRole('menuitemradio', { name: next })).toHaveAttribute('aria-checked', 'true')
  await page.keyboard.press('End')
  await expect(menu.getByRole('menuitem', { name: 'Sign out' })).toBeFocused()
  await page.keyboard.press('Escape')
  await expect(menu).toBeHidden()
  await expect(card).toBeFocused()

  await page.setViewportSize({ width: 390, height: 800 })
  await ready(page, '/')
  await page.keyboard.press('Tab')
  await expect(page.getByRole('link', { name: 'Skip to main content' })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(page.locator('#main')).toBeFocused()
})

test('forced colours and reduced motion keep a visible focus indicator', async ({ page }) => {
  await login(page, 'rag-department-admin')
  await page.emulateMedia({ forcedColors: 'active', reducedMotion: 'reduce' })
  await ready(page, '/collections')
  const outline = await page.getByRole('searchbox', { name: 'Search by name in knowledge bases' }).evaluate(element => {
    (element as HTMLElement).focus()
    return getComputedStyle(element).outlineStyle
  })
  expect(outline).not.toBe('none')
})

/**
 * A department skill of the signed-in department admin's first department with versions 1.0.0, 1.1.0 (served) and 1.2.0 and a draft,
 * so the Versions tab offers Serve, Roll back and Retire; made once (B-97).
 */
async function aSkill(page: Page): Promise<{ id: string }> {
  const mine = ((await getJson(page, '/api/skills')).items ?? []).find((s: { slug: string }) => s.slug.startsWith('a11y-'))
  if (mine) return mine
  const department = (await getJson(page, '/api/organisation/departments'))[0]
  const created = await post(page, '/api/skills', {
    name: 'Tillgänglighetstest', slug: `a11y-${Date.now()}`, departmentId: department.id, classification: 'internal',
    description: 'Svarar på frågor om bygglov. Används i tillgänglighetstestet.',
  })
  expect(created.status(), await created.text()).toBe(201)
  const skill = await created.json()
  const evals = ['Behöver jag bygglov för en altan?', 'Vad kostar bygglov?', 'Hur lång är handläggningstiden?', 'Behövs startbesked?', 'När töms soptunnorna?']
    .map((prompt, i) => ({ id: i + 1, prompt, kalla: { expect_skill: i < 4 } }))
  for (const label of ['1.0.0', '1.1.0', '1.2.0', null]) {
    const draft = await getJson(page, `/api/skills/${skill.id}/draft`)
    const saved = await put(page, `/api/skills/${skill.id}/draft`, {
      version: draft.version, description: draft.description, instructions: `# Bygglov ${label ?? 'utkast'}\nSvara utifrån plan- och bygglagen.`, license: null,
      classification: 'internal', files: [], toolIds: [], testQuestions: { evals }, manifest: draft.manifest,
    })
    expect(saved.status(), await saved.text()).toBe(200)
    // The last round leaves a draft, so Publish draft shows.
    if (label === null) break
    const published = await post(page, `/api/skills/${skill.id}/draft/publish`, { versionLabel: label, version: (await saved.json()).version })
    expect(published.status(), await published.text()).toBe(200)
    if (label === '1.1.0') {
      const served = await post(page, `/api/skills/${skill.id}/serve`, { versionLabel: label, version: (await getJson(page, `/api/skills/${skill.id}`)).version })
      expect(served.status(), await served.text()).toBe(200)
    }
  }
  return skill
}

test('the skill pages pass axe in the three themes and at three widths, and work with the keyboard (B-97)', async ({ page }) => {
  await login(page, 'rag-department-admin')
  const skill = await aSkill(page)
  const assistant = ((await getJson(page, '/api/assistants')).items ?? []).find((a: { state: string }) => a.state !== 'archived')
  /** Opens a dialog or drawer, scans it, and closes it with Esc (nothing is changed). */
  const scanDialog = async (label: string, open: () => Promise<void>) => {
    await open()
    await expect(page.getByRole('dialog')).toBeVisible()
    await scan(page, label)
    await page.keyboard.press('Escape')
    await expect(page.getByRole('dialog')).toHaveCount(0)
  }
  for (const theme of themes) {
    await page.evaluate(([key, value]) => localStorage.setItem(key, value), [themeStorageKey, theme])
    for (const width of [1280, 768, 390]) {
      await page.setViewportSize({ width, height: 900 })
      for (const tab of ['', '?tab=versions', '?tab=sharing']) {
        await ready(page, `/skills/${skill.id}${tab}`)
        await expect(page.locator('html')).toHaveAttribute('data-theme', theme)
        await scan(page, `skill ${theme} ${width}px ${tab || 'draft'}`)
        const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1)
        expect.soft(overflow, `${width}px: skill ${tab || 'draft'}`).toBe(false)
      }
    }
    // The dialogs, the row menu, the save bar with Discard, Create skill and the assistant's Add a skill, in each theme.
    await page.setViewportSize({ width: 1280, height: 900 })
    await ready(page, `/skills/${skill.id}`)
    await page.getByRole('button', { name: 'Add test question' }).click()
    await page.getByRole('textbox', { name: /^Question \d+: Question$/ }).last().fill('Behöver jag bygglov för ett plank?')
    await expect(page.getByRole('region', { name: 'Unsaved changes' })).toBeVisible()
    await scan(page, `skill draft with unsaved changes ${theme}`)
    await page.getByRole('region', { name: 'Unsaved changes' }).getByRole('button', { name: 'Discard' }).click()
    await expect(page.getByRole('dialog')).toBeVisible()
    await scan(page, `skill discard dialog ${theme}`)
    await page.getByRole('dialog').getByRole('button', { name: 'Discard' }).click()
    await expect(page.getByRole('region', { name: 'Unsaved changes' })).toHaveCount(0)
    await scanDialog(`skill publish dialog ${theme}`, () => page.getByRole('main').getByRole('button', { name: 'Publish draft' }).click())
    await ready(page, `/skills/${skill.id}?tab=versions`)
    await scanDialog(`skill serve dialog ${theme}`, () => page.getByRole('button', { name: 'Serve', exact: true }).click())
    await scanDialog(`skill roll back dialog ${theme}`, () => page.getByRole('button', { name: 'Roll back', exact: true }).click())
    const rowMenu = page.getByRole('button', { name: 'Actions for version 1.0.0' })
    await rowMenu.click()
    await expect(page.getByRole('menu')).toBeVisible()
    await scan(page, `skill version row menu ${theme}`)
    await page.keyboard.press('Escape')
    await expect(rowMenu).toBeFocused()
    await scanDialog(`skill retire dialog ${theme}`, async () => {
      await rowMenu.click()
      await page.getByRole('menuitem', { name: 'Retire' }).click()
    })
    await ready(page, '/skills')
    await scanDialog(`create skill drawer ${theme}`, () => page.getByRole('main').getByRole('button', { name: 'Create skill' }).click())
    if (assistant) {
      await ready(page, `/assistants/${assistant.id}`)
      await scanDialog(`add a skill drawer ${theme}`, () => page.getByRole('button', { name: 'Add skill' }).click())
    }
  }
  // The keyboard: the tabs by arrow keys, a test question added and typed, the save bar's Discard.
  await ready(page, `/skills/${skill.id}`)
  const draftTab = page.getByRole('tab', { name: 'Draft' })
  await draftTab.focus()
  await page.keyboard.press('ArrowRight')
  await expect(page.getByRole('tab', { name: 'Versions' })).toBeFocused()
  await expect(page.getByRole('tab', { name: 'Versions' })).toHaveAttribute('aria-selected', 'true')
  await page.keyboard.press('ArrowLeft')
  await expect(draftTab).toHaveAttribute('aria-selected', 'true')
  await page.getByRole('button', { name: 'Add test question' }).focus()
  await page.keyboard.press('Enter')
  await page.getByRole('textbox', { name: /^Question \d+: Question$/ }).last().focus()
  await page.keyboard.type('Behöver jag bygglov för en altan?')
  await expect(page.getByRole('region', { name: 'Unsaved changes' })).toBeVisible()
  await page.getByRole('region', { name: 'Unsaved changes' }).getByRole('button', { name: 'Discard' }).focus()
  await page.keyboard.press('Enter')
  await page.getByRole('dialog').getByRole('button', { name: 'Discard' }).focus()
  await page.keyboard.press('Enter')
  await expect(page.getByRole('region', { name: 'Unsaved changes' })).toHaveCount(0)
})
