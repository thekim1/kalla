import { afterEach, describe, expect, it, vi } from 'vitest'
import { nextTick } from 'vue'
import { flushPromises, mount } from '@vue/test-utils'
import { api } from '@/api'
import { ApiError } from '@/api/client'
import type { Collection, Role, Source } from '@/api/types'
import { closedFixture, collection as collectionFixture } from '@/test/fixtures'
import { signedInAs } from '@/test/helpers'
import { ERROR_MESSAGES } from '@/utils/messages'
import SourceCloseDrawer from './SourceCloseDrawer.vue'
import SourceDrawer from './SourceDrawer.vue'
import SourceEditDrawer from './SourceEditDrawer.vue'
import { closedErrors, newClosedForm, todayInSweden } from './closed'

const internal = collectionFixture({ classification: 'internal' })
const source = {
  id: 's1', collectionId: 'c1', type: 'crawl', name: 'Staff pages', classification: 'internal', state: 'active', settings: { startUrls: ['https://staff.example/'] },
  schedule: null, scheduleInForce: null, nextRunAt: null, pipelineId: 'p1', containsThirdPartyText: true, updatedAt: '', updatedBy: null, version: '7',
} as Source
const today = todayInSweden()
const saved = { ...source, id: 's2' }

const body = () => document.body
const text = () => body().textContent!
const find = <T extends HTMLElement = HTMLElement>(selector: string) => body().querySelector<T>(selector)
function input(selector: string, value: string): void {
  const el = find<HTMLInputElement>(selector)!
  el.value = value
  el.dispatchEvent(new Event('input'))
}
async function click(selector: string): Promise<void> {
  find(selector)!.click()
  await flushPromises()
}

async function add(collection: Collection = internal, role: Role = 'rag-department-admin') {
  signedInAs(role)
  const sync = vi.spyOn(api.sources, 'sync').mockResolvedValue({ jobId: 'j', runId: null, alreadyRunning: false, kind: 'sync' })
  const create = vi.spyOn(api.collections, 'addSource').mockResolvedValue(saved)
  const wrapper = mount(SourceDrawer, { props: { open: false, collection }, attachTo: document.body })
  await wrapper.setProps({ open: true })
  await flushPromises()
  input('#source-name', 'Intranet')
  input('#source-urls', 'https://intra.example/')
  return { wrapper, create, sync }
}

afterEach(() => {
  vi.restoreAllMocks()
  document.body.innerHTML = ''
})

describe('Add source: a website that is not open to everyone', () => {
  it('is open unless the form says otherwise, and then nothing more is asked or sent', async () => {
    const { wrapper, create, sync } = await add()
    expect(text()).toContain('Is the website open to everyone?')
    expect(find<HTMLInputElement>('[data-test=website-open] input')!.checked).toBe(true)
    expect(find('[data-test=closed-fields]')).toBeNull()
    await click('[data-test=save]')
    expect(create).toHaveBeenCalledOnce()
    expect(create.mock.calls[0]![1]).not.toHaveProperty('closed')
    expect(sync).toHaveBeenCalledOnce()
    wrapper.unmount()
  })

  it('is not checked, previewed or fetched before its approval, and says so', async () => {
    const { wrapper, create, sync } = await add()
    expect([find('[data-test=check]'), find('[data-test=preview]')].every(Boolean)).toBe(true)
    await click('[data-test=website-closed] input')
    expect([find('[data-test=check]'), find('[data-test=preview]')]).toEqual([null, null])
    expect(find('[data-test=closed-later]')!.textContent).toBe('The website is not checked or fetched yet. A platform administrator approves it first. After that you can preview it on the source’s page.')
    await click('#source-readers-everyone')
    await click('#source-everyone-gets')
    await click('#source-owner-agreed')
    input('#source-agreed-by', 'Web team')
    input('#source-agreed-on', today)
    await click('[data-test=save]')
    expect(create).toHaveBeenCalledOnce()
    expect(sync).not.toHaveBeenCalled()
    wrapper.unmount()
  })

  it('shows all three answers; the two Källa cannot follow say why and save nothing', async () => {
    const { wrapper, create } = await add()
    await click('[data-test=website-closed] input')
    expect(text()).toContain('Who can read these pages today?')
    for (const answer of ['Everyone who works here', 'Some departments or groups', 'It differs from page to page, or I don’t know']) expect(text()).toContain(answer)

    for (const [answer, code] of [['some', 'closed_readers_some'], ['mixed', 'closed_readers_mixed']] as const) {
      await click(`#source-readers-${answer}`)
      expect(find('[data-test=readers-refused]')!.textContent!.trim()).toBe(ERROR_MESSAGES[code])
      expect(find('[data-test=closed-confirmations]')).toBeNull()
      expect(find('[data-test=save]')!.getAttribute('aria-disabled')).toBe('true')
      find('#source-create')!.dispatchEvent(new Event('submit', { cancelable: true }))
      await flushPromises()
    }
    expect(create).not.toHaveBeenCalled()
    wrapper.unmount()
  })

  it('asks for the two confirmations and who agreed, once, and sends the answers with the source', async () => {
    const { wrapper, create } = await add()
    await click('[data-test=website-closed] input')
    await click('[data-test=save]')
    expect(create).not.toHaveBeenCalled()
    expect(text()).toContain('Choose who can read the pages.')
    expect(document.activeElement?.id).toBe('source-readers-everyone')

    await click('#source-readers-everyone')
    await click('[data-test=save]')
    expect(create).not.toHaveBeenCalled()
    expect(text().split('Tick the box to confirm.').length - 1).toBe(2)
    expect(document.activeElement?.id).toBe('source-everyone-gets')

    await click('#source-everyone-gets')
    await click('#source-owner-agreed')
    input('#source-agreed-by', ' Web team ')
    // Each message goes as its answer becomes valid, before the next save.
    await nextTick()
    expect(text()).not.toContain('Tick the box to confirm.')
    expect(text()).not.toContain('Enter who agreed.')
    expect(find('#source-agreed-by')!.getAttribute('aria-invalid')).toBeNull()
    input('#source-agreed-on', '2999-01-01')
    await nextTick()
    expect(text()).toContain('Enter the date, today or earlier.')
    await click('[data-test=save]')
    expect(text()).toContain('Enter the date, today or earlier.')
    input('#source-agreed-on', today)
    await nextTick()
    expect(text()).not.toContain('Enter the date, today or earlier.')
    await click('[data-test=save]')
    expect(create).toHaveBeenCalledOnce()
    expect(create.mock.calls[0]![1].closed).toEqual({
      readers: 'everyone', everyoneGetsAnswers: true, ownerAgreed: true, ownerAgreedBy: 'Web team', ownerAgreedOn: today,
    })
    // At most three confirmations: these are the only checkboxes of the answer.
    wrapper.unmount()
  })

  it('is never Public: the level is not a choice, and a Public knowledge base cannot take it', async () => {
    const { wrapper } = await add()
    await click('[data-test=website-closed] input')
    const level = (value: string) => find<HTMLOptionElement>(`#source-level option[value=${value}]`)!
    expect([level('public').disabled, level('internal').disabled]).toEqual([true, false])
    wrapper.unmount()

    const other = await add(collectionFixture({ classification: 'public' }))
    await click('[data-test=website-closed] input')
    expect(find('[data-test=closed-public]')!.textContent!.trim()).toBe(ERROR_MESSAGES.closed_never_public)
    expect(find('[data-test=closed-fields]')).toBeNull()
    expect(find('[data-test=save]')!.getAttribute('aria-disabled')).toBe('true')
    other.wrapper.unmount()
  })

  it('is a department administrator’s: an editor reads why, and adds open websites as before', async () => {
    const { wrapper, create } = await add(internal, 'rag-editor')
    expect(find<HTMLInputElement>('[data-test=website-closed] input')!.disabled).toBe(true)
    expect(text()).toContain('Only a department administrator can add a website that isn’t open to everyone.')
    await click('[data-test=save]')
    expect(create).toHaveBeenCalledOnce()
    wrapper.unmount()
  })

  it('is not asked for files, also when the answer was given for a website first', async () => {
    const { wrapper, create } = await add()
    await click('[data-test=website-closed] input')
    await click('[data-test=type-upload] input')
    expect(find('[data-test=open-to-everyone]')).toBeNull()
    await click('[data-test=save]')
    expect(create.mock.calls[0]![1]).not.toHaveProperty('closed')
    wrapper.unmount()
  })
})

describe('Marking a source that exists', () => {
  async function open(s: Source = source) {
    signedInAs('rag-department-admin')
    const wrapper = mount(SourceCloseDrawer, { props: { open: false, source: s }, attachTo: document.body })
    await wrapper.setProps({ open: true })
    await flushPromises()
    return wrapper
  }

  it('sends the same answers with the version, and shows a refusal at its field', async () => {
    const close = vi.spyOn(api.sources, 'close').mockRejectedValueOnce(new ApiError(400, 'POST', {
      status: 400, title: 'x', errors: { 'closed.ownerAgreedBy': ['x'] }, errorCodes: { 'closed.ownerAgreedBy': [{ code: 'invalid_value' }] },
    })).mockResolvedValue(saved)
    const wrapper = await open()
    await click('#close-readers-everyone')
    await click('#close-everyone-gets')
    await click('#close-owner-agreed')
    input('#close-agreed-by', 'Web team')
    input('#close-agreed-on', today)
    await click('[data-test=save-closed]')
    expect(text()).toContain(ERROR_MESSAGES.invalid_value!)
    expect(wrapper.emitted('saved')).toBeUndefined()
    await click('[data-test=save-closed]')
    expect(close).toHaveBeenLastCalledWith('s1', {
      closed: { readers: 'everyone', everyoneGetsAnswers: true, ownerAgreed: true, ownerAgreedBy: 'Web team', ownerAgreedOn: today }, version: '7',
    })
    expect(wrapper.emitted('saved')).toEqual([[saved]])
    wrapper.unmount()
  })

  it('says to raise a Public source first, which fetches its pages again', async () => {
    const wrapper = await open({ ...source, classification: 'public' })
    expect(find('[data-test=closed-public]')!.textContent).toContain('Raise the information class of its knowledge base, and then of the source')
    expect(find('[data-test=save-closed]')).toBeNull()
    wrapper.unmount()
  })

  it.each(['closed_fetched_lower', 'closed_fetching_again'])('shows the refusal of a source with pages left at the level it had: %s', async (code) => {
    vi.spyOn(api.sources, 'close').mockRejectedValue(new ApiError(409, 'POST', { status: 409, title: 'x', code }))
    const wrapper = await open()
    await click('#close-readers-everyone')
    await click('#close-everyone-gets')
    await click('#close-owner-agreed')
    input('#close-agreed-by', 'Web team')
    input('#close-agreed-on', today)
    await click('[data-test=save-closed]')
    expect(text()).toContain(ERROR_MESSAGES[code]!)
    expect(wrapper.emitted('saved')).toBeUndefined()
    wrapper.unmount()
  })
})

describe('A marked source in Edit', () => {
  it('offers no level below its own, and a refusal shows at the level', async () => {
    signedInAs('rag-department-admin')
    vi.spyOn(api.sources, 'impact').mockResolvedValue({ effects: [], liveDocuments: 0, usedBy: [], impactToken: null })
    vi.spyOn(api.sources, 'update').mockRejectedValue(new ApiError(400, 'POST', {
      status: 400, title: 'x', errors: { classification: ['x'] }, errorCodes: { classification: [{ code: 'closed_never_public' }] },
    }))
    const marked: Source = {
      ...source, closed: closedFixture(),
    }
    const wrapper = mount(SourceEditDrawer, { props: { open: false, source: marked, collection: collectionFixture({ classification: 'sensitive' }) }, attachTo: document.body })
    await wrapper.setProps({ open: true })
    await flushPromises()
    expect([...body().querySelectorAll<HTMLOptionElement>('#edit-level option')].map((o) => [o.value, o.disabled])).toEqual([
      ['public', true], ['internal', false], ['sensitive', false],
    ])
    await click('[data-test=save-source]')
    expect(text()).toContain(ERROR_MESSAGES.closed_never_public!)
    wrapper.unmount()
  })
})

describe('Another website in a marked source', () => {
  it('says what it means before it is saved', async () => {
    signedInAs('rag-department-admin')
    vi.spyOn(api.sources, 'impact').mockResolvedValue({ effects: ['closed-hosts', 'scope'], liveDocuments: 3, usedBy: [], impactToken: 't' })
    const update = vi.spyOn(api.sources, 'update').mockResolvedValue(source)
    const wrapper = mount(SourceEditDrawer, { props: { open: false, source, collection: internal }, attachTo: document.body })
    await wrapper.setProps({ open: true })
    await flushPromises()
    input('#edit-urls', 'https://staff.example/\nhttps://hr.example/')
    await click('[data-test=save-source]')
    expect(update).not.toHaveBeenCalled()
    expect(find('[data-test=impact-closed-hosts]')!.textContent).toContain('MCP clients can’t search the knowledge base until a platform administrator allows it again.')
    await click('[data-test=save-source]')
    expect(update).toHaveBeenCalledOnce()
    wrapper.unmount()
  })
})

describe('The answers’ checks', () => {
  it('names every missing answer, and today is Sweden’s day', () => {
    expect(Object.values(closedErrors(newClosedForm(), '2026-12-23')).every(Boolean)).toBe(true)
    expect(todayInSweden(new Date('2026-12-23T23:30:00Z'))).toBe('2026-12-24')
  })
})
