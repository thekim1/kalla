import { afterEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { api } from '@/api'
import type { Job } from '@/api/types'
import { ApiError } from '@/api/client'
import { PII_ACTIONS as L, PREVIEW } from '@/utils/labels'
import { ERROR_MESSAGES } from '@/utils/messages'
import { piiActionsFor } from '@/utils/pii'
import PiiActions from './PiiActions.vue'

const job = (id: string, state: string) => ({ id, state, class: 'preview', kind: null, enqueuedAt: '', completedAt: null, runId: null, result: null, lastError: null }) as Job

/** What a document that needs a decision offers: all of them. */
const actions = piiActionsFor(true, null)

async function open() {
  const wrapper = mount(PiiActions, { props: { documentId: 'd1', title: 'Kontakt', actions }, attachTo: document.body })
  await flushPromises()
  return wrapper
}

describe('A flagged document\'s personal-data actions (admin design §5.5.2, §5.5.3, V26; B-63, K-33)', () => {
  afterEach(() => {
    document.body.innerHTML = ''
  })

  it('shows the highlights: the matches marked in the passages\' text, with their type, after the preview has run', async () => {
    vi.spyOn(api.documents, 'piiPreview').mockResolvedValue({ jobId: 'j1' })
    vi.spyOn(api.jobs, 'get').mockResolvedValueOnce(job('j1', 'running')).mockResolvedValue(job('j1', 'succeeded'))
    const output = vi.spyOn(api.previews, 'output').mockImplementation(async (_job, _doc, stage) => (stage === 'chunk'
      ? { stage, truncated: false, value: { chunks: [
          { ordinal: 0, prefix: '', headingPath: '', text: 'Ingen träff här.', tokenCount: 3 },
          { ordinal: 1, prefix: '', headingPath: '', text: 'Ring 090-16 10 00 eller anna@example.com.', tokenCount: 8 },
        ] } }
      : { stage, truncated: false, value: { counts: {}, typesFired: [], state: 'held', spans: [{ ordinal: 1, type: 'phone', start: 5, length: 12 }, { ordinal: 1, type: 'emailExternal', start: 24, length: 17 }] } }) as never)
    vi.useFakeTimers()
    const wrapper = await open()
    await wrapper.get('[data-test=pii-highlights]').trigger('click')
    await flushPromises()
    expect(document.body.querySelector('[data-test=pii-highlights-running]')!.textContent).toBe(L.running)
    await vi.advanceTimersByTimeAsync(2500)
    vi.useRealTimers()
    await flushPromises()

    expect(output).toHaveBeenCalledWith('j1', 'd1', 'chunk')
    expect(output).toHaveBeenCalledWith('j1', 'd1', 'personal-data')
    const list = document.body.querySelector('[data-test=pii-highlights-list]')!
    expect(list.querySelectorAll('li')).toHaveLength(1) // only the passage with a match
    const marks = [...list.querySelectorAll('mark')]
    expect(marks.map((m) => m.title)).toEqual([L.match(PREVIEW.piiTypes.phone!), L.match(PREVIEW.piiTypes.emailExternal!)])
    expect(marks[0]!.textContent).toBe(`${L.match(PREVIEW.piiTypes.phone!)}: 090-16 10 00`)
    expect(list.textContent).toContain('Ring ')
    wrapper.unmount()
  })

  it('says when nothing is found in the current text', async () => {
    vi.spyOn(api.documents, 'piiPreview').mockResolvedValue({ jobId: 'j1' })
    vi.spyOn(api.jobs, 'get').mockResolvedValue(job('j1', 'succeeded'))
    vi.spyOn(api.previews, 'output').mockResolvedValue({ stage: 'x', truncated: false, value: { chunks: [], spans: [] } } as never)
    const wrapper = await open()
    await wrapper.get('[data-test=pii-highlights]').trigger('click')
    await flushPromises()
    await flushPromises()
    expect(document.body.querySelector('[data-test=pii-highlights-none]')!.textContent).toBe(L.none)
    wrapper.unmount()
  })

  it('clears only with a reason of at least 10 characters, and tells the page when the clearance is done', async () => {
    const clear = vi.spyOn(api.documents, 'piiClear').mockResolvedValue({ jobId: 'c1' })
    vi.spyOn(api.jobs, 'get').mockResolvedValue(job('c1', 'succeeded'))
    const wrapper = await open()
    await wrapper.get('[data-test=pii-clear]').trigger('click')
    await flushPromises()
    expect(document.body.textContent).toContain(L.clearConsequence)

    const reason = document.body.querySelector<HTMLTextAreaElement>('#pii-clear-reason')!
    reason.value = '  för kort  '
    reason.dispatchEvent(new Event('input'))
    document.body.querySelector<HTMLFormElement>('#pii-clear-form')!.dispatchEvent(new Event('submit'))
    await flushPromises()
    expect(clear).not.toHaveBeenCalled()
    expect(document.body.textContent).toContain(L.reasonTooShort)

    reason.value = 'Kontaktcentrets nummer är publicerat avsiktligt.'
    reason.dispatchEvent(new Event('input'))
    document.body.querySelector<HTMLFormElement>('#pii-clear-form')!.dispatchEvent(new Event('submit'))
    await flushPromises()
    await flushPromises()
    expect(clear).toHaveBeenCalledWith('d1', 'Kontaktcentrets nummer är publicerat avsiktligt.', 'approved', undefined)
    expect(wrapper.emitted('cleared')).toHaveLength(1)
    wrapper.unmount()
  })

  it('marks a false positive only with a reason and at least one ticked type, from the types that fired on the document (K-33)', async () => {
    const clear = vi.spyOn(api.documents, 'piiClear').mockResolvedValue({ jobId: 'c1' })
    vi.spyOn(api.jobs, 'get').mockResolvedValue(job('c1', 'succeeded'))
    // The Documents tab has no fired types: the dialog reads them from the document's flagged sets, held or the live one.
    vi.spyOn(api.documents, 'get').mockResolvedValue({
      id: 'd1', liveChunkSetId: 'live', chunkSets: [
        { id: 'held', state: 'held', chunkCount: 2, pii: { flagged: true, typesFired: ['phone', 'personnummer'] } },
        { id: 'live', state: 'live', chunkCount: 2, pii: { flagged: true, typesFired: ['name'] } },
        { id: 'old', state: 'superseded', chunkCount: 2, pii: { flagged: true, typesFired: ['email'] } },
      ],
    } as never)
    const wrapper = await open()
    await wrapper.get('[data-test=pii-false-positive]').trigger('click')
    await flushPromises()
    expect(document.body.textContent).toContain(L.falsePositiveConsequence)
    const boxes = [...document.body.querySelectorAll<HTMLInputElement>('[data-test=pii-types] input[type=checkbox]')]
    expect(boxes.map((b) => b.closest('label')!.textContent!.trim())).toEqual(
      [PREVIEW.piiTypes.personnummer, PREVIEW.piiTypes.phone, PREVIEW.piiTypes.name], // PiiTypes order; never a superseded set's
    )

    const reason = document.body.querySelector<HTMLTextAreaElement>('#pii-clear-reason')!
    reason.value = 'Numren är diarienummer, inte personnummer.'
    reason.dispatchEvent(new Event('input'))
    const form = document.body.querySelector<HTMLFormElement>('#pii-clear-form')!
    form.dispatchEvent(new Event('submit'))
    await flushPromises()
    expect(clear).not.toHaveBeenCalled()
    expect(document.body.querySelector('[data-test=pii-types-error]')!.textContent).toContain(L.typesRequired)

    boxes[2]!.click()
    boxes[0]!.click()
    await flushPromises()
    form.dispatchEvent(new Event('submit'))
    await flushPromises()
    await flushPromises()
    expect(clear).toHaveBeenCalledWith('d1', 'Numren är diarienummer, inte personnummer.', 'false_positive', ['personnummer', 'name'])
    expect(wrapper.emitted('cleared')).toHaveLength(1)
    wrapper.unmount()
  })

  it('takes the fired types from the page when it has them (the report), without reading the document', async () => {
    const get = vi.spyOn(api.documents, 'get')
    const wrapper = mount(PiiActions, { props: { documentId: 'd1', title: 'Kontakt', actions, typesFired: ['emailExternal'] }, attachTo: document.body })
    await wrapper.get('[data-test=pii-false-positive]').trigger('click')
    await flushPromises()
    expect(get).not.toHaveBeenCalled()
    expect(document.body.querySelector('[data-test=pii-type-emailExternal]')).not.toBeNull()
    wrapper.unmount()
  })

  it('shows a failed status read as failed, for the highlights and for Clear, never as still running (#963 review)', async () => {
    vi.spyOn(api.documents, 'piiPreview').mockResolvedValue({ jobId: 'j1' })
    vi.spyOn(api.documents, 'piiClear').mockResolvedValue({ jobId: 'c1' })
    vi.spyOn(api.jobs, 'get').mockRejectedValue(new Error('network'))
    const wrapper = await open()
    await wrapper.get('[data-test=pii-highlights]').trigger('click')
    await flushPromises()
    await flushPromises()
    expect(document.body.querySelector('[data-test=pii-highlights-running]')).toBeNull()
    expect(document.body.querySelector('[data-test=pii-highlights-failed]')!.textContent).toContain(L.failed)
    wrapper.unmount()
    document.body.innerHTML = ''

    const again = await open()
    await again.get('[data-test=pii-clear]').trigger('click')
    await flushPromises()
    const reason = document.body.querySelector<HTMLTextAreaElement>('#pii-clear-reason')!
    reason.value = 'Kontaktcentrets nummer är publicerat avsiktligt.'
    reason.dispatchEvent(new Event('input'))
    document.body.querySelector<HTMLFormElement>('#pii-clear-form')!.dispatchEvent(new Event('submit'))
    await flushPromises()
    await flushPromises()
    expect(document.body.textContent).toContain(L.clearUnknown)
    expect(again.emitted('cleared')).toBeUndefined()
    again.unmount()
  })

  it('shows a job that ended failed as failed; Clear says it could not clear, or, when a later read fails, that the outcome is unknown', async () => {
    vi.spyOn(api.documents, 'piiPreview').mockResolvedValue({ jobId: 'j1' })
    vi.spyOn(api.documents, 'piiClear').mockResolvedValueOnce({ jobId: 'c1' }).mockResolvedValueOnce({ jobId: 'c2' })
    const get = vi.spyOn(api.jobs, 'get').mockResolvedValueOnce(job('j1', 'failed')).mockResolvedValueOnce(job('c1', 'dead'))
    const wrapper = await open()
    await wrapper.get('[data-test=pii-highlights]').trigger('click')
    await flushPromises()
    expect(document.body.querySelector('[data-test=pii-highlights-running]')).toBeNull()
    expect(document.body.querySelector('[data-test=pii-highlights-failed]')!.textContent).toContain(L.failed)

    await wrapper.get('[data-test=pii-clear]').trigger('click')
    await flushPromises()
    const reason = document.body.querySelector<HTMLTextAreaElement>('#pii-clear-reason')!
    reason.value = 'Kontaktcentrets nummer är publicerat avsiktligt.'
    reason.dispatchEvent(new Event('input'))
    const form = document.body.querySelector<HTMLFormElement>('#pii-clear-form')!
    form.dispatchEvent(new Event('submit'))
    await flushPromises()
    expect(document.body.querySelector('[data-test=pii-clear-error]')!.textContent).toContain(L.clearFailed)

    // The second attempt: the job is read once as running, then its state can't be read.
    get.mockResolvedValueOnce(job('c2', 'running')).mockRejectedValueOnce(new Error('network'))
    vi.useFakeTimers()
    try {
      form.dispatchEvent(new Event('submit'))
      await flushPromises()
      expect(document.body.querySelector('[data-test=pii-clear-error]')).toBeNull()
      expect(document.body.textContent).toContain(L.clearing)
      await vi.advanceTimersByTimeAsync(2500)
    } finally {
      vi.useRealTimers()
    }
    await flushPromises()
    expect(document.body.textContent).not.toContain(L.clearing)
    expect(document.body.querySelector('[data-test=pii-clear-error]')!.textContent).toContain(L.clearUnknown)
    expect(get).toHaveBeenCalledTimes(4)
    expect(wrapper.emitted('cleared')).toBeUndefined()
    wrapper.unmount()
  })

  it('says that an earlier decision is still being applied, and keeps the reason for the next try (#1617)', async () => {
    const clear = vi.spyOn(api.documents, 'piiClear')
      .mockRejectedValueOnce(new ApiError(409, 'POST', { code: 'decision_pending' })).mockResolvedValueOnce({ jobId: 'c1' })
    vi.spyOn(api.jobs, 'get').mockResolvedValue(job('c1', 'succeeded'))
    const wrapper = await open()
    await wrapper.get('[data-test=pii-clear]').trigger('click')
    await flushPromises()
    const reason = document.body.querySelector<HTMLTextAreaElement>('#pii-clear-reason')!
    reason.value = 'Kontaktcentrets nummer är publicerat avsiktligt.'
    reason.dispatchEvent(new Event('input'))
    const form = document.body.querySelector<HTMLFormElement>('#pii-clear-form')!
    form.dispatchEvent(new Event('submit'))
    await flushPromises()
    expect(document.body.querySelector('[data-test=pii-clear-error]')!.textContent).toContain(ERROR_MESSAGES.decision_pending)
    expect(document.body.querySelector<HTMLTextAreaElement>('#pii-clear-reason')!.value).toBe('Kontaktcentrets nummer är publicerat avsiktligt.')
    expect(wrapper.emitted('cleared')).toBeUndefined()

    form.dispatchEvent(new Event('submit'))
    await flushPromises()
    await flushPromises()
    expect(clear).toHaveBeenCalledTimes(2)
    expect(wrapper.emitted('cleared')).toHaveLength(1)
    wrapper.unmount()
  })

  it('says the same for a reject, and keeps its reason (#1667)', async () => {
    vi.spyOn(api.documents, 'piiReject').mockRejectedValueOnce(new ApiError(409, 'POST', { code: 'decision_pending' }))
    const wrapper = await open()
    await wrapper.get('[data-test=pii-reject]').trigger('click')
    await flushPromises()
    const reason = document.body.querySelector<HTMLTextAreaElement>('#pii-reject-reason')!
    reason.value = 'Sidan visar en privatpersons telefonnummer.'
    reason.dispatchEvent(new Event('input'))
    document.body.querySelector<HTMLFormElement>('#pii-reject-form')!.dispatchEvent(new Event('submit'))
    await flushPromises()
    expect(document.body.querySelector('[data-test=pii-reject-error]')!.textContent).toContain(ERROR_MESSAGES.decision_pending)
    expect(document.body.querySelector<HTMLTextAreaElement>('#pii-reject-reason')!.value).toBe('Sidan visar en privatpersons telefonnummer.')
    expect(wrapper.emitted('rejected')).toBeUndefined()
    wrapper.unmount()
  })

  it('rejects only with a reason of at least 10 characters, spells out the consequence, and tells the page', async () => {
    const reject = vi.spyOn(api.documents, 'piiReject').mockResolvedValue({ jobId: 'r1' })
    vi.spyOn(api.jobs, 'get').mockResolvedValue(job('r1', 'succeeded'))
    const wrapper = await open()
    await wrapper.get('[data-test=pii-reject]').trigger('click')
    await flushPromises()
    expect(document.body.textContent).toContain(L.rejectConsequence)
    expect(document.body.querySelector('[data-test=pii-reject-exclude]')).toBeNull() // not a crawled page
    expect(document.body.querySelector('[data-test=pii-reject-upload]')).toBeNull()

    const reason = document.body.querySelector<HTMLTextAreaElement>('#pii-reject-reason')!
    reason.value = ' för kort '
    reason.dispatchEvent(new Event('input'))
    const form = document.body.querySelector<HTMLFormElement>('#pii-reject-form')!
    form.dispatchEvent(new Event('submit'))
    await flushPromises()
    expect(reject).not.toHaveBeenCalled()
    expect(document.body.textContent).toContain(L.reasonTooShort)

    reason.value = 'Sidan visar en privatpersons telefonnummer.'
    reason.dispatchEvent(new Event('input'))
    form.dispatchEvent(new Event('submit'))
    await flushPromises()
    await flushPromises()
    expect(reject).toHaveBeenCalledWith('d1', 'Sidan visar en privatpersons telefonnummer.')
    expect(wrapper.emitted('rejected')).toHaveLength(1)
    expect(wrapper.emitted('cleared')).toBeUndefined()
    wrapper.unmount()
  })

  it('offers a rejected document approve and false positive as the undo, not Reject again, with the types of its held sets', async () => {
    vi.spyOn(api.documents, 'get').mockResolvedValue({
      id: 'd1', liveChunkSetId: 'held', chunkSets: [{ id: 'held', state: 'held', chunkCount: 2, pii: { flagged: false, typesFired: ['phone'] } }],
    } as never)
    const wrapper = mount(PiiActions, { props: { documentId: 'd1', title: 'Kontakt', actions: piiActionsFor(false, 'rejected'), rejected: true }, attachTo: document.body })
    expect(wrapper.find('[data-test=pii-reject]').exists()).toBe(false)
    expect(wrapper.find('[data-test=pii-clear]').exists()).toBe(true)
    await wrapper.get('[data-test=pii-false-positive]').trigger('click')
    await flushPromises()
    expect(document.body.querySelector('[data-test=pii-type-phone]')).not.toBeNull() // held, though not flagged
    wrapper.unmount()
  })

  it('for a crawled page adds exclude patterns for its canonical identity and its differing URL when ticked, through the impact check', async () => {
    vi.spyOn(api.documents, 'piiReject').mockResolvedValue({ jobId: 'r1' })
    vi.spyOn(api.jobs, 'get').mockResolvedValue(job('r1', 'succeeded'))
    vi.spyOn(api.sources, 'get').mockResolvedValue({
      id: 's1', name: 'Webben', classification: 'public', schedule: null, version: 'v7', settings: { startUrls: ['https://www.umea.se/'], exclude: ['www.umea.se/sok?*'] },
    } as never)
    const impact = vi.spyOn(api.sources, 'impact').mockResolvedValue({ effects: ['scope'], liveDocuments: 10, usedBy: [], impactToken: 't1' })
    const update = vi.spyOn(api.sources, 'update').mockResolvedValue({} as never)
    const wrapper = mount(PiiActions, {
      // The canonical identity is what the crawler matches a found link by; the stored URL (a redirect's final address here)
      // differs, so both are offered.
      props: {
        documentId: 'd1', title: 'Kontakt', actions,
        exclude: { sourceId: 's1', urls: ['https://www.umea.se/kontakt/anna', 'https://www.umea.se/kontakt/anna/?utm_source=nyhetsbrev'] },
      },
      attachTo: document.body,
    })
    await wrapper.get('[data-test=pii-reject]').trigger('click')
    await flushPromises()
    expect([...document.body.querySelectorAll('[data-test=pii-reject-pattern]')].map((c) => c.textContent))
      .toEqual(['www.umea.se/kontakt/anna', 'www.umea.se/kontakt/anna/?utm_source=nyhetsbrev'])
    const box = document.body.querySelector<HTMLInputElement>('[data-test=pii-reject-exclude] input[type=checkbox]')!
    expect(box.getAttribute('aria-describedby')).toBe('pii-reject-patterns')
    expect(document.getElementById('pii-reject-patterns')!.textContent).toContain('www.umea.se/kontakt/anna')
    box.click()
    const reason = document.body.querySelector<HTMLTextAreaElement>('#pii-reject-reason')!
    reason.value = 'Sidan visar en privatpersons telefonnummer.'
    reason.dispatchEvent(new Event('input'))
    document.body.querySelector<HTMLFormElement>('#pii-reject-form')!.dispatchEvent(new Event('submit'))
    await flushPromises()
    await flushPromises()

    const settings = { startUrls: ['https://www.umea.se/'], exclude: ['www.umea.se/sok?*', 'www.umea.se/kontakt/anna', 'www.umea.se/kontakt/anna/?utm_source=nyhetsbrev'] }
    expect(impact).toHaveBeenCalledWith('s1', { settings })
    expect(update).toHaveBeenCalledWith('s1', { name: 'Webben', classification: 'public', settings, schedule: null, version: 'v7', impactToken: 't1' })
    expect(wrapper.emitted('rejected')).toHaveLength(1)
    wrapper.unmount()
  })

  it('says the reject stands when the exclude patterns could not be added, and points an upload to removing the file', async () => {
    vi.spyOn(api.documents, 'piiReject').mockResolvedValue({ jobId: 'r1' })
    vi.spyOn(api.jobs, 'get').mockResolvedValue(job('r1', 'succeeded'))
    vi.spyOn(api.sources, 'get').mockRejectedValue(new Error('network'))
    const wrapper = mount(PiiActions, {
      // The same form twice gives one pattern.
      props: { documentId: 'd1', title: 'Kontakt', actions, exclude: { sourceId: 's1', urls: ['https://www.umea.se/a*b', 'https://www.umea.se/a*b'] } }, attachTo: document.body,
    })
    await wrapper.get('[data-test=pii-reject]').trigger('click')
    await flushPromises()
    expect([...document.body.querySelectorAll('[data-test=pii-reject-pattern]')].map((c) => c.textContent)).toEqual(['re:^www\\.umea\\.se/a\\*b$'])
    document.body.querySelector<HTMLInputElement>('[data-test=pii-reject-exclude] input[type=checkbox]')!.click()
    const reason = document.body.querySelector<HTMLTextAreaElement>('#pii-reject-reason')!
    reason.value = 'Sidan visar en privatpersons telefonnummer.'
    reason.dispatchEvent(new Event('input'))
    document.body.querySelector<HTMLFormElement>('#pii-reject-form')!.dispatchEvent(new Event('submit'))
    await flushPromises()
    await flushPromises()
    expect(document.body.querySelector('[data-test=pii-reject-error]')!.textContent).toContain('The document has been rejected, but the page could not be added')
    expect(document.body.querySelector('[data-test=pii-reject-confirm]')).toBeNull()
    expect(wrapper.emitted('rejected')).toHaveLength(1)
    wrapper.unmount()
    document.body.innerHTML = ''

    const upload = mount(PiiActions, { props: { documentId: 'd1', title: 'Protokoll.pdf', actions, upload: true }, attachTo: document.body })
    await upload.get('[data-test=pii-reject]').trigger('click')
    await flushPromises()
    expect(document.body.querySelector('[data-test=pii-reject-upload]')!.textContent).toBe(L.rejectUpload)
    upload.unmount()
  })
})
