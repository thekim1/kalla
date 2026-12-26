import { expect, test, type Browser, type Page } from '@playwright/test'
import { adminUiUrl, fixtureSiteUrl, getJson, login, post, put, ready, scan, watchCsp } from '../helpers'

const themes = ['light', 'dark', 'lumen'] as const
const themeStorageKey = 'ume-theme'

/** Every page of src/admin-ui/src/router (and platform/routes.ts), plus the 404 page. Keep in sync with the router. */
const listPages = ['/', '/map', '/map?view=drawing', '/collections', '/assistants', '/skills', '/tool-servers', '/feedback', '/audit', '/organisation',
  '/plattform/clients', '/plattform/clients?tab=keys', '/plattform/settings', '/plattform/settings/crawl', '/plattform/settings/data-protection', '/plattform/settings/pii',
  '/plattform/settings/site-profiles', '/plattform/settings/admin-assistant', '/plattform/gateway-models', '/plattform/health', '/help', '/forbidden', '/no-such-page']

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
  // A tool server when one exists (the tool servers test below registers one).
  const server = await first('/api/tool-servers')
  if (server) pages.push(`/tool-servers/${server.id}`)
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
  // The Sharing tab's Access over MCP with a group added and not saved: its row, the save bar, then Discard.
  const access = page.getByRole('region', { name: 'Access over MCP' })
  await expect(access.getByText('Which MCP clients may search this knowledge base?')).toBeVisible()
  await access.getByRole('textbox', { name: 'Add group' }).fill('e2e-group')
  await access.getByRole('textbox', { name: 'Add group' }).press('Enter')
  await expect(access.getByRole('listitem').filter({ hasText: 'e2e-group' })).toBeVisible()
  await expect(access.getByRole('button', { name: 'Remove e2e-group' })).toBeVisible()
  await scan(page, "the Sharing tab's Access over MCP with an unsaved group")
  await page.getByRole('button', { name: 'Discard' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Discard' }).click()
  await expect(access.getByText('e2e-group')).toBeHidden()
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

// The admin assistant's Writes switch and the audit log's origin (admin design §18.11, §18.13, §18.14). The stack's assistant
// is off and its audit log has no entry through the assistant, so this test answers the section's GET and the audit list
// itself: the section on with writes on, and one entry through the assistant beside one made on the pages.
const assistantOn = { model: 'fors/chat-eu', ceiling: 'Eu', gatewayKeyId: null, limits: { maxToolCalls: 8, maxSeconds: 60, maxCostUsd: 0.05 }, writes: 'on', enabled: true, version: '1' }
const auditEntry = (id: number, origin: string | null) => ({
  id, timestamp: new Date().toISOString(), actor: 'o-anna', actorName: 'Anna Andersson', action: 'pause', entityType: 'source', entityId: '00000000-0000-0000-0000-000000000005',
  entityName: 'www.umea.se', entityExists: false, service: 'kalla-admin', departmentId: null, classification: 'public', configVersion: null, reason: null, origin,
})

test('the Writes switch and the audit log\'s origin filter pass axe in the three themes at 1,280 and 390 px (admin design §18.13, §18.14)', async ({ page }) => {
  await login(page, 'rag-platform-admin')
  await page.route(url => url.pathname === '/api/settings/admin-assistant', route =>
    route.request().method() === 'GET' ? route.fulfill({ json: assistantOn }) : route.fallback())
  await page.route(url => url.pathname === '/api/audit', route => {
    const origin = new URL(route.request().url()).searchParams.get('origin')
    expect.soft(origin, 'the origin filter as the API takes it').toBe('admin-assistant')
    return route.fulfill({ json: { items: [auditEntry(2, 'admin-assistant')], next: null } })
  })
  for (const theme of themes) {
    await page.evaluate(([key, value]) => localStorage.setItem(key, value), [themeStorageKey, theme])
    for (const width of [1280, 390]) {
      const where = `${theme} at ${width}px`
      await page.setViewportSize({ width, height: 900 })

      await ready(page, '/plattform/settings/admin-assistant')
      const writes = page.getByRole('switch', { name: 'Let the assistant propose changes' })
      await expect(writes).toHaveAttribute('aria-checked', 'true')
      await expect(page.getByText('The assistant can then propose changes; each one is shown first and runs only when the person confirms it, as that person.')).toBeVisible()
      await writes.focus()
      await page.keyboard.press('Space')
      await expect(writes).toHaveAttribute('aria-checked', 'false')
      await expect(page.getByRole('region', { name: 'Unsaved changes' })).toBeVisible()
      await scan(page, `the Admin assistant section with the Writes switch, ${where}`)
      // Back as loaded, so leaving the page asks nothing.
      await page.keyboard.press('Space')
      await expect(writes).toHaveAttribute('aria-checked', 'true')
      await expect(page.getByRole('region', { name: 'Unsaved changes' })).toBeHidden()

      await ready(page, '/audit?origin=admin-assistant')
      await expect(page.getByRole('search').getByRole('combobox', { name: 'Origin:' })).toHaveValue('admin-assistant')
      await expect(page.getByRole('main').getByText('via the assistant')).toBeVisible()
      await page.waitForLoadState('networkidle')
      await scan(page, `the audit log filtered by origin, ${where}`)
    }
  }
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

// The admin assistant's proposal card (admin design §18.13, B-115). Until the server has write tools (B-114) no real turn
// proposes anything, so this test answers the capabilities (writes on), the chat (one scripted turn per question, each
// ending in confirmation_required) and the confirmation route (one scripted answer per action) itself with page.route.
// The turns leave one card in each state in the transcript: replaced, rejected, changed by someone else, refused (writes
// off, 403, a validation refusal), gone, expired, one that changes nothing (rejected) and applied; the first card, while
// it waits, carries a long text diff and a warning. As the real tools send them, each card's rows mix the change with
// facts whose value stays the same (shown once). The titles are the server's; the row labels are the script's own and
// are not asserted. With B-114 in, the chat can be the FakeGateway's `fake-tools:propose <tool> <id>` instead.
const sse = (events: [string, unknown][]) => events.map(([event, data]) => `event: ${event}\ndata: ${JSON.stringify(data)}\n\n`).join('')
const proposalDone = { conversationId: '00000000-0000-0000-0000-0000000000c2', turnId: '00000000-0000-0000-0000-0000000000t2', outcome: 'proposed', model: 'fors/chat-eu', residency: 'Eu', ceiling: 'Eu', inputTokens: 900, outputTokens: 40, costUsd: 0.0012, costEstimated: true }
const supportRoute = '/assistants/00000000-0000-0000-0000-000000000001'
const sourceRoute = '/sources/00000000-0000-0000-0000-000000000005'
const instructionsBefore = Array.from({ length: 30 }, (_, i) => `Rule ${i + 1}: answer in plain Swedish and name the page you used.`)
const instructionsAfter = instructionsBefore.map((line, i) => (i === 3 ? 'Rule 4: answer in two sentences at most, then offer the page.' : i === 21 ? 'Rule 22: never guess an opening hour.' : line))
// Real instructions are often one long paragraph; a model appends a sentence. The card marks the new words inside the pair.
const notFoundBefore = 'When the knowledge bases hold no answer, say so plainly in one sentence, do not guess, do not refer to pages you have not been given, and suggest that the resident asks Kontaktcenter, who can answer questions about building permits, fees and opening hours by phone or at the reception in the town hall on weekdays.'
const notFoundAfter = `${notFoundBefore} Give the phone number 090-16 10 00.`
interface CardStep {
  question: string
  title: string
  route: string
  changes: { label: string; before: string | null; after: string | null }[]
  warnings?: string[]
  /** Seconds until it expires; negative: expired on arrival. */
  expiresIn?: number
  /** The click, and the confirmation route's answer to it. */
  decide?: { decision: 'apply' | 'reject'; status: number; json?: unknown }
  /** The card's state at the end. */
  state: string
}
const sourceFacts = [
  { label: 'Knowledge base', before: 'Bygglov', after: 'Bygglov' },
  { label: 'Schedule', before: 'Every Saturday at 01:00', after: 'Every Saturday at 01:00' },
]
const pauseChange = [{ label: 'State', before: 'Active', after: 'Paused' }, ...sourceFacts, { label: 'Next scheduled run', before: '6 Dec 2026, 01:00', after: null }]
const resumeChange = [{ label: 'State', before: 'Paused', after: 'Active' }, ...sourceFacts, { label: 'Next scheduled run', before: null, after: '6 Dec 2026, 01:00' }]
const cardSteps: CardStep[] = [
  {
    question: 'Tighten the instructions of Support', title: 'Save these changes to the draft?', route: supportRoute,
    changes: [
      { label: 'Instructions', before: instructionsBefore.join('\n'), after: instructionsAfter.join('\n') },
      { label: 'Model', before: 'fors/chat-eu', after: 'fors/chat' },
      { label: 'When nothing is found', before: notFoundBefore, after: notFoundAfter },
      { label: 'Knowledge bases', before: 'Bygglov, Detaljplaner', after: 'Bygglov, Detaljplaner' },
    ],
    warnings: ['Check this change on its page before you apply it.'], state: 'replaced',
  },
  { question: 'Pause www.umea.se instead', title: 'Pause this source?', route: sourceRoute, changes: pauseChange, decide: { decision: 'reject', status: 204 }, state: 'rejected' },
  { question: 'Pause it after all', title: 'Pause this source?', route: sourceRoute, changes: pauseChange, decide: { decision: 'apply', status: 409, json: { status: 409, code: 'concurrent_change' } }, state: 'changed' },
  { question: 'Pause it again', title: 'Pause this source?', route: sourceRoute, changes: pauseChange, decide: { decision: 'apply', status: 409, json: { status: 409, code: 'admin_assistant_writes_off' } }, state: 'refused' },
  { question: 'Cancel the running sync', title: 'Cancel this run?', route: sourceRoute, changes: [{ label: 'State', before: 'Running', after: 'Cancelled' }, { label: 'Phase', before: 'Crawling', after: 'Crawling' }, { label: 'Progress', before: '120 of 400 pages', after: '120 of 400 pages' }], decide: { decision: 'apply', status: 403 }, state: 'refused' },
  { question: 'Pause the uploads', title: 'Pause this source?', route: sourceRoute, changes: pauseChange, decide: { decision: 'apply', status: 422, json: { status: 422, code: 'source_not_pausable' } }, state: 'refused' },
  { question: 'Resume www.umea.se', title: 'Resume this source?', route: sourceRoute, changes: resumeChange, decide: { decision: 'apply', status: 404, json: { status: 404, code: 'action_gone' } }, state: 'gone' },
  { question: 'Sync it now', title: 'Sync this source now?', route: sourceRoute, changes: [{ label: 'Next run', before: null, after: 'Now' }, ...sourceFacts], expiresIn: -1, state: 'expired' },
  {
    // A card that changes nothing: every row keeps its value.
    question: 'Pause it once more', title: 'Pause this source?', route: sourceRoute,
    changes: [{ label: 'State', before: 'Paused', after: 'Paused' }, ...sourceFacts], warnings: ['The source is already paused.'],
    decide: { decision: 'reject', status: 204 }, state: 'rejected',
  },
  {
    question: 'Pause www.umea.se', title: 'Pause this source?', route: sourceRoute, changes: pauseChange,
    decide: { decision: 'apply', status: 200, json: { target: { id: '00000000-0000-0000-0000-000000000005', name: 'www.umea.se', route: sourceRoute }, route: sourceRoute, summary: 'The source is paused.' } },
    state: 'applied',
  },
]
const actionId = (round: number, step: number) => `00000000-0000-0000-0000-${String(round).padStart(6, '0')}${String(step).padStart(6, '0')}`

test('the proposal card passes axe in each state, docked at 1,600 px and as a drawer at 1,440, 390 and 320 px, in the three themes (admin design §18.13)', async ({ page }) => {
  const csp = watchCsp(page)
  await login(page, 'rag-department-admin')
  await page.route('**/api/admin-assistant/capabilities', route => route.fulfill({ json: { enabled: true, model: 'fors/chat-eu', ceiling: 'Eu', writes: true, tools: ['get_overview', 'pause_source', 'resume_source', 'sync_source', 'cancel_run', 'save_assistant_draft'] } }))
  let round = 0
  let turn = 0
  await page.route('**/api/admin-assistant/chat', route => {
    const index = turn++
    const step = cardSteps[index]!
    const card = {
      actionId: actionId(round, index), tool: 'pause_source', title: step.title, target: { name: step.route === supportRoute ? 'Support' : 'www.umea.se', route: step.route },
      changes: step.changes, warnings: step.warnings ?? [], expiresAt: new Date(Date.now() + (step.expiresIn ?? 300) * 1000).toISOString(),
    }
    return route.fulfill({
      status: 200, contentType: 'text/event-stream',
      body: sse([
        ['status', { step: 'admin-assistant-1', description: 'Preparing a proposal…', done: false }],
        ['confirmation_required', card],
        ['delta', { text: 'I have proposed the change. It runs only when you apply it.' }],
        ['done', proposalDone],
      ]),
    })
  })
  await page.route('**/api/admin-assistant/actions/*', route => {
    const request = route.request()
    const decide = cardSteps.find((_, i) => request.url().endsWith(`/${actionId(round, i)}`))?.decide
    // The browser sends the action's id and the decision only, with the antiforgery header of every POST.
    expect.soft(request.postDataJSON(), 'the confirmation body').toEqual({ decision: decide?.decision })
    expect.soft(request.headers()['x-xsrf-token'], 'the confirmation XSRF header').toBeTruthy()
    if (!decide) return route.fulfill({ status: 404, contentType: 'application/problem+json', body: JSON.stringify({ status: 404, code: 'action_gone' }) })
    if (decide.status === 204) return route.fulfill({ status: 204 })
    return decide.json
      ? route.fulfill({ status: decide.status, contentType: decide.status < 300 ? 'application/json' : 'application/problem+json', body: JSON.stringify(decide.json) })
      : route.fulfill({ status: decide.status })
  })
  for (const theme of themes) {
    await page.evaluate(([key, value]) => localStorage.setItem(key, value), [themeStorageKey, theme])
    for (const width of [1600, 1440, 390, 320]) {
      round++
      turn = 0
      const docked = width >= 1536
      const where = `${theme} at ${width}px`
      await page.setViewportSize({ width, height: 900 })
      await ready(page, '/assistants')
      await page.getByRole('button', { name: 'Assistant', exact: true }).click()
      const panel = docked ? page.getByRole('complementary', { name: 'Admin assistant' }) : page.getByRole('dialog', { name: 'Admin assistant' })
      const input = panel.getByRole('textbox', { name: 'Ask the assistant' })
      const cards = panel.locator('[data-test=proposal-card]')

      for (const [index, step] of cardSteps.entries()) {
        await input.fill(step.question)
        await input.press('Enter')
        await expect(cards).toHaveCount(index + 1)
        await expect(panel.getByRole('button', { name: 'Stop' })).toHaveCount(0)
        const card = cards.nth(index)
        // A card never takes focus: it stays in the input.
        await expect(input, `${where}: focus stays in the input when card ${index + 1} appears`).toBeFocused()
        if (index === 0) {
          await expect(card).toHaveAttribute('data-state', 'waiting')
          await expect(panel.getByRole('group', { name: step.title })).toBeVisible()
          await expect(card.getByRole('table')).toBeVisible()
          // A replaced line marks its differing words: deleted in the removed line, inserted in the added one.
          await expect(card.locator('[data-test=proposal-diff] [data-kind=removed] del').first()).toBeVisible()
          await expect(card.locator('[data-test=proposal-diff] [data-kind=added] ins')).not.toHaveCount(0)
          await expect(card.getByText('Expires in 5 minutes')).toBeVisible()
          await expect(panel.getByRole('log')).toContainText(`The assistant proposes a change: ${step.title}`)
          // Enter in the input never applies: with the input empty it does nothing at all.
          await input.press('Enter')
          await expect(card).toHaveAttribute('data-state', 'waiting')
          await scan(page, `the proposal card, waiting, with a folded diff and a warning, ${where}`)
          await card.getByRole('button', { name: /^Show all \d+ lines$/ }).click()
          await scan(page, `the proposal card, waiting, with the diff unfolded, ${where}`)
          continue
        }
        if (step.decide) {
          await card.getByRole('button', { name: step.decide.decision === 'apply' ? 'Apply' : 'Reject', exact: true }).click()
          // The buttons are gone; focus is on the card's state line rather than lost.
          await expect(card.getByRole('status')).toBeFocused()
        }
        await expect(card, `${where}: card ${index + 1}`).toHaveAttribute('data-state', step.state)
        if (index === 1) await expect(cards.first(), `${where}: a newer proposal replaces the waiting one`).toHaveAttribute('data-state', 'replaced')
      }

      // No card in any of these states can be applied; each says what happened instead.
      await expect(cards.getByRole('button', { name: 'Apply', exact: true })).toHaveCount(0)
      await expect(cards.nth(2).getByRole('button', { name: 'Preview again' })).toBeVisible()
      await expect(cards.nth(7).getByRole('button', { name: 'Ask again' })).toBeVisible()
      // A fact is shown once, across both columns; a card of facts alone has no Before and After and says it changes nothing.
      await expect(cards.nth(1).locator('[data-test=proposal-context]')).toHaveCount(2)
      await expect(cards.nth(8).locator('thead')).toHaveCount(0)
      await expect(cards.nth(8).locator('caption')).toBeVisible()
      await expect(cards.nth(9).locator('[data-test=proposal-result]')).toHaveAttribute('href', sourceRoute)
      await scan(page, `the proposal cards in every state, ${where}`)
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1)
      expect.soft(overflow, `${where}: no sideways scrolling with the cards`).toBe(false)

      // Closed again, so the next width's page load does not find the docked panel open.
      await input.focus()
      await page.keyboard.press('Escape')
      await expect(panel).toBeHidden()
    }
  }
  expect(csp, 'Content-Security-Policy violations').toEqual([])
})

test('the publish plan passes axe as a table and as one sentence, in the three themes at 1,440, 390 and 320 px (admin design §6.6, B-102)', async ({ page }) => {
  test.setTimeout(240_000)
  await login(page, 'rag-platform-admin')
  // The demo seed's knowledge base: an upload source of Markdown documents on the platform's files pipeline.
  const demo = ((await getJson(page, '/api/collections')).items ?? []).find((c: { name: string }) => c.name === 'Exempelkommun')
  test.skip(!demo, 'needs the demo seed (scripts/Start-E2E.ps1)')
  const source = await getJson(page, `/api/sources/${(await getJson(page, `/api/collections/${demo.id}/sources`))[0].id}`)
  // The published values: the published version's parameters, the template's defaults for those it leaves out.
  const pipeline = await getJson(page, `/api/pipelines/${source.pipelineId}`)
  const definition = pipeline.versions.find((v: { id: string }) => v.id === pipeline.publishedVersionId).definition
  const schema = (await getJson(page, `/api/templates/${definition.template}/versions/${definition.templateVersion}`)).paramsSchema.properties
  const value = (name: string) => String(definition.params[name] ?? schema[name].default)
  const published = { chunkTokens: value('chunkTokens'), ocr: value('ocr') }

  /** Plans a publication through the source page's drawer with these values and waits for the plan on its page. */
  const plan = async (values: (p: { chunkTokens: string; ocr: string }) => { chunkTokens: string; ocr: string }) => {
    await page.setViewportSize({ width: 1440, height: 900 })
    await ready(page, `/sources/${source.id}`)
    await page.getByRole('main').getByRole('button', { name: 'Edit processing' }).click()
    const drawer = page.getByRole('dialog', { name: 'Edit processing' })
    const chunk = drawer.getByRole('textbox', { name: 'Passage length (tokens)' })
    const ocr = drawer.getByRole('combobox', { name: 'Text recognition in scanned documents' })
    const next = values(published)
    await chunk.fill(next.chunkTokens)
    await ocr.selectOption(next.ocr)
    await drawer.getByRole('button', { name: 'Publish…' }).click()
    await expect(page).toHaveURL(/\/publications\//)
    await expect(page.getByText('Working out what needs processing again')).toHaveCount(0, { timeout: 120_000 })
    return new URL(page.url()).pathname
  }
  const scanAll = async (path: string, label: string) => {
    for (const theme of themes) {
      await page.evaluate(([key, value]) => localStorage.setItem(key, value), [themeStorageKey, theme])
      for (const width of [1440, 390, 320]) {
        await page.setViewportSize({ width, height: 900 })
        await ready(page, path)
        await expect(page.locator('html')).toHaveAttribute('data-theme', theme)
        await scan(page, `${label} ${theme} ${width}px`)
        const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1)
        expect.soft(overflow, `${width}px: ${label}`).toBe(false)
      }
    }
  }
  // A changed passage length and OCR mode: the Markdown documents start again from Passages (OCR applies to the
  // parser's documents only), so the table has one row, no Pages to read and no LLM tokens, and a total line.
  const otherOcr = (ocr: string) => (ocr === 'force' ? 'off' : 'force')
  const tablePath = await plan((p) => ({ chunkTokens: p.chunkTokens === '500' ? '600' : '500', ocr: otherOcr(p.ocr) }))
  const table = page.getByRole('table', { name: 'Documents processed again, by the step they start from' })
  await expect(table).toBeVisible()
  await expect(table.getByRole('columnheader')).toHaveText(['Starts from', 'Documents', 'Embedding tokens', 'Time'])
  await expect(table.locator('tbody').getByRole('rowheader')).toHaveText(['Passages'])
  await expect(table.locator('tfoot').getByRole('rowheader')).toHaveText('Total')
  await expect(table.getByRole('link')).toHaveCount(0)
  await expect(page.getByText('Estimated cost')).toBeVisible()
  await scanAll(tablePath, 'publish plan table')

  // Only the OCR mode changed: no document needs new work, the plan is that sentence alone and Confirm stays available.
  await page.evaluate(([key]) => localStorage.removeItem(key), [themeStorageKey])
  const sentencePath = await plan((p) => ({ chunkTokens: p.chunkTokens, ocr: otherOcr(p.ocr) }))
  await expect(page.getByRole('table')).toHaveCount(0)
  await expect(page.getByText(/^[\d\s\u00a0]+ documents? needs? no new work\.$/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Confirm' })).toBeEnabled()
  await scanAll(sentencePath, 'publish plan without groups')
  await page.evaluate(([key]) => localStorage.removeItem(key), [themeStorageKey])
})

test('the source page passes axe and target size with its runs and processing in the three themes at 390 and 320 px (admin design §10.1)', async ({ page }) => {
  await login(page, 'rag-department-admin')
  // One source of each type that has a run: the pilot journey's website and the demo seed's files.
  const sources = new Map<string, string>()
  for (const collection of (await getJson(page, '/api/collections')).items ?? []) {
    for (const source of await getJson(page, `/api/collections/${collection.id}/sources`)) {
      if (source.lastRun && !sources.has(source.type)) sources.set(source.type, source.id)
    }
  }
  expect([...sources.keys()], 'a website source with a run (the pilot journey) and an upload source with one (the demo seed)')
    .toEqual(expect.arrayContaining(['crawl', 'upload']))
  for (const theme of themes) {
    await page.evaluate(([key, value]) => localStorage.setItem(key, value), [themeStorageKey, theme])
    for (const [type, id] of sources) {
      for (const width of [390, 320]) {
        await page.setViewportSize({ width, height: 900 })
        await ready(page, `/sources/${id}`)
        await expect(page.locator('html')).toHaveAttribute('data-theme', theme)
        // Both cards load after the page's title: the scan has to see their links.
        await expect(page.getByRole('table', { name: 'Runs' }).getByRole('row').nth(1).getByRole('link').first()).toBeVisible()
        await expect(page.getByRole('link', { name: 'Edit on the Topics tab' })).toBeVisible()
        await scan(page, `the ${type} source page, ${theme} at ${width}px`)
        // Free space around a small target holds only until it is scrolled beside the phone's fixed bottom bar, so these
        // links are 24 px themselves, wherever the page is scrolled to.
        const links = await page.locator('main').getByRole('table', { name: 'Runs' }).getByRole('link')
          .or(page.getByRole('link', { name: 'Edit on the Topics tab' })).all()
        for (const link of links) {
          const box = await link.boundingBox()
          expect.soft(box?.height, `${type}, ${theme} at ${width}px: the height of "${await link.innerText()}"`).toBeGreaterThanOrEqual(24)
        }
      }
    }
  }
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

/**
 * Switches `Settings.AdminAssistant.Handbook` on (off by default, admin design §19.1) as the platform administrator, in a context of
 * its own, the rest of the group as it is.
 */
async function switchHandbookOn(browser: Browser): Promise<void> {
  const context = await browser.newContext({ baseURL: adminUiUrl, ignoreHTTPSErrors: true })
  try {
    const admin = await context.newPage()
    await login(admin, 'rag-platform-admin')
    const current = await getJson(admin, '/api/settings/admin-assistant')
    if (current.handbook === 'on') return
    const saved = await put(admin, '/api/settings/admin-assistant', {
      model: current.model ?? '', ceiling: current.ceiling ?? '', gatewayKeyId: current.gatewayKeyId ?? null, limits: current.limits,
      writes: current.writes, handbook: 'on', version: current.version,
    })
    expect(saved.status(), `PUT /api/settings/admin-assistant: ${await saved.text()}`).toBe(200)
  } finally {
    await context.close()
  }
}

test('Help passes axe on its contents, a page and its search results in each theme at 1,440, 390 and 320 px, and is reached and read with the keyboard (admin design §19.4, B-118)', async ({ page, browser }) => {
  await switchHandbookOn(browser)
  await login(page, 'rag-viewer')
  const handbook = await getJson(page, '/api/handbook')
  expect(handbook.available, 'kalla-admin serves the handbook (Handbook:Path names a bundle: generate.py --bundle)').toBe(true)
  // The search box shows once the handbook's sync and the worker have made its knowledge base live (FakeGateway's vectors).
  await expect.poll(async () => (await getJson(page, '/api/handbook')).search, { message: 'the handbook search is available', timeout: 240_000, intervals: [5_000] }).toBe(true)
  const toc = page.getByRole('navigation', { name: 'On this page' })
  const searchBox = page.getByRole('searchbox', { name: 'Search the handbook' })
  for (const theme of themes) {
    await page.evaluate(([key, value]) => localStorage.setItem(key, value), [themeStorageKey, theme])
    for (const width of [1440, 390, 320]) {
      await page.setViewportSize({ width, height: 900 })
      const label = `${theme} at ${width}px`
      await ready(page, '/help')
      await expect(page.locator('html')).toHaveAttribute('data-theme', theme)
      await expect(page.getByRole('heading', { level: 2, name: 'Pages of the admin' })).toBeVisible()
      await scan(page, `Help's contents, ${label}`)
      await searchBox.fill('Why is publish greyed out')
      await searchBox.press('Enter')
      await expect(page.getByRole('region', { name: 'Search results' })).toBeVisible()
      await scan(page, `Help's search results, ${label}`)
      await ready(page, '/help/pages/assistants')
      await expect(toc).toBeVisible()
      await expect(page.getByText(/^Handbook version /)).toBeVisible()
      await scan(page, `a Help page, ${label}`)
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1)
      expect.soft(overflow, `${label}: no sideways scrolling on a Help page`).toBe(false)
    }
  }

  // A page header's ⋯ menu opens the route's page; from the table of contents a section opens and takes the focus.
  await page.setViewportSize({ width: 1440, height: 900 })
  await ready(page, '/collections')
  const more = page.getByRole('button', { name: /^More actions for / })
  await more.focus()
  await page.keyboard.press('Enter')
  await expect(page.getByRole('menuitem', { name: 'Help' })).toBeVisible()
  await page.keyboard.press('End')
  await expect(page.getByRole('menuitem', { name: 'Help' })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(page).toHaveURL(/\/help\/pages\/collections$/)
  await expect(page.locator('#page-title')).toHaveText('Knowledge bases')
  const section = toc.getByRole('link').first()
  await section.focus()
  await page.keyboard.press('Enter')
  const id = new URL(page.url()).hash.slice(1)
  expect(id, 'the table of contents links to a section').not.toBe('')
  await expect(page.locator(`[id="${id}"]`)).toBeFocused()
  // Back to the contents by the breadcrumb.
  await page.getByRole('navigation', { name: 'Breadcrumb' }).getByRole('link', { name: 'Help' }).click()
  await expect(page).toHaveURL(/\/help$/)

  // The search with the keyboard: Enter searches, a result opens its section with the focus on it; the words stay out of the address.
  await searchBox.focus()
  await page.keyboard.type('knowledge base')
  await page.keyboard.press('Enter')
  const results = page.getByRole('region', { name: 'Search results' })
  const first = results.getByRole('link').first()
  await expect(first).toBeVisible()
  await expect(page).toHaveURL(/\/help$/)
  await first.focus()
  await page.keyboard.press('Enter')
  await expect(page).toHaveURL(/\/help\/[^?]+$/)
  const target = new URL(page.url()).hash.slice(1)
  if (target) await expect(page.locator(`[id="${target}"]`)).toBeFocused()
  else await expect(page.locator('#page-title')).toBeFocused()

  // Help from the user menu opens the contents.
  await ready(page, '/collections')
  await page.getByRole('button', { name: /account menu$/ }).click()
  await page.getByRole('menu', { name: 'Your account' }).getByRole('menuitem', { name: 'Help' }).click()
  await expect(page).toHaveURL(/\/help$/)
  await scan(page, 'Help from the user menu')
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

/**
 * The stack's kalla-mcp-kommun registered once as a tool server (B-98) and discovered, so its two tools wait for approval and
 * the page has tools, Review and the planned changes; discovery may fail on a stack without the server, and the pages are
 * scanned all the same.
 */
async function aToolServer(page: Page): Promise<{ id: string }> {
  const mine = ((await getJson(page, '/api/tool-servers?q=a11y')).items ?? [])[0]
  if (mine) return mine
  const department = (await getJson(page, '/api/organisation/departments'))[0]
  const created = await post(page, '/api/tool-servers', {
    name: 'Tillgänglighetstest verktyg', slug: 'a11y', url: process.env.MCP_KOMMUN_URL ?? 'https://localhost:7405/mcp', scope: 'kalla-mcp-kommun',
    clearance: 'internal', resultClassification: 'internal', residency: 'OnPrem', containsThirdPartyText: false, ownerDepartmentId: department.id,
    systemOwnerSubjects: ['a11y-owner'],
  })
  expect(created.status(), await created.text()).toBe(201)
  const server = await created.json()
  await post(page, `/api/tool-servers/${server.id}/discover`)
  return server
}

test('the tool server pages pass axe in the three themes and at three widths, and work with the keyboard (B-98)', async ({ page }) => {
  await login(page, 'rag-platform-admin')
  const server = await aToolServer(page)
  const tools = (await getJson(page, `/api/tool-servers/${server.id}`)).tools ?? []
  const assistant = ((await getJson(page, '/api/assistants')).items ?? []).find((a: { state: string }) => a.state !== 'archived')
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
      for (const path of ['/tool-servers', `/tool-servers/${server.id}`]) {
        await ready(page, path)
        await expect(page.locator('html')).toHaveAttribute('data-theme', theme)
        await scan(page, `tool servers ${theme} ${width}px ${path}`)
        const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1)
        expect.soft(overflow, `${width}px: ${path}`).toBe(false)
      }
    }
    await page.setViewportSize({ width: 1280, height: 900 })
    await ready(page, '/tool-servers')
    await scanDialog(`register server drawer ${theme}`, () => page.getByRole('main').getByRole('button', { name: 'Register server' }).click())
    await ready(page, `/tool-servers/${server.id}`)
    await scanDialog(`edit server drawer ${theme}`, () => page.getByRole('button', { name: 'Edit server' }).click())
    if (tools.length) {
      const name = tools[0].name
      await scanDialog(`access drawer ${theme}`, () => page.getByRole('button', { name: `Access to ${name}` }).click())
      const review = page.getByRole('button', { name: `Review the definition of ${name}` })
      if (await review.count()) {
        await scanDialog(`definition drawer ${theme}`, async () => {
          await review.first().click()
          await expect(page.getByTestId('schema')).not.toBeEmpty() // the definition has loaded: the boxes that scroll are there
        })
      }
    }
    if (assistant) {
      await ready(page, `/assistants/${assistant.id}`)
      await scanDialog(`add a tool drawer ${theme}`, () => page.getByRole('button', { name: 'Add tool' }).click())
    }
  }
  // The keyboard: the connection test, then a definition opened and closed from the tools table.
  await ready(page, `/tool-servers/${server.id}`)
  await page.getByRole('button', { name: 'Test connection' }).focus()
  await page.keyboard.press('Enter')
  await expect(page.getByRole('region', { name: 'Connection test' })).toBeVisible()
  if (tools.length) {
    const review = page.getByRole('button', { name: `Review the definition of ${tools[0].name}` }).first()
    if (await review.count()) {
      await review.focus()
      await page.keyboard.press('Enter')
      await expect(page.getByRole('dialog')).toBeVisible()
      await page.keyboard.press('Escape')
      await expect(review).toBeFocused()
    }
  }
})

test('a website that isn’t open to everyone: added with its answers, refused as Public, approved and ended by a platform admin, and MCP allowed, with axe', async ({ page, browser }) => {
  await login(page, 'rag-department-admin')
  const departments = await getJson(page, '/api/organisation/departments')
  const name = `Personalsidor ${Date.now()}`
  const created = await (await post(page, '/api/collections', { name, departmentId: (departments.items ?? departments)[0].id, classification: 'internal' })).json()
  const noOverflow = async (label: string) =>
    expect.soft(await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1), `${label}: sideways scrolling`).toBe(false)

  // A host of its own that no address leads to: once it is approved, no other source can fetch it.
  const host = `personal-${Date.now()}.example`
  const other = await (await post(page, '/api/collections', { name: `Webben ${Date.now()}`, departmentId: (departments.items ?? departments)[0].id, classification: 'public' })).json()
  const list = (urls: string[]) => ({ type: 'url-list', name: 'Webbsidor', classification: 'public', settings: { urls } })
  const web = await (await post(page, `/api/collections/${other.id}/sources`, list([`${fixtureSiteUrl}/webbplats/`, `https://www.${host}/gammal`]))).json()

  await ready(page, `/collections/${created.id}?tab=content`)
  await page.getByRole('main').getByRole('button', { name: 'Add source' }).click()
  const drawer = page.getByRole('dialog', { name: 'Add source' })
  await drawer.getByRole('radio', { name: /^Address list/ }).check()
  await drawer.getByRole('textbox', { name: 'Name of the source' }).fill('Personalsidor')
  await drawer.getByRole('textbox', { name: 'Addresses' }).fill(`https://${host}/`)
  await expect(drawer.getByTestId('check')).toBeVisible()
  await drawer.getByRole('radio', { name: /^No, not everyone can open it/ }).check()
  await expect(drawer.getByTestId('closed-later')).toBeVisible()
  await expect(drawer.getByTestId('check'), 'nothing is fetched before the approval').toHaveCount(0)
  for (const answer of [/^Some departments or groups/, /^It differs from page to page/]) {
    await drawer.getByRole('radio', { name: answer }).check()
    await expect(drawer.getByTestId('readers-refused')).toBeVisible()
    await expect(drawer.getByRole('button', { name: 'Save', exact: true })).toHaveAttribute('aria-disabled', 'true')
  }
  await scan(page, 'add source: a refused answer')
  await drawer.getByRole('radio', { name: 'Everyone who works here' }).check()
  await drawer.getByRole('button', { name: 'Save', exact: true }).click()
  await expect(drawer.getByText('Tick the box to confirm.')).toHaveCount(2)
  for (const theme of themes) {
    await page.evaluate(value => document.documentElement.setAttribute('data-theme', value), theme)
    for (const width of [1280, 320]) {
      await page.setViewportSize({ width, height: 900 })
      await scan(page, `add source: the confirmations, ${theme} ${width}px`)
      await noOverflow(`add source: the confirmations, ${theme} ${width}px`)
    }
  }
  await page.setViewportSize({ width: 1280, height: 900 })
  // By keyboard: each box with Space, and the fields.
  await drawer.getByRole('checkbox', { name: /^Everyone who can use this knowledge base/ }).press('Space')
  await drawer.getByRole('checkbox', { name: /owner has agreed/ }).press('Space')
  await drawer.getByRole('textbox', { name: 'Agreed by' }).fill('Webbredaktionen')
  await drawer.getByLabel('Date').fill('2026-12-01')
  await expect(drawer.getByText(/Tick the box|Enter who agreed|Enter the date/), 'an answer given has no error left').toHaveCount(0)
  await drawer.getByRole('button', { name: 'Save', exact: true }).press('Enter')
  await expect(drawer).toBeHidden()
  await expect(page.locator('#page-title')).toHaveText('Personalsidor')
  await expect(page.getByRole('main').getByText('Webbredaktionen, 1 Dec 2026')).toBeVisible()
  await expect(page.getByTestId('approval-state')).toContainText('Waits for approval')
  await expect(page.getByTestId('approval-ask')).toBeVisible()
  await expect(page.getByTestId('sync')).toHaveCount(0)
  await scan(page, 'a source that waits for its approval')
  const sourceUrl = new URL(page.url()).pathname
  const id = sourceUrl.split('/').pop()!
  const early = await post(page, `/api/sources/${id}/sync`, {})
  expect([early.status(), (await early.json()).code]).toEqual([409, 'closed_not_approved'])

  // Neither the page nor the API lowers it.
  const now = await getJson(page, `/api/collections/${created.id}`)
  const refused = await put(page, `/api/collections/${created.id}`, { name, classification: 'public', version: now.version })
  expect([refused.status(), (await refused.json()).errorCodes.classification[0].code]).toEqual([400, 'closed_never_public'])
  await ready(page, `/collections/${created.id}?tab=sharing`)
  await expect(page.getByTestId('mcp-switch')).toContainText('Ask a platform administrator.')
  await expect(page.getByTestId('mcp-switch').getByRole('button')).toHaveCount(0)
  await page.getByRole('radio', { name: 'Whole organisation' }).check()
  await expect(page.getByTestId('sharing-closed')).toBeVisible()
  await scan(page, 'sharing: a website that isn’t open to everyone')

  const context = await browser.newContext({ ignoreHTTPSErrors: true, baseURL: adminUiUrl })
  const platform = await context.newPage()
  try {
    await login(platform, 'rag-platform-admin')
    await ready(platform, `/collections/${created.id}?tab=sharing`)
    await platform.getByRole('button', { name: 'Allow MCP clients' }).click()
    const dialog = platform.getByRole('dialog', { name: 'Allow MCP clients to search this knowledge base?' })
    await scan(platform, 'allow MCP clients')
    await dialog.getByRole('button', { name: 'Allow MCP clients' }).click()
    await expect(platform.getByRole('button', { name: 'Stop MCP clients' })).toBeVisible()
    await scan(platform, 'MCP clients allowed')

    // Home says that it waits; the approval names the source that would stop, and takes its confirmation by keyboard.
    await ready(platform, '/')
    await expect(platform.getByText(/Waits for a platform administrator’s approval.*Personalsidor/)).toBeVisible()
    await ready(platform, sourceUrl)
    await platform.getByTestId('approve').press('Enter')
    const approve = platform.getByRole('dialog', { name: 'Approve the website' })
    await expect(approve.getByTestId('conflicts')).toContainText(new RegExp(`Webbsidor in Webben .*: ${host}`))
    await approve.getByTestId('save-approval').press('Enter')
    await expect(approve.getByText('Tick the box to confirm.')).toHaveCount(2)
    for (const theme of themes) {
      await platform.evaluate(value => document.documentElement.setAttribute('data-theme', value), theme)
      for (const width of [1280, 320]) {
        await platform.setViewportSize({ width, height: 900 })
        await scan(platform, `approve the website, ${theme} ${width}px`)
        expect.soft(await platform.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1), `approve, ${theme} ${width}px: sideways scrolling`).toBe(false)
      }
    }
    await platform.setViewportSize({ width: 1280, height: 900 })
    await approve.getByRole('checkbox', { name: 'These sources stop fetching the website.' }).press('Space')
    await approve.getByRole('checkbox', { name: /^I have checked the websites/ }).press('Space')
    await approve.getByTestId('save-approval').press('Enter')
    await expect(approve).toBeHidden()
    await expect(platform.getByTestId('approval-state')).toContainText('Approved')
    await scan(platform, 'an approved website')

    // The other source says what it no longer fetches, on its page and on Home, and nobody adds the website as an open one.
    await ready(page, `/sources/${web.id}`)
    await expect(page.getByTestId('skipped-hosts')).toContainText(`www.${host}`)
    await scan(page, 'a source that skips a reserved website')
    await ready(page, '/')
    await expect(page.getByText(new RegExp(`No longer fetches www\\.${host}`))).toBeVisible()
    const taken = await post(page, `/api/collections/${other.id}/sources`, list([`https://${host}/ny`]))
    expect([taken.status(), (await taken.json()).code]).toEqual([409, 'host_reserved'])

    // Its department's administrator previews it; the address leads nowhere here, and the drawer says so.
    await ready(page, sourceUrl)
    await expect(page.getByTestId('approve')).toHaveCount(0)
    await page.getByTestId('check-website').press('Enter')
    const preview = page.getByRole('dialog', { name: 'Preview pages' })
    await scan(page, 'preview pages of an approved website')
    await preview.getByTestId('run-check').press('Enter')
    await expect(preview.getByRole('region', { name: 'Result of the preview' })).not.toBeEmpty({ timeout: 60_000 })
    await page.keyboard.press('Escape')

    await platform.getByTestId('end-approval').press('Enter')
    const end = platform.getByRole('dialog', { name: 'End the approval of this website?' })
    const atOnce = end.getByRole('checkbox', { name: /^Take the pages out of the answers at once/ })
    await expect(atOnce).not.toBeChecked()
    await atOnce.press('Space')
    await expect(end).toContainText('and the pages leave every answer')
    await scan(platform, 'end the approval, and the answers at once')
    await atOnce.press('Space')
    await end.getByRole('button', { name: 'End the approval' }).press('Enter')
    await expect(platform.getByTestId('approval-state')).toContainText('Approval ended')
    await expect(platform.getByTestId('approval-lead')).toContainText('so nothing is fetched')
    await expect(platform.getByTestId('next-run')).toHaveText('None: the website isn’t approved')
    await scan(platform, 'an approval that has ended')

    // Taken out afterwards, by keyboard: Home and the page say it, and only a new approval brings the pages back.
    await platform.getByTestId('withhold').press('Enter')
    const withhold = platform.getByRole('dialog', { name: 'Take the pages of this website out of the answers?' })
    await scan(platform, 'take the pages out of the answers')
    await withhold.getByRole('button', { name: 'Take the pages out' }).press('Enter')
    await expect(platform.getByTestId('approval-state')).toContainText('Out of the answers')
    await expect(platform.getByTestId('withheld-by')).toBeVisible()
    await expect(platform.getByTestId('withhold')).toHaveCount(0)
    await scan(platform, 'pages out of the answers')
    await ready(page, '/')
    await expect(page.getByText(/and the pages left the answers on .*Personalsidor/)).toBeVisible()
  } finally {
    await context.close()
  }
})

test('a source’s information class: the drawer says what a new one does, the page how many documents are left, and then it can be marked, with axe', async ({ page }) => {
  await login(page, 'rag-department-admin')
  const departments = await getJson(page, '/api/organisation/departments')
  const created = await (await post(page, '/api/collections', { name: `Klassbyte ${Date.now()}`, departmentId: (departments.items ?? departments)[0].id, classification: 'internal' })).json()
  const settings = { urls: [`${fixtureSiteUrl}/webbplats/`, `${fixtureSiteUrl}/webbplats/sidor/library.html`] }
  const source = await (await post(page, `/api/collections/${created.id}/sources`, { type: 'url-list', name: 'Webbplatsen', classification: 'public', settings })).json()
  const documents = async () => (await getJson(page, `/api/collections/${created.id}/sources`)).find((s: { id: string }) => s.id === source.id).documents as number
  await post(page, `/api/sources/${source.id}/sync`, {})
  await expect.poll(documents, { timeout: 120_000 }).toBe(2)

  await ready(page, `/sources/${source.id}`)
  await page.getByTestId('edit-source').click()
  const drawer = page.getByRole('dialog', { name: 'Edit source' })
  await drawer.getByRole('combobox', { name: 'Information class' }).selectOption('internal')
  await drawer.getByRole('button', { name: 'Save' }).press('Enter')
  await expect(drawer.getByTestId('impact-level')).toContainText('The information class changes to Internal.')
  for (const theme of themes) {
    await page.evaluate(value => document.documentElement.setAttribute('data-theme', value), theme)
    for (const width of [1280, 320]) {
      await page.setViewportSize({ width, height: 900 })
      await scan(page, `edit source: another information class, ${theme} ${width}px`)
      expect.soft(await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1), `${theme} ${width}px: sideways scrolling`).toBe(false)
    }
  }
  await page.setViewportSize({ width: 1280, height: 900 })
  await drawer.getByRole('button', { name: 'Save anyway' }).press('Enter')
  await expect(drawer).toBeHidden()
  await expect(page.getByTestId('old-level')).toContainText('still stored with the information class the source had before')
  await scan(page, 'a source with documents left at the class it had')

  // The documents answer all the time, and are brought over without anybody asking.
  await expect.poll(async () => {
    expect(await documents()).toBe(2)
    return (await getJson(page, `/api/sources/${source.id}`)).documentsAtOldLevel as number
  }, { timeout: 240_000, intervals: [1000] }).toBe(0)
  await ready(page, `/sources/${source.id}`)
  await expect(page.getByTestId('old-level')).toHaveCount(0)

  // Fetched as Public once, it can now be marked as not open to everyone.
  const closed = { readers: 'everyone', everyoneGetsAnswers: true, ownerAgreed: true, ownerAgreedBy: 'Webbredaktionen', ownerAgreedOn: '2026-12-01' }
  await expect.poll(async () => {
    const { version } = await getJson(page, `/api/sources/${source.id}`)
    return (await post(page, `/api/sources/${source.id}/close`, { closed, version })).status()
  }, { timeout: 60_000, intervals: [2000] }).toBe(200)
})
