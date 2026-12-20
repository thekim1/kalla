import { expect, test, type Page } from '@playwright/test'
import { accepted, eventually, getJson, login, ready, scan } from '../helpers'

// Scratch: K-33's pages in a real browser (never committed). Screenshots go to the scratchpad with the prefix k33-.
const shots = '/tmp/claude-1000/s/553812063497/scratchpad'
const themes = ['light', 'dark', 'lumen'] as const
const widths = [1440, 390, 320] as const
const themeKey = 'ume-theme'
const collection = `Personuppgifter ${crypto.randomUUID().slice(0, 6)}`
const text = (name: string, body: string) => ({ name, mimeType: 'text/plain', buffer: Buffer.from(body) })

let collectionId = ''
let sourceId = ''

async function theme(page: Page, t: string) {
  await page.evaluate(([k, v]) => localStorage.setItem(k, v), [themeKey, t])
}

async function noSideways(page: Page, label: string) {
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1)
  expect.soft(overflow, `sideways scroll: ${label}`).toBe(false)
}

test.describe.configure({ mode: 'serial' })
test.afterEach(async ({ page }) => { await page.close() })

test('setup: a public knowledge base of files with three flagged documents', async ({ page }) => {
  await login(page, 'rag-department-admin')
  await page.getByRole('navigation', { name: 'Main menu' }).getByRole('link', { name: 'Knowledge bases' }).click()
  await page.getByRole('main').getByRole('button', { name: 'Create knowledge base' }).click()
  const create = page.getByRole('dialog', { name: 'Create knowledge base' })
  await create.getByRole('textbox', { name: 'Name', exact: true }).fill(collection)
  await create.getByRole('combobox', { name: 'Department' }).selectOption({ label: 'Kommunledningskontoret' })
  await create.getByRole('radio', { name: /^Public/ }).check()
  await create.getByRole('radio', { name: /^Files I upload/ }).check()
  await create.getByRole('button', { name: 'Create knowledge base' }).click()
  await expect(create).toBeHidden()
  collectionId = new URL(page.url()).pathname.split('/').pop()!
  const files = page.getByTestId('files')
  const batch = page.waitForRequest(r => r.method() === 'POST' && /\/api\/sources\/[^/]+\/upload-batches$/.test(new URL(r.url()).pathname))
  await files.getByTestId('file-input').setInputFiles([
    text('ansokan.txt', 'Ansökan om bygglov.\n\nSökande: Tolvan Tolvansson, personnummer 19121212-1212. Frågor till tolvan.tolvansson@gmail.com.\n'),
    text('beslut.txt', 'Beslut i ärendet.\n\nSökande: Nils Nilsson, personnummer 20000101-0008.\n'),
    text('kontakt.txt', 'Kontakta oss.\n\nFrågor besvaras av anna.svensson@outlook.com.\n'),
  ])
  await accepted(page, /^\/api\/upload-batches\/[^/]+\/commit$/, () => files.getByTestId('upload').click())
  sourceId = new URL((await batch).url()).pathname.split('/')[3]!
  await eventually(async () => (await getJson(page, `/api/documents?collectionId=${collectionId}&pii=flagged`)).items.length === 3, 'three flagged documents', 300_000)
})

test('Home counts the documents not reviewed', async ({ page }) => {
  await login(page, 'rag-department-admin')
  await ready(page, '/')
  const attention = page.getByText(new RegExp(`3 documents with personal data cannot be shown in the public knowledge base ${collection}`))
  await expect(attention).toBeVisible()
  await page.screenshot({ path: `${shots}/k33-home-3-light-1440.png`, fullPage: true })
})

test('the Documents tab: the decision dialogs, false positive with types, approve; themes, widths, keyboard, axe, aria', async ({ page }) => {
  await login(page, 'rag-department-admin')
  const docs = `/collections/${collectionId}?tab=documents`
  await ready(page, docs)
  const row = (name: string) => page.getByRole('row').filter({ hasText: name })
  await expect(row('ansokan.txt').getByTestId('pii')).toBeVisible()
  await expect(row('ansokan.txt').getByRole('button', { name: 'False positive' })).toBeVisible()

  for (const t of themes) {
    await theme(page, t)
    for (const w of widths) {
      await page.setViewportSize({ width: w, height: 900 })
      await ready(page, docs)
      await scan(page, `documents ${t} ${w}`)
      await noSideways(page, `documents ${t} ${w}`)
      await page.screenshot({ path: `${shots}/k33-documents-${t}-${w}.png`, fullPage: true })
      await row('ansokan.txt').getByRole('button', { name: 'False positive' }).click()
      const dialog = page.getByRole('dialog', { name: /as a false positive\?/ })
      await expect(dialog.getByRole('checkbox')).toHaveCount(2)
      await scan(page, `false positive dialog ${t} ${w}`)
      await noSideways(page, `false positive dialog ${t} ${w}`)
      await page.screenshot({ path: `${shots}/k33-false-positive-dialog-${t}-${w}.png` })
      await dialog.getByRole('button', { name: 'Cancel' }).click()
      await expect(dialog).toBeHidden()
      await row('beslut.txt').getByRole('button', { name: 'Approve' }).click()
      const approve = page.getByRole('dialog', { name: /^Approve/ })
      await scan(page, `approve dialog ${t} ${w}`)
      await page.screenshot({ path: `${shots}/k33-approve-dialog-${t}-${w}.png` })
      await approve.getByRole('button', { name: 'Cancel' }).click()
    }
  }

  // Keyboard only: open False positive, tick a type with Space, refuse without a type, write the reason, send with Enter.
  await theme(page, 'light')
  await page.setViewportSize({ width: 1440, height: 900 })
  await ready(page, docs)
  const fp = row('ansokan.txt').getByRole('button', { name: 'False positive' })
  await fp.focus()
  await page.keyboard.press('Enter')
  const dialog = page.getByRole('dialog', { name: /as a false positive\?/ })
  await expect(dialog).toBeVisible()
  const snapshot = await dialog.ariaSnapshot()
  test.info().annotations.push({ type: 'aria false positive dialog', description: snapshot })
  console.log('ARIA false positive dialog\n' + snapshot)
  expect(snapshot).toContain('group "Which types were wrong?"')
  // Tab to the reason, type, and try to send without a type.
  await dialog.getByRole('textbox', { name: 'Why is it not personal data?' }).focus()
  await page.keyboard.type('Adressen är en funktionsbrevlåda, inte en person.')
  await page.keyboard.press('Tab')
  await page.keyboard.press('Tab')
  await expect(dialog.getByRole('button', { name: 'False positive' })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(dialog.getByText('Tick at least one type.')).toBeVisible()
  await page.screenshot({ path: `${shots}/k33-false-positive-no-type-light-1440.png` })
  await scan(page, 'false positive dialog with its type error')
  // Shift+Tab back to the checkbox of the external address, tick it with Space.
  const external = dialog.getByRole('checkbox', { name: 'External email addresses' })
  await external.focus()
  await page.keyboard.press('Space')
  await expect(external).toBeChecked()
  await dialog.getByRole('button', { name: 'False positive' }).focus()
  await accepted(page, /\/api\/documents\/[^/]+\/pii-clear$/, () => page.keyboard.press('Enter'))
  await expect(dialog).toBeHidden({ timeout: 60_000 })
  await expect(page.getByText('The document has been marked as a false positive.')).toBeVisible()

  // Approve the second with the mouse.
  await row('beslut.txt').getByRole('button', { name: 'Approve' }).click()
  const approve = page.getByRole('dialog', { name: /^Approve/ })
  console.log('ARIA approve dialog\n' + await approve.ariaSnapshot())
  await approve.getByRole('textbox', { name: 'Why may it be shown?' }).fill('Beslutet är offentligt och publiceras avsiktligt.')
  await accepted(page, /\/api\/documents\/[^/]+\/pii-clear$/, () => approve.getByRole('button', { name: 'Approve' }).click())
  await expect(approve).toBeHidden({ timeout: 60_000 })

  await ready(page, docs)
  await expect(row('ansokan.txt').getByTestId('pii-decision')).toHaveText('False positive')
  await expect(row('beslut.txt').getByTestId('pii-decision')).toHaveText('Approved')
  await expect(row('kontakt.txt').getByTestId('pii')).toBeVisible()
  await scan(page, 'documents after the decisions')
  await page.screenshot({ path: `${shots}/k33-documents-decided-light-1440.png`, fullPage: true })
  console.log('ARIA documents table\n' + await page.getByRole('table').first().ariaSnapshot())
})

test('the report: Decision column and Not reviewed filter; Home counts one', async ({ page }) => {
  await login(page, 'rag-department-admin')
  const sourcePage = `/sources/${sourceId}`
  await ready(page, sourcePage)
  const card = page.getByTestId('pii')
  for (const t of themes) {
    await theme(page, t)
    for (const w of widths) {
      await page.setViewportSize({ width: w, height: 900 })
      await ready(page, sourcePage)
      await card.locator('summary').click()
      await expect(card.getByRole('table')).toBeVisible()
      await scan(page, `report ${t} ${w}`)
      await noSideways(page, `report ${t} ${w}`)
      await card.screenshot({ path: `${shots}/k33-report-${t}-${w}.png` })
    }
  }
  await theme(page, 'light')
  await page.setViewportSize({ width: 1440, height: 900 })
  await ready(page, sourcePage)
  await expect(card.getByTestId('pii-summary')).toHaveText('Personal data (3 documents, 1 not reviewed)')
  // Keyboard: open the card with Enter, then the filter with Space.
  await card.locator('summary').focus()
  await page.keyboard.press('Enter')
  console.log('ARIA report\n' + await card.ariaSnapshot())
  await expect(card.getByTestId('pii-decision')).toHaveCount(2)
  const filter = card.getByRole('button', { name: 'Only not reviewed' })
  await filter.focus()
  await page.keyboard.press('Space')
  await expect(filter).toHaveAttribute('aria-pressed', 'true')
  await expect(card.getByTestId('pii-document')).toHaveText(['kontakt.txt'])
  await scan(page, 'report filtered')
  await card.screenshot({ path: `${shots}/k33-report-not-reviewed-light-1440.png` })

  await ready(page, '/')
  await expect(page.getByText(new RegExp(`1 document with personal data cannot be shown in the public knowledge base ${collection}`))).toBeVisible()
  await scan(page, 'home with one')
  await page.screenshot({ path: `${shots}/k33-home-1-light-1440.png`, fullPage: true })
})

test('a viewer sees the decisions but cannot decide; a platform admin can', async ({ page }) => {
  await login(page, 'rag-viewer')
  await ready(page, `/sources/${sourceId}`)
  const card = page.getByTestId('pii')
  await card.locator('summary').click()
  await expect(card.getByTestId('pii-decision')).toHaveCount(2)
  await expect(card.getByRole('button', { name: 'Approve' })).toHaveCount(0)
  await scan(page, 'report as viewer')
  await card.screenshot({ path: `${shots}/k33-report-viewer-light-1440.png` })
  await ready(page, `/collections/${collectionId}?tab=documents`)
  await expect(page.getByRole('button', { name: 'False positive' })).toHaveCount(0)
  await page.screenshot({ path: `${shots}/k33-documents-viewer-light-1440.png`, fullPage: true })
  await page.close()
})

test('a platform admin is offered the decisions', async ({ page }) => {
  await login(page, 'rag-platform-admin')
  await ready(page, `/collections/${collectionId}?tab=documents`)
  const row = page.getByRole('row').filter({ hasText: 'kontakt.txt' })
  await expect(row.getByRole('button', { name: 'Approve' })).toBeVisible()
  await expect(row.getByRole('button', { name: 'False positive' })).toBeVisible()
  await page.screenshot({ path: `${shots}/k33-documents-platform-admin-light-1440.png`, fullPage: true })
})
