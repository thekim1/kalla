import { mkdirSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'
import { expect, test, type Page } from '@playwright/test'
import { accepted, eventually, getJson, login, post, put, ready, remove, scan } from '../helpers'

// Uploads into a knowledge base of files (admin design §5.5.7): a file whose name and folder match a live file of the source
// replaces it by default, so the document keeps its id (point 6; support case SA-11, B-83); Keep both adds a new file; the
// same name in a folder is another file. A knowledge base's files get another information class with Edit on their source's page
// (§5.5.3), and answer while they are processed again. Runs on the FakeGateway stack with the real worker.

interface UploadFile { id: string; fileName: string; state: string; documentId: string | null; replacedAt: string | null }

const markdown = (name: string, version: number) => ({ name, mimeType: 'text/markdown', buffer: Buffer.from(`# Lösenordsrutin\n\nVersion ${version} av rutinen.\n`) })

/** A full-page screenshot kept in the test's output folder and attached to the report. */
async function shot(page: Page, name: string): Promise<void> {
  const path = test.info().outputPath(`${name}.png`)
  await page.screenshot({ path, fullPage: true })
  await test.info().attach(name, { path, contentType: 'image/png' })
}

test.afterEach(async ({ page }) => { await page.close() })

test('a known file name replaces the file and keeps its document; Keep both adds one; a folder is part of the name', async ({ page }) => {
  const collection = `Uppladdning ${crypto.randomUUID().slice(0, 8)}`
  await login(page, 'rag-department-admin')

  // A knowledge base of files: the create drawer makes the upload source and opens the file list.
  await page.getByRole('navigation', { name: 'Main menu' }).getByRole('link', { name: 'Knowledge bases' }).click()
  await page.getByRole('main').getByRole('button', { name: 'Create knowledge base' }).click()
  const create = page.getByRole('dialog', { name: 'Create knowledge base' })
  await create.getByRole('textbox', { name: 'Name', exact: true }).fill(collection)
  await create.getByRole('combobox', { name: 'Department' }).selectOption({ label: 'Kommunledningskontoret' })
  await create.getByRole('radio', { name: /^Internal/ }).check()
  await create.getByRole('radio', { name: /^Files I upload/ }).check()
  await create.getByRole('button', { name: 'Create knowledge base' }).click()
  await expect(create).toBeHidden()
  await expect(page.locator('#page-title')).toHaveText(collection)
  const files = page.getByTestId('files')
  await expect(files.getByTestId('drop-zone')).toBeVisible()

  // The first version: a new file; the batch's URL names the source.
  const batch = page.waitForRequest(r => r.method() === 'POST' && /\/api\/sources\/[^/]+\/upload-batches$/.test(new URL(r.url()).pathname))
  await files.getByTestId('file-input').setInputFiles(markdown('rutin.md', 1))
  await accepted(page, /^\/api\/upload-batches\/[^/]+\/commit$/, () => files.getByTestId('upload').click())
  const sourceId = new URL((await batch).url()).pathname.split('/')[3]!
  const live = async (): Promise<UploadFile[]> => (await getJson(page, `/api/sources/${sourceId}/files?limit=200`)).items
  await eventually(async () => (await live()).some(f => f.fileName === 'rutin.md' && f.state === 'indexed'), 'rutin.md is indexed')
  const [first] = await live()

  // The second version with the same name: one dialog lists it, Replace is the default, and the slot and document stay.
  await files.getByTestId('file-input').setInputFiles(markdown('rutin.md', 2))
  await files.getByTestId('upload').click()
  const known = page.getByRole('dialog', { name: 'This file is already uploaded' })
  await expect(known.getByRole('list', { name: 'Files already uploaded' })).toHaveText('rutin.md')
  const replace = known.getByRole('button', { name: 'Replace the existing file' })
  await expect(replace).toBeFocused()
  await accepted(page, /^\/api\/upload-batches\/[^/]+\/commit$/, () => replace.click())
  await expect(known).toBeHidden()
  await eventually(async () => {
    const now = await live()
    return now.length === 1 && now[0]!.id === first!.id && now[0]!.replacedAt !== null && now[0]!.state === 'indexed'
  }, 'rutin.md is replaced in its slot')
  expect((await live())[0]!.documentId).toBe(first!.documentId)

  // The same name in a folder is another file: no dialog.
  const folder = join(test.info().outputPath('upload'), 'Rutiner')
  mkdirSync(folder, { recursive: true })
  const inFolder = markdown('rutin.md', 3)
  writeFileSync(join(folder, inFolder.name), inFolder.buffer)
  await files.getByTestId('folder-input').setInputFiles(folder)
  await expect(files.getByTestId('pending')).toContainText('Rutiner/rutin.md')
  await accepted(page, /^\/api\/upload-batches\/[^/]+\/commit$/, () => files.getByTestId('upload').click())
  await expect(known).toBeHidden()

  // Keep both: a new file with the known name.
  await files.getByTestId('file-input').setInputFiles(markdown('rutin.md', 4))
  await files.getByTestId('upload').click()
  await accepted(page, /^\/api\/upload-batches\/[^/]+\/commit$/, () => known.getByRole('button', { name: 'Keep both' }).click())
  await eventually(async () => {
    const names = (await live()).map(f => f.fileName).sort()
    return JSON.stringify(names) === JSON.stringify(['rutin.md', 'rutin.md', 'Rutiner/rutin.md'].sort())
  }, 'Keep both and the folder add two files')
  expect((await live()).filter(f => f.id === first!.id)).toHaveLength(1)
})

test('a knowledge base with files gets another information class, and then its files: the page says what it takes and what is left, and the files answer meanwhile', async ({ page }) => {
  const name = `Klassbyte filer ${crypto.randomUUID().slice(0, 8)}`
  await login(page, 'rag-department-admin')
  const departments = await getJson(page, '/api/organisation/departments')
  const departmentId = (departments.items ?? departments)[0].id
  const collection = await (await post(page, '/api/collections', { name, departmentId, classification: 'public' })).json()
  const source = await (await post(page, `/api/collections/${collection.id}/sources`, { type: 'upload', name: 'Files', classification: 'public', settings: { piiMode: 'hold' } })).json()

  await ready(page, `/sources/${source.id}`)
  const files = page.getByTestId('files')
  const uploaded = ['rutin.md', 'handbok.md', 'checklista.md']
  await files.getByTestId('file-input').setInputFiles(uploaded.map((file, i) => markdown(file, i + 1)))
  await accepted(page, /^\/api\/upload-batches\/[^/]+\/commit$/, () => files.getByTestId('upload').click())
  await eventually(async () => {
    const { items } = await getJson(page, `/api/sources/${source.id}/files?limit=200`) as { items: UploadFile[] }
    return items.length === uploaded.length && items.every(f => f.state === 'indexed')
  }, 'the files are indexed')

  // An assistant whose draft is asked before, during and after the change: the files it finds.
  const assistant = await (await post(page, '/api/assistants', { name, departmentId, classification: 'internal' })).json()
  const draft = await getJson(page, `/api/assistants/${assistant.id}/draft`)
  const saved = await put(page, `/api/assistants/${assistant.id}/draft`, {
    gatewayModel: 'fors/chat-eu', systemPrompt: draft.systemPrompt, collectionLinks: [{ collectionId: collection.id, tags: [] }], version: draft.version,
  })
  expect(saved.status(), await saved.text()).toBe(200)
  const found = async (): Promise<string[]> => {
    const answered = await post(page, `/api/assistants/${assistant.id}/test`, { question: 'Vilken version av rutinen gäller?' })
    expect(answered.status(), await answered.text()).toBe(200)
    const { retrieval } = await answered.json() as { retrieval: { candidates: { urlOrFileName: string }[] } }
    return [...new Set(retrieval.candidates.map(c => c.urlOrFileName))].sort()
  }
  expect(await found()).toEqual([...uploaded].sort())

  // The knowledge base first: its files keep the class they have.
  await ready(page, `/collections/${collection.id}?tab=content`)
  await page.getByRole('button', { name: /^More actions for / }).click()
  await page.getByRole('menuitem', { name: 'Edit name and contact' }).click()
  const edit = page.getByRole('dialog', { name: 'Edit knowledge base' })
  await edit.getByRole('radio', { name: /^Internal/ }).check()
  await edit.getByRole('button', { name: 'Save', exact: true }).click()
  await expect(edit).toBeHidden()

  await page.getByRole('link', { name: 'Open the source' }).click()
  await expect(page.getByRole('main').getByRole('heading', { level: 1 })).toHaveText('Files')
  await expect(page.locator('header').getByText('Public', { exact: true })).toBeVisible()
  await page.getByRole('main').getByRole('button', { name: 'Edit', exact: true }).click()
  const drawer = page.getByRole('dialog', { name: 'Edit source' })
  await drawer.getByRole('combobox', { name: 'Information class' }).selectOption('internal')
  await drawer.getByRole('button', { name: 'Save', exact: true }).press('Enter')
  await expect(drawer.getByTestId('impact-level')).toContainText('Every file of the source (3 documents now) is processed again and stored as Internal.')
  await expect(drawer).toContainText(name) // the assistant it affects
  for (const theme of ['light', 'dark']) {
    await page.evaluate(value => document.documentElement.setAttribute('data-theme', value), theme)
    for (const width of [1280, 390]) {
      await page.setViewportSize({ width, height: 900 })
      await scan(page, `edit a source with files: another information class, ${theme} ${width}px`)
      expect.soft(await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1), `${theme} ${width}px: sideways scrolling`).toBe(false)
      await shot(page, `edit-files-${theme}-${width}`)
    }
  }
  await page.setViewportSize({ width: 1280, height: 900 })
  await page.evaluate(() => document.documentElement.setAttribute('data-theme', 'light'))
  await drawer.getByRole('button', { name: 'Save anyway' }).press('Enter')
  await expect(drawer).toBeHidden()

  const left = page.getByTestId('old-level')
  await expect(left).toHaveText(/^3 documents are still stored with the information class the source had before\. They are processed again and stored as Internal\.$/)
  for (const theme of ['light', 'dark']) {
    await page.evaluate(value => document.documentElement.setAttribute('data-theme', value), theme)
    for (const width of [1280, 390]) {
      await page.setViewportSize({ width, height: 900 })
      await scan(page, `a source with files left at the class they had, ${theme} ${width}px`)
      await shot(page, `files-left-${theme}-${width}`)
    }
  }
  await page.setViewportSize({ width: 1280, height: 900 })
  await page.evaluate(() => document.documentElement.setAttribute('data-theme', 'light'))

  // Nobody asks for it: the files are brought over one by one, and all of them are found all the time.
  await expect.poll(async () => {
    expect(await found()).toEqual([...uploaded].sort())
    return (await getJson(page, `/api/sources/${source.id}`)).documentsAtOldLevel as number
  }, { timeout: 240_000, intervals: [4000] }).toBe(0)
  expect(await found()).toEqual([...uploaded].sort())
  // The page follows the run by itself, and a run ends within two passes of the worker's finalizer (30 s each) after its last file.
  await expect(left).toHaveCount(0, { timeout: 180_000 })
  await expect(page.locator('header').getByText('Internal', { exact: true })).toBeVisible()

  // Its documents are on the platform's shared files processing, whose publish plan the accessibility spec opens: not left there.
  const { version } = await getJson(page, `/api/sources/${source.id}`)
  expect((await remove(page, `/api/sources/${source.id}?version=${version}`)).status()).toBe(204)
})
