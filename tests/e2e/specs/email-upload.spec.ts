import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { expect, test } from '@playwright/test'
import { accepted, eventually, getJson, login, scan } from '../helpers'

// B-104 (connectors design §10): an uploaded e-mail becomes a document with its attachments as child documents. The Files
// list shows them under the e-mail's row, with no selection, Replace or Remove; the Documents tab names the e-mail an
// attachment belongs to, and the document's page links the two. Runs on the FakeGateway stack with the real worker, parser
// and ClamAV.

interface Attachment { id: string; title: string | null }
interface UploadFile { id: string; fileName: string; state: string; documentId: string | null; attachments?: Attachment[] }

test.afterEach(async ({ page }) => { await page.close() })

test('an uploaded e-mail lists its attachments, and an attachment names and links its e-mail', async ({ page }) => {
  test.setTimeout(600_000)
  const collection = `E-post ${crypto.randomUUID().slice(0, 8)}`
  await login(page, 'rag-department-admin')

  await page.getByRole('navigation', { name: 'Main menu' }).getByRole('link', { name: 'Knowledge bases' }).click()
  await page.getByRole('main').getByRole('button', { name: 'Create knowledge base' }).click()
  const create = page.getByRole('dialog', { name: 'Create knowledge base' })
  await create.getByRole('textbox', { name: 'Name', exact: true }).fill(collection)
  await create.getByRole('combobox', { name: 'Department' }).selectOption({ label: 'Kommunledningskontoret' })
  await create.getByRole('radio', { name: /^Internal/ }).check()
  await create.getByRole('radio', { name: /^Files I upload/ }).check()
  await create.getByRole('button', { name: 'Create knowledge base' }).click()
  await expect(create).toBeHidden()
  const files = page.getByTestId('files')
  await expect(files.getByTestId('drop-zone')).toBeVisible()

  // The fixture: a message with a PDF, a logo and a forwarded message attached (tests/fixtures/parser, synthetic).
  const eml = readFileSync(fileURLToPath(new URL('../../fixtures/parser/mail.eml', import.meta.url)))
  const batch = page.waitForRequest(r => r.method() === 'POST' && /\/api\/sources\/[^/]+\/upload-batches$/.test(new URL(r.url()).pathname))
  await files.getByTestId('file-input').setInputFiles({ name: 'kallelse.eml', mimeType: 'message/rfc822', buffer: eml })
  await accepted(page, /^\/api\/upload-batches\/[^/]+\/commit$/, () => files.getByTestId('upload').click())
  const sourceId = new URL((await batch).url()).pathname.split('/')[3]!
  const mail = async (): Promise<UploadFile | undefined> =>
    ((await getJson(page, `/api/sources/${sourceId}/files?limit=200`)).items as UploadFile[]).find(f => f.fileName === 'kallelse.eml')
  await eventually(async () => {
    const m = await mail()
    return m?.state === 'indexed' && (m.attachments?.length ?? 0) > 0
  }, 'the e-mail is indexed with its attachments', 420_000)
  const indexed = (await mail())!
  const attachment = indexed.attachments![0]!

  // Files: the attachments under the e-mail's row, each a link to its document, none with a checkbox.
  await page.reload()
  const list = page.getByTestId(`attachments-${indexed.id}`)
  await expect(list).toBeVisible()
  await expect(list.getByRole('checkbox')).toHaveCount(0)
  // The accessibility project runs before this one, so the e-mail's rows are scanned here (axe and target size).
  await scan(page, "the Files list with an e-mail's attachments")
  await page.getByTestId(`attachment-link-${attachment.id}`).click()

  // The attachment's page names the e-mail and links to it; the e-mail's page lists its attachments.
  const attachmentOf = page.getByTestId('attachment-of')
  await expect(attachmentOf).toContainText('Attachment of')
  await page.getByTestId('parent-link').click()
  await expect(page.getByTestId('attachments')).toBeVisible()
  await expect(page.getByTestId(`attachment-${attachment.id}`)).toBeVisible()
  await scan(page, "an e-mail's page with its attachments")
})
