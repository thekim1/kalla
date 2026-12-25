import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub, type VueWrapper } from '@vue/test-utils'
import { api } from '@/api'
import { ApiError } from '@/api/client'
import type { Assistant, AssistantDraft, ClientSummary, SkillSummary, SkillVersion, ToolSummary, VersionDiff } from '@/api/types'
import { collectionSummary } from '@/test/fixtures'
import { button, openMenu, signedInAs } from '@/test/helpers'
import { formatNumber } from '@/utils/format'
import { ASSISTANT, ASSISTANT_SKILLS, ASSISTANT_TOOLS, MODEL_AVAILABILITY, UNSAVED, USAGE } from '@/utils/labels'
import AssistantView from './AssistantView.vue'

// `?tab=` through a route the tests set; tab changes go to router.replace.
const route = vi.hoisted(() => ({ query: {} as Record<string, string> }))
const replace = vi.hoisted(() => vi.fn())
const push = vi.hoisted(() => vi.fn())
vi.mock('vue-router', async (original) => ({ ...(await original<typeof import('vue-router')>()), useRoute: () => route, useRouter: () => ({ push, replace }) }))
beforeEach(() => {
  route.query = {}
  replace.mockReset()
})

const assistant: Assistant = {
  id: 'a1', slug: 'bygglov', name: 'Bygglovsassistenten', description: null, contactName: null, contactEmail: null, departmentId: 'd1', ownerTeamId: null,
  classification: 'internal', historyMode: 'none', retentionDays: 90, state: 'active', publishedVersion: null, generalKnowledge: null, rerankers: [],
  draft: { number: 1, updatedAt: '2026-11-01T10:00:00Z', baseChanged: false, version: 'd7' }, audienceClientIds: [], updatedAt: '2026-11-01T10:00:00Z',
  updatedBy: null, version: 'a3',
}

const draft: AssistantDraft = {
  number: 1, gatewayModel: null, systemPrompt: '', querySteps: {}, notFound: {}, collectionLinks: [], updatedAt: '', version: 'd7',
  warnings: [{ code: 'assistant_contact_missing', params: null, affected: [] }],
}

const noText = { changed: false, tooLong: false, lines: [] }
const versionDiff: VersionDiff = {
  from: 3, to: 4, toDraft: true, changed: true, settings: [{ name: 'model', from: 'fors/chat-eu', to: 'fors/chat' }], collectionsAdded: [], collectionsRemoved: [],
  topicsChanged: [], notFoundSv: noText, notFoundEn: noText,
  instructions: { changed: true, tooLong: false, lines: [{ op: 'delete', text: 'Svara kort.' }, { op: 'insert', text: 'Svara kort och vänligt.' }] },
}

function mocks() {
  vi.spyOn(api.assistants, 'get').mockResolvedValue(assistant)
  vi.spyOn(api.assistants, 'draft').mockResolvedValue(draft)
  vi.spyOn(api.gateway, 'models').mockResolvedValue([
    { name: 'bge-m3', kind: 'model', modelKind: 'embedding', residencies: ['OnPrem'] },
    { name: 'fors/chat-eu', kind: 'model', modelKind: 'chat', residencies: ['Eu'] },
    { name: 'fors/chat', kind: 'route', modelKind: 'chat', residencies: ['OnPrem', 'Eu'] },
  ])
  vi.spyOn(api.collections, 'list').mockResolvedValue({ total: 2, items: [
    collectionSummary(),
    collectionSummary({ id: 'c2', slug: 'annan', name: 'Annan förvaltning', departmentId: 'd2', departmentName: 'Annan', shared: false }),
  ] })
  vi.spyOn(api.clients, 'list').mockResolvedValue([{ id: 'k1', name: 'Open WebUI (pilot)', kind: 'open-webui', classificationCeiling: 'internal', isEnabled: true, isManagedByDeployment: false, activeKeys: 1, lastUsedAt: null }])
  vi.spyOn(api.assistantTests, 'questions').mockResolvedValue([])
  vi.spyOn(api.assistants, 'diff').mockResolvedValue(versionDiff)
  vi.spyOn(api.skills, 'list').mockResolvedValue({ total: 0, items: [] })
  vi.spyOn(api.tools, 'list').mockResolvedValue([])
}

/** Publish draft opens its dialog (B-82); this presses its Publish, after ticking V36's confirmation when asked. */
async function publishThroughDialog(wrapper: VueWrapper, confirmGeneralKnowledge = false): Promise<void> {
  await wrapper.get('[data-test=publish]').trigger('click')
  await flushPromises()
  if (confirmGeneralKnowledge) {
    const box = document.body.querySelector<HTMLInputElement>('[data-test=publish-confirm-general-knowledge] input')!
    box.click()
    await flushPromises()
  }
  document.body.querySelector<HTMLButtonElement>('[data-test=publish-confirm]')!.click()
  await flushPromises()
}

describe('Assistant (admin design §5.5.4; #278 slice 3)', () => {
  it('has Publish draft as its one primary action beside Compare with published, and the rest in the ⋯ menu by role (§5.5.4, §5.12 rule 1)', async () => {
    const header = async (roles: string[], overrides: Partial<Assistant>) => {
      signedInAs(...roles)
      mocks()
      vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, ...overrides })
      const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
      await flushPromises()
      const header = wrapper.get('header')
      const primary = header.findAll('.bg-accent').map((b) => b.text())
      const compare = header.find('[data-test=compare-published]').exists()
      const menu = header.find('[data-test=menu-button]')
      let items: string[] = []
      if (menu.exists()) {
        expect(menu.attributes('aria-label')).toBe('More actions for Bygglovsassistenten')
        await menu.trigger('click')
        items = openMenu().findAll('[role=menuitem]').map((i) => i.text().replace(/^[a-z_]+/, ''))
      }
      wrapper.unmount()
      return { primary, compare, items }
    }
    const editorItems = ['Edit name and contact', 'Copy', 'Archive']
    expect(await header(['rag-editor'], { publishedVersion: 2 })).toEqual({ primary: ['Publish draft'], compare: true, items: editorItems })
    expect(await header(['rag-editor'], { publishedVersion: null })).toEqual({ primary: ['Publish draft'], compare: false, items: editorItems })
    expect(await header(['rag-editor'], { publishedVersion: 2, draft: null })).toEqual({ primary: [], compare: false, items: editorItems })
    expect(await header(['rag-department-admin'], { publishedVersion: 2 })).toEqual({ primary: ['Publish draft'], compare: true, items: [...editorItems, 'Delete…'] })
    expect(await header(['rag-platform-admin'], { state: 'archived' })).toEqual({
      primary: ['Publish draft'], compare: false, items: ['Edit name and contact', 'Copy', 'Change department', 'Bring back', 'Delete…'],
    })
    expect(await header(['rag-viewer'], { publishedVersion: 2 })).toEqual({ primary: [], compare: true, items: [] })
  })

  it('names a linked knowledge base only once the list has come, with a busy line before it (never its id)', async () => {
    signedInAs('rag-editor')
    mocks()
    vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, collectionLinks: [{ collectionId: 'c1', tags: [] }] })
    let answer!: (p: { total: number; items: ReturnType<typeof collectionSummary>[] }) => void
    vi.spyOn(api.collections, 'list').mockReturnValue(new Promise((resolve) => { answer = resolve }))
    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()
    const knowledge = () => wrapper.get('[data-test=knowledge]').text()
    expect(wrapper.find('[data-test=knowledge-loading]').exists()).toBe(true)
    expect(knowledge()).not.toContain('c1')
    answer({ total: 1, items: [collectionSummary()] })
    await flushPromises()
    expect(wrapper.find('[data-test=knowledge-loading]').exists()).toBe(false)
    expect(knowledge()).toContain('Bygglov')
    wrapper.unmount()
  })

  it('saves the draft with model, instructions and a knowledge base picked with a topic, and shows the V-rule warnings in plain words', async () => {
    signedInAs('rag-editor')
    mocks()
    const list = vi.spyOn(api.collections, 'list')
    const save = vi.spyOn(api.assistants, 'saveDraft').mockResolvedValue({ ...draft, gatewayModel: 'fors/chat-eu', warnings: [], version: 'd8' })

    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()

    expect(wrapper.get('[data-test=warnings]').text()).toContain('Add a description and a contact before you publish.')
    // The model name is on the Access tab, not in the page's subtitle (admin design §5.7).
    expect(wrapper.get('header').text()).not.toContain('bygglov')
    const options = wrapper.findAll('#assistant-model option').map((o) => o.text())
    expect(options).toContain('fors/chat-eu')
    expect(options).toContain('fors/chat') // a route alias is a chat model
    expect(options).not.toContain('bge-m3') // embedding models are not answer models (#363 point 1): the mirror's modelKind, not kind
    // The picker reads every knowledge base the user may see (view=all): Ours is the assistant's department, Shared with us
    // the others, each with level, document count and topics.
    expect(list).toHaveBeenCalledWith({ pageSize: 200, view: 'all' })
    expect(wrapper.text()).toContain('No knowledge base is linked yet.')
    await wrapper.get('[data-test=add-knowledge]').trigger('click')
    await flushPromises()
    const picker = () => document.body.querySelector('[data-test=picker]')!.textContent!
    expect(picker()).toContain('Bygglov')
    expect(picker()).toContain('Stadsbyggnad · Internal · 0 documents · not published')
    expect(picker()).not.toContain('Annan förvaltning')
    document.body.querySelector<HTMLButtonElement>('[role=tab][id$=-picker-tab-shared]')!.click()
    await flushPromises()
    expect(picker()).toContain('Annan förvaltning')
    expect(picker()).not.toContain('Bygglov')
    document.body.querySelector<HTMLButtonElement>('[role=tab][id$=-picker-tab-mine]')!.click()
    await flushPromises()
    document.body.querySelector<HTMLButtonElement>('[aria-label="Add Bygglov"]')!.click()
    await flushPromises()

    // One row per link (§5.5.4): the knowledge base, "all topics" or the count, Limit to topics and the row's ⋯ menu.
    const link = wrapper.get('[data-test=link-c1]')
    expect(link.text()).toContain('Bygglov (not published)')
    expect(link.get('[data-test=topics-summary]').text()).toBe('all topics')
    expect(link.find('form').exists()).toBe(false)
    expect(link.get('[data-test=menu-button]').attributes('aria-label')).toBe('Actions for Bygglov')
    const limit = link.get('[data-test=limit-topics]')
    expect(limit.attributes('aria-expanded')).toBe('false')
    await limit.trigger('click')
    expect(limit.attributes('aria-expanded')).toBe('true')
    expect(link.get('form').attributes('id')).toBe(limit.attributes('aria-controls'))
    expect(link.get('label').text()).toBe('Limit to topics (empty: all topics)')
    await link.get('input').setValue('bygglov')
    await link.get('form').trigger('submit')
    expect(link.find('.font-mono').text()).toBe('bygglov')
    expect(link.get('[data-test=topics-summary]').text()).toBe('1 topic')

    await wrapper.get('#assistant-model').setValue('fors/chat-eu')
    await wrapper.get('#assistant-prompt').setValue('Svara kort.')
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()

    expect(save).toHaveBeenCalledWith('a1', {
      gatewayModel: 'fors/chat-eu', systemPrompt: 'Svara kort.', collectionLinks: [{ collectionId: 'c1', tags: ['bygglov'] }], querySteps: { answer: { generalKnowledge: 'off' } }, notFound: {}, skills: [], tools: [], version: 'd7',
    })
    expect(wrapper.find('[data-test=warnings]').exists()).toBe(false)
    wrapper.unmount()
  })

  it('shows a shared knowledge base with its owner, and removes a topic or the link', async () => {
    signedInAs('rag-editor')
    mocks()
    vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, collectionLinks: [{ collectionId: 'c2', tags: ['avfall', 'kompost'] }, { collectionId: 'c1', tags: [] }] })
    const save = vi.spyOn(api.assistants, 'saveDraft').mockResolvedValue({ ...draft, warnings: [], version: 'd8' })

    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()

    expect(wrapper.get('[data-test=link-c2]').text()).toContain('Annan förvaltning (Annan, shared)')
    expect(wrapper.get('[data-test=link-c2] [data-test=topics-summary]').text()).toBe('2 topics')
    await wrapper.get('[aria-label="Remove the topic avfall"]').trigger('click')
    await wrapper.get('[data-test=link-c1] [data-test=menu-button]').trigger('click')
    await openMenu().get('[data-test=menu-remove]').trigger('click')
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()

    expect(save.mock.calls[0]![1].collectionLinks).toEqual([{ collectionId: 'c2', tags: ['kompost'] }])
  })

  it('says in the draft form\'s lead what saving does, per state, and names the header\'s menu item Edit name and contact (UI4 B; admin design §5.7)', async () => {
    signedInAs('rag-editor')
    mocks()
    vi.spyOn(api.assistants, 'version').mockResolvedValue({
      number: 2, state: 'published', gatewayModel: null, systemPrompt: '', querySteps: {}, notFound: {}, collectionLinks: [],
      restoredFrom: null, createdAt: '2026-11-01T10:00:00Z', createdBy: 'anna', publishedAt: '2026-11-01T10:00:00Z', publishedBy: 'anna',
    })
    const get = vi.spyOn(api.assistants, 'get')

    const lead = async (a: Assistant) => {
      get.mockResolvedValue(a)
      const wrapper = mount(AssistantView, { props: { id: 'a1' } })
      await flushPromises()
      const text = wrapper.get('[data-test=draft-lead]').text()
      await wrapper.get('[data-test=menu-button]').trigger('click')
      expect(openMenu().get('[data-test=menu-edit]').text()).toContain('Edit name and contact')
      await wrapper.get('[data-test=menu-button]').trigger('click')
      wrapper.unmount()
      return text
    }

    expect(await lead(assistant)).toBe('Saving keeps a draft; publish it to make the assistant available.')
    expect(await lead({ ...assistant, publishedVersion: 2, draft: null })).toBe('Saving starts a draft from version 2; version 2 stays live until you publish.')
    expect(await lead({ ...assistant, publishedVersion: 2 })).toBe('Draft changed since version 2.')
  })

  it('shows general knowledge as one scale with the chosen level\'s help under it, tied to the group (UI4 B, B-78)', async () => {
    signedInAs('rag-editor')
    mocks()
    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()

    const group = wrapper.get('[data-test=general-knowledge]')
    expect(group.findAll('[data-test=general-knowledge-scale] label').map((l) => l.text())).toEqual(['Off', 'Supplement', 'Fallback', 'Open'])
    expect(group.attributes('aria-describedby')).toBe('assistant-general-knowledge-help')
    const help = () => wrapper.get('#assistant-general-knowledge-help').text()
    expect(help()).toBe(ASSISTANT.generalKnowledgeLevels.off!.help)
    for (const g of ['supplement', 'fallback', 'open'] as const) {
      await wrapper.get(`#assistant-general-knowledge-${g}`).setValue(true)
      expect(help()).toBe(ASSISTANT.generalKnowledgeLevels[g]!.help) // one line, the chosen level's
    }
  })

  it('discards the draft\'s changes back to the saved values, and says before the first publish what saving does (B-77)', async () => {
    signedInAs('rag-editor')
    mocks()
    vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, publishedVersion: null })
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    const prompt = wrapper.get('#assistant-prompt').element as HTMLTextAreaElement
    const saved = prompt.value

    await wrapper.get('#assistant-prompt').setValue('Något annat.')
    expect(wrapper.get('[data-test=save-bar-consequence]').text()).toContain(UNSAVED.firstDraftConsequence)
    await wrapper.get('[data-test=save-bar-discard]').trigger('click')
    await flushPromises()
    ;[...document.body.querySelectorAll('dialog button')].find((b) => b.textContent?.trim() === 'Discard')!.dispatchEvent(new MouseEvent('click', { bubbles: true }))
    await flushPromises()
    expect(prompt.value).toBe(saved)
    expect(wrapper.find('[data-test=save-bar]').exists()).toBe(false)
    wrapper.unmount()
  })

  it('saves the draft through the save bar with its consequence, and asks before a tab change with unsaved changes (B-77)', async () => {
    signedInAs('rag-editor')
    mocks()
    vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, publishedVersion: 2 })
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    expect(wrapper.find('[data-test=save-bar]').exists()).toBe(false)

    await wrapper.get('#assistant-prompt').setValue('Svara kort och tydligt.')
    expect(wrapper.get('[data-test=save-bar-count]').text()).toBe('1 unsaved change')
    expect(wrapper.get('[data-test=save-bar-consequence]').text()).toContain('Version 2 stays published until you publish the draft')

    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    await wrapper.get('#assistant-tab-access').trigger('click')
    await flushPromises()
    expect(confirm).toHaveBeenCalledWith(UNSAVED.switchTabKept)
    expect(wrapper.find('#assistant-panel-build').exists()).toBe(true) // stayed

    confirm.mockReturnValue(true)
    await wrapper.get('#assistant-tab-access').trigger('click')
    await flushPromises()
    expect(wrapper.find('#assistant-panel-access').exists()).toBe(true)
    confirm.mockRestore()
    wrapper.unmount()
  })

  it('sends each link back with the topics it was loaded with', async () => {
    signedInAs('rag-editor')
    mocks()
    vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, gatewayModel: 'fors/chat-eu', collectionLinks: [{ collectionId: 'c1', tags: ['bygglov', 'altan'] }] })
    const save = vi.spyOn(api.assistants, 'saveDraft').mockResolvedValue({ ...draft, warnings: [], version: 'd8' })

    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()
    await wrapper.get('#assistant-prompt').setValue('Svara kort och tydligt.') // the save bar shows once something has changed (B-77)
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()

    expect(save.mock.calls[0]![1].collectionLinks).toEqual([{ collectionId: 'c1', tags: ['bygglov', 'altan'] }])
  })

  it('keeps the model and the query settings in a collapsed Advanced section, and saves from it', async () => {
    signedInAs('rag-editor')
    mocks()
    vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, rerankers: ['gateway'] })
    vi.spyOn(api.assistants, 'draft').mockResolvedValue({
      ...draft, systemPrompt: 'Du svarar invånare.', querySteps: { retrieval: { topK: 8, filters: { tags: ['x'] } }, answer: { generalKnowledge: 'off', language: 'sv' } },
    })
    const save = vi.spyOn(api.assistants, 'saveDraft').mockResolvedValue({ ...draft, warnings: [], version: 'd8' })

    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()

    // The first draft's instructions (the platform default) are on the Build tab; the model is under Advanced.
    expect((wrapper.get('#assistant-prompt').element as HTMLTextAreaElement).value).toBe('Du svarar invånare.')
    const advanced = wrapper.get('[data-test=advanced]')
    expect((advanced.element as HTMLDetailsElement).open).toBe(false)
    expect(advanced.get('summary').text()).toBe('Advanced: model, follow-up questions, history, length')
    expect(advanced.find('#assistant-model').exists()).toBe(true)
    expect((wrapper.get('#assistant-top-k').element as HTMLInputElement).value).toBe('8')
    expect((wrapper.get('#assistant-language').element as HTMLSelectElement).value).toBe('sv')

    await advanced.get('summary').trigger('click')
    await wrapper.get('#assistant-model').setValue('fors/chat-eu')
    await wrapper.get('#assistant-top-k').setValue('99')
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(save).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain('Enter a number from 1 to 50, or leave it empty.')

    await wrapper.get('#assistant-top-k').setValue('12')
    await wrapper.get('[data-test=use-model-output] input').setValue(false)
    await wrapper.get('#assistant-max-tokens').setValue('800')
    await wrapper.get('#assistant-temperature').setValue('0,2')
    await wrapper.get('[data-test=condense] input').setValue(false)
    // Rerank (B-12, B-16) is off by default and stored only when a reranker is chosen; here the platform has the gateway's.
    const rerank = wrapper.get('#assistant-rerank').element as HTMLSelectElement
    expect(rerank.value).toBe('')
    expect(rerank.disabled).toBe(false)
    expect([...rerank.options].filter((o) => o.disabled).map((o) => o.value)).toEqual(['chat'])
    await wrapper.get('#assistant-rerank').setValue('gateway')
    await wrapper.get('#assistant-language').setValue('')
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()

    // Other keys of a step are kept (filters); an emptied field drops its key.
    expect(save).toHaveBeenCalledWith('a1', expect.objectContaining({
      gatewayModel: 'fors/chat-eu', systemPrompt: 'Du svarar invånare.',
      querySteps: {
        retrieval: { topK: 12, filters: { tags: ['x'] }, rerank: 'gateway' }, answer: { generalKnowledge: 'off', maxOutputTokens: 800, temperature: 0.2 }, condense: { enabled: false },
      },
    }))
  })

  it('disables the rerank choice with a hint while the platform has no rerank model, the usual setup (B-16)', async () => {
    signedInAs('rag-editor')
    mocks()
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()

    const rerank = wrapper.get('#assistant-rerank').element as HTMLSelectElement
    expect(rerank.disabled).toBe(true)
    expect(rerank.value).toBe('')
    expect(wrapper.get('[data-test=advanced]').text()).toContain(ASSISTANT.rerankNone)
    expect(wrapper.get('[data-test=advanced]').text()).not.toContain(ASSISTANT.rerankHint)
  })

  it('keeps a stored reranker the platform has no model for, with a hint that the plain ranking is used (B-16)', async () => {
    signedInAs('rag-editor')
    mocks()
    vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, querySteps: { retrieval: { rerank: 'chat' } } })
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()

    const rerank = wrapper.get('#assistant-rerank').element as HTMLSelectElement
    expect(rerank.disabled).toBe(false)
    expect(rerank.value).toBe('chat')
    expect([...rerank.options].filter((o) => o.disabled).map((o) => o.value)).toEqual(['gateway'])
    expect(wrapper.get('[data-test=advanced]').text()).toContain(ASSISTANT.rerankMissing)
  })

  describe('"Open in <client>" (§5.4 step 13, #363 point 2)', () => {
    const portalClients: ClientSummary[] = [
      { id: 'k1', name: 'Open WebUI (pilot)', kind: 'open-webui', classificationCeiling: 'internal', isEnabled: true, isManagedByDeployment: false, activeKeys: 1, lastUsedAt: null, portalUrl: 'https://chat.example.invalid' },
      { id: 'k2', name: 'Webb', kind: 'integration', classificationCeiling: 'public', isEnabled: true, isManagedByDeployment: false, activeKeys: 1, lastUsedAt: null, portalUrl: 'https://webb.example.invalid' },
      { id: 'k3', name: 'Integration utan UI', kind: 'integration', classificationCeiling: 'public', isEnabled: true, isManagedByDeployment: false, activeKeys: 1, lastUsedAt: null, portalUrl: null },
    ]

    async function mountWith(overrides: Partial<Assistant>) {
      signedInAs('rag-viewer')
      mocks()
      vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, ...overrides })
      vi.spyOn(api.clients, 'list').mockResolvedValue(portalClients)
      const wrapper = mount(AssistantView, { props: { id: 'a1' } })
      await flushPromises()
      return wrapper
    }

    it('says who gets answers from a website that isn’t open to everyone, for the apps with one key for all their users', async () => {
      const wrapper = await mountWith({ publishedVersion: 2, audienceClientIds: ['k1', 'k2'], closedHosts: ['intra.example'] })
      await wrapper.get('#assistant-tab-access').trigger('click')
      await flushPromises()
      expect(wrapper.findAll('[data-test=closed-app]').map((p) => p.text())).toEqual([
        'Webb doesn’t tell Källa who is asking. Everyone who can open Webb can get answers from intra.example, which isn’t open to everyone.',
      ])
      wrapper.unmount()
      const open = await mountWith({ publishedVersion: 2, audienceClientIds: ['k1', 'k2'], closedHosts: [] })
      await open.get('#assistant-tab-access').trigger('click')
      expect(open.find('[data-test=closed-app]').exists()).toBe(false)
    })

    it('shows the model name with a copy button on the Access tab (admin design §5.7)', async () => {
      const wrapper = await mountWith({ publishedVersion: 2 })
      await wrapper.get('#assistant-tab-access').trigger('click')
      await flushPromises()
      const section = wrapper.get('[data-test=model-name]')
      expect(section.get('h3').text()).toBe('Model name')
      expect(section.get('[data-test=copy-value]').text()).toBe('bygglov')
      expect(section.find('[data-test=copy]').exists()).toBe(true)
    })

    it('links a published assistant to each audience client\'s own UI, in a new tab that the link names', async () => {
      const wrapper = await mountWith({ publishedVersion: 2, audienceClientIds: ['k1', 'k3'] })

      const links = wrapper.findAll('[data-test=portal]')
      expect(links).toHaveLength(1) // k2 is not in the audience, k3 has no PortalUrl
      const link = links[0]!
      expect(link.element.tagName).toBe('A')
      expect(link.attributes('href')).toBe('https://chat.example.invalid')
      expect(link.attributes('target')).toBe('_blank')
      expect(link.attributes('rel')).toContain('noopener')
      // The accessible name says where it goes and that it opens a new tab; the icon is decorative.
      expect(link.get('[aria-hidden=true]').text()).toBe('open_in_new')
      expect(link.text().replace('open_in_new', '').replace(/\s+/g, ' ').trim()).toBe('Open in Open WebUI (pilot) (opens in a new tab)')
      expect(link.get('.sr-only').text()).toBe('(opens in a new tab)')
    })

    it('shows no link while the assistant has only a draft', async () => {
      const wrapper = await mountWith({ publishedVersion: null, audienceClientIds: ['k1'] })
      expect(wrapper.find('[data-test=portal]').exists()).toBe(false)
    })

    it('shows no link when the audience client has no PortalUrl', async () => {
      const wrapper = await mountWith({ publishedVersion: 2, audienceClientIds: ['k3'] })
      expect(wrapper.find('[data-test=portal]').exists()).toBe(false)
    })

    it('shows no link once the assistant is archived', async () => {
      const wrapper = await mountWith({ publishedVersion: 2, state: 'archived', audienceClientIds: ['k1'] })
      expect(wrapper.find('[data-test=portal]').exists()).toBe(false)
    })
  })

  it('with no draft, shows the published version\'s settings and saves them as the new draft', async () => {
    signedInAs('rag-editor')
    mocks()
    vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, publishedVersion: 3, draft: null })
    const draftCall = vi.spyOn(api.assistants, 'draft')
    const version = vi.spyOn(api.assistants, 'version').mockResolvedValue({
      number: 3, state: 'published', gatewayModel: 'fors/chat-eu', systemPrompt: 'Svara kort.', querySteps: {}, notFound: {}, collectionLinks: [{ collectionId: 'c1', tags: [] }],
      restoredFrom: null, createdAt: '2026-11-01T10:00:00Z', createdBy: 'anna', publishedAt: '2026-11-01T10:00:00Z', publishedBy: 'anna',
    })
    const save = vi.spyOn(api.assistants, 'saveDraft').mockResolvedValue({ ...draft, number: 4, gatewayModel: 'fors/chat-eu', systemPrompt: 'Svara kort.', collectionLinks: [{ collectionId: 'c1', tags: [] }], warnings: [], version: 'd1' })

    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()

    expect(version).toHaveBeenCalledWith('a1', 3)
    expect(draftCall).not.toHaveBeenCalled()
    expect(wrapper.get('[data-test=draft-lead]').text()).toBe('Saving starts a draft from version 3; version 3 stays live until you publish.')
    expect((wrapper.get('#assistant-model').element as HTMLSelectElement).value).toBe('fors/chat-eu')
    expect((wrapper.get('#assistant-prompt').element as HTMLTextAreaElement).value).toBe('Svara kort.')
    expect(wrapper.find('[data-test=link-c1]').exists()).toBe(true)

    await wrapper.get('#assistant-prompt').setValue('Svara kort och tydligt.') // the save bar shows once something has changed (B-77)
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(save).toHaveBeenCalledWith('a1', {
      gatewayModel: 'fors/chat-eu', systemPrompt: 'Svara kort och tydligt.', collectionLinks: [{ collectionId: 'c1', tags: [] }], querySteps: { answer: { generalKnowledge: 'off' } }, notFound: {}, skills: [], tools: [], version: null,
    })
  })

  it('offers every general knowledge level on a public assistant with a warning, and publishes after the confirmation in the Publish dialog (V36, #445, B-82)', async () => {
    signedInAs('rag-department-admin')
    mocks()
    vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, classification: 'public' })
    vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, warnings: [], querySteps: { answer: { generalKnowledge: 'supplement' } } })
    const publish = vi.spyOn(api.assistants, 'publish').mockResolvedValueOnce({ ...assistant, classification: 'public', publishedVersion: 1, draft: null, version: 'a4' })

    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()

    const radios = wrapper.findAll<HTMLInputElement>('[data-test=general-knowledge] input[type=radio]')
    expect(radios.map((r) => r.element.disabled)).toEqual([false, false, false, false])
    expect(wrapper.get('[data-test=general-knowledge-public-warning]').text()).toBe(ASSISTANT.generalKnowledgePublicWarning)
    await wrapper.get('#assistant-general-knowledge-off').setValue(true)
    expect(wrapper.find('[data-test=general-knowledge-public-warning]').exists()).toBe(false)
    await wrapper.get('#assistant-general-knowledge-fallback').setValue(true)
    expect(wrapper.find('[data-test=general-knowledge-public-warning]').exists()).toBe(true)

    // Unsaved changes are saved or discarded before publishing: the dialog shows the saved draft (B-77).
    expect(wrapper.get('[data-test=publish]').attributes('aria-disabled')).toBe('true')
    expect(wrapper.get('[data-test=publish-unsaved]').text()).toBe(UNSAVED.publishFirst)
    expect(wrapper.get('[data-test=publish]').attributes('aria-describedby')).toBe('publish-unsaved')
    await wrapper.get('#assistant-general-knowledge-supplement').setValue(true)
    expect(wrapper.find('[data-test=publish-unsaved]').exists()).toBe(false)

    // V36's confirmation is a checkbox in the Publish dialog (B-82), not a dialog of its own (the draft has no refusal).
    await publishThroughDialog(wrapper, true)
    expect(publish).toHaveBeenCalledTimes(1)
    expect(publish).toHaveBeenCalledWith('a1', { version: 'a3', draftVersion: 'd7', confirmBaseChanged: false, confirmGeneralKnowledge: true })
    expect(wrapper.get('[data-test=published]').text()).toBe('Published: version 1')
    wrapper.unmount()
  })

  it('does not publish a public assistant with general knowledge until the dialog\'s confirmation is ticked (V36, B-82)', async () => {
    signedInAs('rag-department-admin')
    mocks()
    vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, classification: 'public' })
    vi.mocked(api.assistants.draft).mockResolvedValue({ ...draft, warnings: [], querySteps: { answer: { generalKnowledge: 'supplement' } } })
    const publish = vi.spyOn(api.assistants, 'publish')

    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    await publishThroughDialog(wrapper) // without ticking the confirmation
    expect(document.body.querySelector('[data-test=publish-confirm]')!.getAttribute('aria-disabled')).toBe('true')
    expect(publish).not.toHaveBeenCalled()
    expect(wrapper.find('[data-test=published]').exists()).toBe(false)
    wrapper.unmount()
  })

  it('greys out a model the platform\'s key may not use at the assistant\'s ceiling, and asks at its level (#447)', async () => {
    signedInAs('rag-department-admin')
    mocks()
    const models = vi.spyOn(api.gateway, 'models').mockResolvedValue([
      { name: 'fors/chat-eu', kind: 'model', modelKind: 'chat', residencies: ['Eu'], available: true },
      { name: 'claude-opus-5-5', kind: 'model', modelKind: 'chat', residencies: ['Eu'], available: false },
      { name: 'bge-m3', kind: 'model', modelKind: 'embedding', residencies: ['OnPrem'], available: true },
    ])
    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()

    expect(models).toHaveBeenCalledWith('internal', undefined) // no gateway key: the platform key's availability (B-43)
    const options = [...wrapper.get<HTMLSelectElement>('#assistant-model').element.options].map((o) => ({ value: o.value, label: o.text, disabled: o.disabled }))
    expect(options).toContainEqual({ value: 'fors/chat-eu', label: 'fors/chat-eu', disabled: false })
    expect(options).toContainEqual({ value: 'claude-opus-5-5', label: `claude-opus-5-5 — ${MODEL_AVAILABILITY.notAvailable}`, disabled: true })
    expect(options.some((o) => o.value === 'bge-m3')).toBe(false)
    expect(wrapper.text()).not.toContain(MODEL_AVAILABILITY.unknown)
  })

  it('keeps every model choosable with a hint when the gateway could not be asked (#447)', async () => {
    signedInAs('rag-department-admin')
    mocks()
    vi.spyOn(api.gateway, 'models').mockResolvedValue([
      { name: 'fors/chat-eu', kind: 'model', modelKind: 'chat', residencies: ['Eu'], available: null },
      { name: 'claude-opus-5-5', kind: 'model', modelKind: 'chat', residencies: ['Eu'], available: null },
    ])
    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()
    const disabled = [...wrapper.get<HTMLSelectElement>('#assistant-model').element.options].filter((o) => o.value).map((o) => o.disabled)
    expect(disabled).toEqual([false, false])
    expect(wrapper.text()).toContain(MODEL_AVAILABILITY.unknown)
  })

  it('tests the draft, publishes it, and sets the audience', async () => {
    signedInAs('rag-department-admin')
    mocks()
    const test = vi.spyOn(api.assistants, 'test').mockResolvedValue({
      target: 'Draft', versionNumber: 1, durationMs: 812.4, generalKnowledge: 'off', condense: { used: false, outcome: null },
      retrieval: { collections: [], coverage: null, degraded: null, candidates: [{ rank: 1, documentId: 'x', title: 'Altan', urlOrFileName: null, headingPath: 'Bygglov › Altan', text: 'Du behöver bygglov…', cited: true }] },
      answer: { raw: 'Ja [1].', delivered: 'Ja [1].', outcome: 'answered', language: 'sv', citations: [] },
      gateway: { model: 'fors/chat-eu', residency: 'Eu', latencyMs: 700, inputTokens: 300, outputTokens: 5, costUsd: 0.0001, costEstimated: false },
    })
    const publish = vi.spyOn(api.assistants, 'publish').mockResolvedValue({ ...assistant, publishedVersion: 1, draft: null, version: 'a4' })
    const audiences = vi.spyOn(api.assistants, 'audiences').mockResolvedValue({ ...assistant, publishedVersion: 1, draft: null, audienceClientIds: ['k1'], version: 'a5' })

    vi.mocked(api.assistants.draft).mockResolvedValue({ ...draft, warnings: [] }) // a refusal would block the dialog's Publish
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()

    await wrapper.get('#assistant-question').setValue('Behöver jag bygglov för en altan?')
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(test).toHaveBeenCalledWith('a1', { question: 'Behöver jag bygglov för en altan?' })
    expect(wrapper.get('[data-test=answer]').text()).toContain('Ja [1].')
    expect(wrapper.text()).toContain('fors/chat-eu · EU · 812 ms')
    expect(wrapper.text()).toContain('Cited')

    await publishThroughDialog(wrapper)
    expect(publish).toHaveBeenCalledWith('a1', { version: 'a3', draftVersion: 'd7', confirmBaseChanged: false, confirmGeneralKnowledge: false })
    expect(wrapper.get('[data-test=published]').text()).toBe('Published: version 1')

    await button(wrapper, 'Access').trigger('click')
    // "Who can use it" in plain words (admin design §5.5.4), from the saved audience.
    expect(wrapper.get('[data-test=who-can-use]').text()).toContain('Nobody yet')
    await wrapper.get('input[type=checkbox]').setValue(true)
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(audiences).toHaveBeenCalledWith('a1', { clientIds: ['k1'], version: 'a4' })
    expect(wrapper.find('[data-test=save-bar]').exists()).toBe(false) // saved: nothing left to save
    expect(wrapper.get('[data-test=who-can-use]').text()).toContain('Open WebUI (pilot): everyone who can sign in to it.')
    // Adding an app is a platform admin's job: a department admin gets no link.
    expect(wrapper.find('[data-test=connect-app]').exists()).toBe(false)
  })

  it('links a platform admin from Who can use it to Add app, with this assistant ticked (admin design §5.9.1)', async () => {
    signedInAs('rag-platform-admin')
    mocks()
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    await button(wrapper, 'Access').trigger('click')
    const link = wrapper.get('[data-test=connect-app]')
    expect(link.text()).toBe('Connect a new app')
    expect(wrapper.findAllComponents(RouterLinkStub).find((l) => l.find('[data-test=connect-app]').exists() || l.attributes('data-test') === 'connect-app')!.props('to'))
      .toEqual({ name: 'platform-clients', query: { connect: 'a1' } })
  })

  it('opens the tab named in ?tab= and keeps the tab in the address when it changes', async () => {
    signedInAs('rag-editor')
    mocks()
    route.query = { tab: 'versions' }
    const versions = vi.spyOn(api.assistants, 'versions').mockResolvedValue([])
    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()

    expect(wrapper.find('#assistant-panel-versions').exists()).toBe(true)
    expect(versions).toHaveBeenCalledTimes(1)

    await button(wrapper, 'Quality').trigger('click')
    expect(replace).toHaveBeenLastCalledWith({ query: { tab: 'quality' } })
    await button(wrapper, 'Build').trigger('click')
    expect(replace).toHaveBeenLastCalledWith({ query: {} }) // the first tab leaves no ?tab=
  })

  it('restores an earlier version after one confirmation, keeping the draft', async () => {
    signedInAs('rag-editor')
    mocks()
    vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, publishedVersion: 3 })
    const versions = vi.spyOn(api.assistants, 'versions').mockResolvedValue([
      { number: 4, state: 'draft', createdAt: '2026-11-01T12:00:00Z', createdBy: 'anna', createdByName: null, publishedAt: null, publishedBy: null, publishedByName: null, restoredFrom: null },
      { number: 3, state: 'published', createdAt: '2026-11-01T11:00:00Z', createdBy: 'anna', createdByName: 'Anna Andersson', publishedAt: '2026-11-01T11:00:00Z', publishedBy: 'anna', publishedByName: 'Anna Andersson', restoredFrom: 1 },
      { number: 2, state: 'superseded', createdAt: '2026-10-30T09:00:00Z', createdBy: 'bo', createdByName: null, publishedAt: '2026-10-30T09:00:00Z', publishedBy: 'bo', publishedByName: null, restoredFrom: null },
    ])
    const restore = vi.spyOn(api.assistants, 'restore').mockResolvedValue({ ...assistant, publishedVersion: 5, version: 'a9' })
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()

    await button(wrapper, 'Versions').trigger('click')
    await flushPromises()
    const table = wrapper.get('[data-test=versions]').text()
    expect(table).toContain('restored from version 1')
    expect(table).toContain('Earlier')
    // Who published, in words when the audit log has a name, else the actor.
    expect(table).toContain('Anna Andersson')
    expect(table).toContain('bo')
    expect(wrapper.find('[data-test=version-menu-3]').exists()).toBe(false) // the live version
    expect(wrapper.find('[data-test=version-menu-4]').exists()).toBe(false) // the draft is published, not restored

    await wrapper.get('[data-test=version-menu-2] [data-test=menu-button]').trigger('click')
    await openMenu().get('[data-test=menu-restore]').trigger('click')
    await flushPromises()
    expect(document.body.textContent).toContain('Version 2 is published again as a new version. Your draft is kept.')
    const confirm = [...document.body.querySelectorAll('button')].filter((b) => b.textContent?.trim() === 'Restore').at(-1)!
    confirm.click()
    await flushPromises()
    expect(restore).toHaveBeenCalledWith('a1', 2, 'a3', false)
    expect(versions).toHaveBeenCalledTimes(2)
    expect(wrapper.get('[data-test=published]').text()).toBe('Published: version 5')
    wrapper.unmount()
  })

  it('compares an earlier version with the draft (B-56)', async () => {
    signedInAs('rag-viewer')
    mocks()
    vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, publishedVersion: 3 })
    vi.spyOn(api.assistants, 'versions').mockResolvedValue([
      { number: 4, state: 'draft', createdAt: '2026-11-01T12:00:00Z', createdBy: 'anna', createdByName: null, publishedAt: null, publishedBy: null, publishedByName: null, restoredFrom: null },
      { number: 3, state: 'published', createdAt: '2026-11-01T11:00:00Z', createdBy: 'anna', createdByName: null, publishedAt: '2026-11-01T11:00:00Z', publishedBy: 'anna', publishedByName: null, restoredFrom: null },
    ])
    const diff = vi.spyOn(api.assistants, 'diff').mockResolvedValue(versionDiff)
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    await button(wrapper, 'Versions').trigger('click')
    await flushPromises()

    expect(wrapper.find('[data-test=compare-4]').exists()).toBe(false) // the draft is what the others are compared with
    await wrapper.get('[data-test=compare-3]').trigger('click')
    await flushPromises()
    expect(diff).toHaveBeenCalledWith('a1', 3, 'draft')
    expect(document.body.textContent).toContain(ASSISTANT.compareTitle(3, ASSISTANT.compareDraft))
    expect(document.body.querySelector('[data-test=version-diff] del')!.textContent).toContain('Svara kort.')
    wrapper.unmount()
  })

  it('shows the diff of a draft based on an older version and publishes it only when confirmed (draft_base_changed, B-56)', async () => {
    signedInAs('rag-editor')
    mocks()
    vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, publishedVersion: 3 })
    const publish = vi.spyOn(api.assistants, 'publish')
      .mockRejectedValueOnce(new ApiError(409, 'POST', { status: 409, code: 'draft_base_changed', diff: versionDiff }))
      .mockResolvedValueOnce({ ...assistant, publishedVersion: 5, draft: null, version: 'a9' })
    vi.mocked(api.assistants.draft).mockResolvedValue({ ...draft, warnings: [] })
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()

    await publishThroughDialog(wrapper)
    expect(publish).toHaveBeenCalledTimes(1)
    expect(document.body.textContent).toContain(ASSISTANT.baseChangedLead)
    expect(document.body.querySelector('[data-test=version-diff] ins')!.textContent).toContain('Svara kort och vänligt.')
    const confirm = [...document.body.querySelectorAll('button')].find((b) => b.textContent?.trim() === ASSISTANT.publishAnyway)!
    confirm.click()
    await flushPromises()
    expect(publish).toHaveBeenLastCalledWith('a1', { version: 'a3', draftVersion: 'd7', confirmBaseChanged: true, confirmGeneralKnowledge: false })
    expect(wrapper.get('[data-test=published]').text()).toBe('Published: version 5')
    wrapper.unmount()
  })

  it('deletes the assistant for Manage after its name is typed, naming its apps and recent questions; an editor has no Delete', async () => {
    signedInAs('rag-department-admin')
    mocks()
    vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, publishedVersion: 2, audienceClientIds: ['k1'], version: 'a3' })
    vi.spyOn(api.assistants, 'list').mockResolvedValue({ items: [{ id: 'a1', questions7d: 42 } as never], total: 1, page: 1, pageSize: 50 } as never)
    const remove = vi.spyOn(api.assistants, 'remove').mockResolvedValue(undefined)
    push.mockClear()
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()

    await wrapper.get('[data-test=menu-button]').trigger('click')
    await openMenu().get('[data-test=menu-delete]').trigger('click')
    await flushPromises()
    expect(document.body.querySelector('[data-test=delete-apps]')!.textContent).toContain('Open WebUI (pilot)')
    expect(document.body.querySelector('[data-test=delete-questions]')!.textContent).toBe('Questions in the last 7 days: 42.')
    expect(document.body.textContent).toContain('Its name is free for a new assistant at once')
    const confirm = document.body.querySelector<HTMLButtonElement>('[data-test=confirm]')!
    expect(confirm.getAttribute('aria-disabled')).toBe('true')
    const name = document.body.querySelector<HTMLInputElement>('[data-test=confirm-name] input, input[data-test=confirm-name]')!
    name.value = 'Bygglovsassistenten'
    name.dispatchEvent(new Event('input'))
    await flushPromises()
    confirm.click()
    await flushPromises()
    expect(remove).toHaveBeenCalledWith('a1', 'a3')
    expect(push).toHaveBeenCalledWith({ name: 'assistants' })
    wrapper.unmount()

    signedInAs('rag-editor')
    mocks()
    const editor = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()
    await editor.get('[data-test=menu-button]').trigger('click')
    expect(openMenu().find('[data-test=menu-delete]').exists()).toBe(false)
  })

  it('archives and brings back the assistant, and sets retention within the level\'s maximum', async () => {
    signedInAs('rag-department-admin')
    mocks()
    const archive = vi.spyOn(api.assistants, 'archive').mockResolvedValue({ ...assistant, state: 'archived', version: 'a4' })
    const unarchive = vi.spyOn(api.assistants, 'unarchive').mockResolvedValue({ ...assistant, state: 'active', version: 'a5' })
    vi.spyOn(api.dataProtection, 'get').mockResolvedValue({
      classification: 'internal', allowedHistoryModes: ['none'], defaultHistoryMode: 'none', retentionDefaultDays: 90, retentionMaxDays: 180, version: '1',
    })
    const retention = vi.spyOn(api.assistants, 'retention').mockResolvedValue({ ...assistant, retentionDays: 30, version: 'a6' })
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()

    await wrapper.get('[data-test=menu-button]').trigger('click')
    await openMenu().get('[data-test=menu-archive]').trigger('click')
    await flushPromises()
    expect(document.body.textContent).toContain('The assistant disappears from all clients.')
    ;[...document.body.querySelectorAll('button')].filter((b) => b.textContent?.trim() === 'Archive').at(-1)!.click()
    await flushPromises()
    expect(archive).toHaveBeenCalledWith('a1', 'a3')
    expect(wrapper.get('[data-test=archived]').text()).toBe('Archived')
    await wrapper.get('[data-test=menu-button]').trigger('click')
    await openMenu().get('[data-test=menu-unarchive]').trigger('click')
    await flushPromises()
    expect(unarchive).toHaveBeenCalledWith('a1', 'a4')
    expect(wrapper.find('[data-test=archived]').exists()).toBe(false)

    await button(wrapper, 'Access').trigger('click')
    await flushPromises()
    expect(wrapper.text()).toContain('At most 180 days for the information class.')
    expect(wrapper.text()).toContain('Questions and answers are not saved')
    await wrapper.get('#assistant-retention').setValue('365')
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(wrapper.text()).toContain('Enter a whole number from 1 to 180.')
    expect(retention).not.toHaveBeenCalled()
    await wrapper.get('#assistant-retention').setValue('30')
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(retention).toHaveBeenCalledWith('a1', { historyMode: 'none', retentionDays: 30, version: 'a5' })
    wrapper.unmount()
  })

  it('sets general knowledge on the draft, keeps the other query steps, and shows the badge (P1b item 40)', async () => {
    signedInAs('rag-editor')
    mocks()
    vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, publishedVersion: 2, generalKnowledge: 'fallback' })
    vi.spyOn(api.assistants, 'draft').mockResolvedValue({
      ...draft, querySteps: { retrieval: { topK: 8 }, answer: { language: 'sv' } }, notFound: { sv: 'Inget svar.', links: [] },
    })
    const save = vi.spyOn(api.assistants, 'saveDraft').mockResolvedValue({ ...draft, querySteps: { answer: { generalKnowledge: 'fallback' } }, warnings: [], version: 'd8' })

    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()

    expect(wrapper.get('[data-test=general-knowledge-badge]').text()).toBe('General knowledge')
    const group = wrapper.get('[data-test=general-knowledge]')
    expect(group.get('legend').text()).toBe('General knowledge')
    expect(group.findAll('input[type=radio]').map((r) => (r.element as HTMLInputElement).value)).toEqual(['off', 'supplement', 'fallback', 'open'])
    expect((wrapper.get('#assistant-general-knowledge-off').element as HTMLInputElement).checked).toBe(true) // unset reads as off
    expect(group.text()).toContain('Fallback')

    await wrapper.get('#assistant-general-knowledge-fallback').setValue(true)
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(save).toHaveBeenCalledWith('a1', expect.objectContaining({
      querySteps: { retrieval: { topK: 8 }, answer: { language: 'sv', generalKnowledge: 'fallback' } }, notFound: { sv: 'Inget svar.', links: [] },
    }))
    expect((wrapper.get('#assistant-general-knowledge-fallback').element as HTMLInputElement).checked).toBe(true)
  })

  it('shows a general-knowledge answer of the test panel with its outcome', async () => {
    signedInAs('rag-editor')
    mocks()
    const caveat = '*Jag hittar inget om detta i kommunens källor. Svaret bygger på allmän kunskap och gäller kanske inte i kommunen.*'
    vi.spyOn(api.assistants, 'test').mockResolvedValue({
      target: 'Draft', versionNumber: 1, durationMs: 500, generalKnowledge: 'fallback', condense: { used: false, outcome: null },
      retrieval: { collections: [], coverage: null, degraded: null, candidates: [] },
      answer: { raw: 'Ungefär 384 400 km.', delivered: `${caveat}\n\nUngefär 384 400 km.`, outcome: 'answered-general', language: 'sv', citations: [] },
      gateway: { model: 'fors/chat-eu', residency: 'Eu', latencyMs: 400, inputTokens: 100, outputTokens: 8, costUsd: 0.0001, costEstimated: false },
    })

    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()
    await wrapper.get('#assistant-question').setValue('Hur långt är det till månen?')
    await wrapper.get('form').trigger('submit')
    await flushPromises()

    const answer = wrapper.get('[data-test=answer]').text()
    expect(answer).toContain('Answered from general knowledge')
    expect(answer).toContain('Jag hittar inget om detta i kommunens källor.')
  })

  it('tests at a stricter general knowledge level, offering only levels up to the draft\'s, and shows the level it ran at (#726)', async () => {
    signedInAs('rag-editor')
    mocks()
    vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, querySteps: { answer: { generalKnowledge: 'fallback' } } })
    const test = vi.spyOn(api.assistants, 'test').mockResolvedValue({
      target: 'Draft', versionNumber: 1, durationMs: 500, generalKnowledge: 'fallback', condense: { used: false, outcome: null },
      retrieval: { collections: [], coverage: null, degraded: null, candidates: [] },
      answer: { raw: 'Ungefär 384 400 km.', delivered: 'Ungefär 384 400 km.', outcome: 'answered-general', language: 'sv', citations: [] },
      gateway: { model: 'fors/chat-eu', residency: 'Eu', latencyMs: 400, inputTokens: 100, outputTokens: 8, costUsd: 0.0001, costEstimated: false },
    })

    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()
    const options = wrapper.findAll('#assistant-test-general-knowledge option')
    expect(options.map((o) => o.attributes('value'))).toEqual(['', 'off', 'supplement', 'fallback']) // never looser than the draft's own
    expect(options[0]!.text()).toBe('The assistant’s level (Fallback)')
    expect(options[1]!.text()).toBe(ASSISTANT.generalKnowledgeLevels.off!.label)

    // The default sends no level: the draft's own runs.
    await wrapper.get('#assistant-question').setValue('Hur långt är det till månen?')
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(test).toHaveBeenLastCalledWith('a1', { question: 'Hur långt är det till månen?' })
    expect(wrapper.get('[data-test=test-general-knowledge]').text()).toBe('General knowledge: Fallback')

    test.mockResolvedValue({
      target: 'Draft', versionNumber: 1, durationMs: 300, generalKnowledge: 'supplement', condense: { used: false, outcome: null },
      retrieval: { collections: [], coverage: null, degraded: null, candidates: [] },
      answer: { raw: null, delivered: 'Inget svar i källorna.', outcome: 'not-found', language: 'sv', citations: [] },
      gateway: { model: 'fors/chat-eu', residency: 'Eu', latencyMs: null, inputTokens: null, outputTokens: null, costUsd: 0, costEstimated: false },
    })
    await wrapper.get('#assistant-test-general-knowledge').setValue('supplement')
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(test).toHaveBeenLastCalledWith('a1', { question: 'Hur långt är det till månen?', generalKnowledge: 'supplement' })
    expect(wrapper.get('[data-test=answer]').text()).toContain('Found nothing')
    expect(wrapper.get('[data-test=test-general-knowledge]').text()).toBe('General knowledge: Supplement')
  })

  it('offers only Off besides the assistant\'s own level when the draft keeps to the knowledge bases (#726)', async () => {
    signedInAs('rag-editor')
    mocks()
    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()
    const options = wrapper.findAll('#assistant-test-general-knowledge option')
    expect(options.map((o) => o.attributes('value'))).toEqual(['', 'off'])
    expect(options[0]!.text()).toBe('The assistant’s level (Off)')
  })

  describe('answer length (Decisions "Answer length from the model", admin design §5.5.4)', () => {
    function withLimits() {
      vi.spyOn(api.gateway, 'models').mockResolvedValue([
        { name: 'fors/chat-eu', kind: 'model', modelKind: 'chat', residencies: ['Eu'], contextWindow: 128_000, maxOutputTokens: 16_384 },
        { name: 'fors/chat', kind: 'route', modelKind: 'chat', residencies: ['OnPrem', 'Eu'] },
      ])
    }

    it('uses the model\'s limits by default, shows them, and stores no value while checked', async () => {
      signedInAs('rag-editor')
      mocks()
      withLimits()
      vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, gatewayModel: 'fors/chat-eu' })
      const save = vi.spyOn(api.assistants, 'saveDraft').mockResolvedValue({ ...draft, warnings: [], version: 'd8' })
      const wrapper = mount(AssistantView, { props: { id: 'a1' } })
      await flushPromises()

      expect((wrapper.get('[data-test=use-model-output] input').element as HTMLInputElement).checked).toBe(true)
      expect((wrapper.get('[data-test=use-model-context] input').element as HTMLInputElement).checked).toBe(true)
      expect(wrapper.find('#assistant-max-tokens').exists()).toBe(false)
      expect(wrapper.get('[data-test=model-output-limit]').text()).toBe(ASSISTANT.modelLimit(formatNumber(16_384)))
      expect(wrapper.get('[data-test=model-context-limit]').text()).toBe(ASSISTANT.modelLimit(formatNumber(128_000)))

      await wrapper.get('#assistant-prompt').setValue('Svara kort och tydligt.') // the save bar shows once something has changed (B-77)
      await wrapper.get('[data-test=save-bar-save]').trigger('click')
      await flushPromises()
      const steps = save.mock.calls[0]![1].querySteps as { answer: Record<string, unknown> }
      expect(steps.answer).not.toHaveProperty('maxOutputTokens')
      expect(steps.answer).not.toHaveProperty('contextTokens')
    })

    it('unchecked, takes a number up to the model\'s limit', async () => {
      signedInAs('rag-editor')
      mocks()
      withLimits()
      vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, gatewayModel: 'fors/chat-eu' })
      const save = vi.spyOn(api.assistants, 'saveDraft').mockResolvedValue({ ...draft, warnings: [], version: 'd8' })
      const wrapper = mount(AssistantView, { props: { id: 'a1' } })
      await flushPromises()

      await wrapper.get('[data-test=use-model-output] input').setValue(false)
      await wrapper.get('#assistant-max-tokens').setValue('20000')
      await wrapper.get('[data-test=save-bar-save]').trigger('click')
      await flushPromises()
      expect(save).not.toHaveBeenCalled()
      expect(wrapper.text()).toContain(ASSISTANT.rangeInvalid(64, 16_384))

      await wrapper.get('#assistant-max-tokens').setValue('8000')
      await wrapper.get('[data-test=use-model-context] input').setValue(false)
      await wrapper.get('#assistant-context-tokens').setValue('32768')
      await wrapper.get('[data-test=save-bar-save]').trigger('click')
      await flushPromises()
      expect((save.mock.calls[0]![1].querySteps as { answer: Record<string, unknown> }).answer).toMatchObject({ maxOutputTokens: 8000, contextTokens: 32768 })
    })

    it('shows the platform ceiling when it is lower than the model\'s limit, and bounds the override by it', async () => {
      signedInAs('rag-editor')
      mocks()
      withLimits()
      vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, maxAnswerTokens: 4000 })
      vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, gatewayModel: 'fors/chat-eu' })
      const save = vi.spyOn(api.assistants, 'saveDraft').mockResolvedValue({ ...draft, warnings: [], version: 'd8' })
      const wrapper = mount(AssistantView, { props: { id: 'a1' } })
      await flushPromises()

      expect(wrapper.get('[data-test=answer-ceiling]').text()).toBe(ASSISTANT.answerCeiling(formatNumber(4000)))
      await wrapper.get('[data-test=use-model-output] input').setValue(false)
      await wrapper.get('#assistant-max-tokens').setValue('5000')
      await wrapper.get('[data-test=save-bar-save]').trigger('click')
      await flushPromises()
      expect(save).not.toHaveBeenCalled()
      expect(wrapper.text()).toContain(ASSISTANT.rangeInvalid(64, 4000))
    })

    it('does not show a platform ceiling above the model\'s limit', async () => {
      signedInAs('rag-editor')
      mocks()
      withLimits()
      vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, maxAnswerTokens: 100_000 })
      vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, gatewayModel: 'fors/chat-eu' })
      const wrapper = mount(AssistantView, { props: { id: 'a1' } })
      await flushPromises()
      expect(wrapper.find('[data-test=answer-ceiling]').exists()).toBe(false)
    })

    it('opens a stored override unchecked, drops it when checked again, and says when the model\'s limit is unknown', async () => {
      signedInAs('rag-editor')
      mocks()
      vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, gatewayModel: 'fors/chat-eu', querySteps: { answer: { maxOutputTokens: 800 } } })
      const save = vi.spyOn(api.assistants, 'saveDraft').mockResolvedValue({ ...draft, warnings: [], version: 'd8' })
      const wrapper = mount(AssistantView, { props: { id: 'a1' } })
      await flushPromises()

      expect((wrapper.get('[data-test=use-model-output] input').element as HTMLInputElement).checked).toBe(false)
      expect((wrapper.get('#assistant-max-tokens').element as HTMLInputElement).value).toBe('800')
      expect(wrapper.get('[data-test=model-output-limit]').text()).toBe(ASSISTANT.modelLimitUnknown)

      await wrapper.get('[data-test=use-model-output] input').setValue(true)
      await wrapper.get('[data-test=save-bar-save]').trigger('click')
      await flushPromises()
      expect((save.mock.calls[0]![1].querySteps as { answer: Record<string, unknown> }).answer).not.toHaveProperty('maxOutputTokens')
    })

    it('the test panel says when the answer stopped at the length limit, and what limit was sent', async () => {
      signedInAs('rag-editor')
      mocks()
      vi.spyOn(api.assistants, 'test').mockResolvedValue({
        target: 'Draft', versionNumber: 1, durationMs: 500, generalKnowledge: 'off', condense: { used: false, outcome: null },
        retrieval: { collections: [], coverage: null, degraded: null, candidates: [] },
        answer: { raw: 'Ett långt svar', delivered: 'Ett långt svar', outcome: 'answered', language: 'sv', citations: [] },
        gateway: { model: 'fors/chat-eu', residency: 'Eu', latencyMs: 400, inputTokens: 100, outputTokens: 2000, maxTokens: 2000, maxTokensSource: 'model', finishReason: 'length', costUsd: 0.0012, costEstimated: true },
      })
      const wrapper = mount(AssistantView, { props: { id: 'a1' } })
      await flushPromises()
      await wrapper.get('#assistant-question').setValue('Berätta allt om bygglov.')
      await wrapper.get('form').trigger('submit')
      await flushPromises()

      expect(wrapper.get('[data-test=length-stopped]').text()).toBe(ASSISTANT.lengthStopped)
      expect(wrapper.get('[data-test=max-tokens-sent]').text()).toBe(ASSISTANT.maxTokensSent(formatNumber(2000), ASSISTANT.maxTokensSources.model!))
      // B-39 (admin §4.9): the turn's cost over all its calls, "estimated" when any part is.
      expect(wrapper.get('[data-test=test-cost]').text()).toBe('Cost: 0,0012 USD (estimated)')
    })

    it('the test panel shows chat\'s reason when the assistant\'s key is unusable or its budget spent (B-44)', async () => {
      signedInAs('rag-editor')
      mocks()
      for (const [code, reason] of [
        ['test_assistant_unavailable', 'The assistant is unavailable: its gateway key is disabled.'],
        ['test_budget_exceeded', 'The department\'s budget (USD 1000 per month) is used up. Ask the department\'s administrator to raise it.'],
      ] as const) {
        vi.spyOn(api.assistants, 'test').mockRejectedValueOnce(new ApiError(503, 'POST', { status: 503, code, params: { reason } }))
        const wrapper = mount(AssistantView, { props: { id: 'a1' } })
        await flushPromises()
        await wrapper.get('#assistant-question').setValue('Hej?')
        await wrapper.get('form').trigger('submit')
        await flushPromises()
        expect(wrapper.text()).toContain(reason)
        wrapper.unmount()
      }
    })

    it('the test panel shows no length notice for a complete answer, and the provider\'s default when no limit was sent', async () => {
      signedInAs('rag-editor')
      mocks()
      vi.spyOn(api.assistants, 'test').mockResolvedValue({
        target: 'Draft', versionNumber: 1, durationMs: 500, generalKnowledge: 'off', condense: { used: false, outcome: null },
        retrieval: { collections: [], coverage: null, degraded: null, candidates: [] },
        answer: { raw: 'Kort.', delivered: 'Kort.', outcome: 'answered', language: 'sv', citations: [] },
        gateway: { model: 'fors/chat-eu', residency: 'Eu', latencyMs: 400, inputTokens: 100, outputTokens: 2, maxTokens: null, maxTokensSource: 'provider', finishReason: 'stop', costUsd: 0.00002, costEstimated: false },
      })
      const wrapper = mount(AssistantView, { props: { id: 'a1' } })
      await flushPromises()
      await wrapper.get('#assistant-question').setValue('Hej?')
      await wrapper.get('form').trigger('submit')
      await flushPromises()

      expect(wrapper.find('[data-test=length-stopped]').exists()).toBe(false)
      expect(wrapper.get('[data-test=max-tokens-sent]').text()).toBe(ASSISTANT.maxTokensSent(null, ASSISTANT.maxTokensSources.provider!))
      expect(wrapper.get('[data-test=test-cost]').text()).toBe('Cost: < 0,0001 USD') // #625 review: a cheap turn must not look free
    })
  })
})

describe('the assistant page\'s five tabs and the test beside the draft (admin design §5.5.4, B-78)', () => {
  const testResult = {
    target: 'Draft', versionNumber: 1, durationMs: 812.4, generalKnowledge: 'off', condense: { used: false, outcome: null },
    retrieval: { collections: [], coverage: null, degraded: null, candidates: [{ rank: 1, documentId: 'x', title: 'Altan', urlOrFileName: null, headingPath: 'Bygglov › Altan', text: 'Du behöver bygglov…', cited: true }] },
    answer: { raw: 'Ja [1].', delivered: 'Ja [1].', outcome: 'answered', language: 'sv', citations: [] },
    gateway: { model: 'fors/chat-eu', residency: 'Eu', latencyMs: 700, inputTokens: 300, outputTokens: 5, costUsd: 0.0001, costEstimated: false },
  } as never

  /** Which media queries match: `wide` is 1,280 px and up, `phone` below 768 px. Returns a resize to another size. */
  function screen(size: 'wide' | 'narrow' | 'phone'): (to: 'wide' | 'narrow' | 'phone') => void {
    const listeners: { query: string; fn: (e: { matches: boolean }) => void }[] = []
    const matches = (query: string, at: string) => (query.includes('min-width: 1280px') ? at === 'wide' : query.includes('max-width: 767px') ? at === 'phone' : false)
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: matches(query, size), media: query,
      addEventListener: (_: string, fn: (e: { matches: boolean }) => void) => listeners.push({ query, fn }), removeEventListener: () => undefined,
    }))
    return (to) => listeners.forEach((l) => l.fn({ matches: matches(l.query, to) }))
  }

  it('opens the tab an old ?tab= value moved to, so bookmarks keep working, and Build for an unknown one', async () => {
    signedInAs('rag-department-admin')
    mocks()
    vi.spyOn(api.feedback, 'summary').mockResolvedValue({ totals: { answers: 0, notFound: 0, thumbsUp: 0, thumbsDown: 0 }, imports: [], lastUsedOn: null })
    vi.spyOn(api.costs, 'assistant').mockResolvedValue({ rows: [], outcomes: [] } as never)
    for (const [old, now] of [['draft', 'build'], ['test', 'build'], ['test-questions', 'quality'], ['statistics', 'usage'], ['audience', 'access'], ['storage', 'access'], ['nonsense', 'build']]) {
      route.query = { tab: old! }
      const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
      await flushPromises()
      expect(wrapper.find(`#assistant-panel-${now}`).exists(), old).toBe(true)
      wrapper.unmount()
    }
  })

  it('has Build, Quality, Versions, Access and Usage, each in ?tab=', async () => {
    signedInAs('rag-department-admin')
    mocks()
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    expect(wrapper.findAll('[role=tab]').map((t) => t.text())).toEqual(['Build', 'Quality', 'Versions', 'Access', 'Usage'])
    expect(wrapper.find('#assistant-panel-build').exists()).toBe(true)
    for (const [label, value] of [['Quality', 'quality'], ['Versions', 'versions'], ['Access', 'access'], ['Usage', 'usage']] as const) {
      vi.spyOn(api.feedback, 'summary').mockResolvedValue({ totals: { answers: 0, notFound: 0, thumbsUp: 0, thumbsDown: 0 }, imports: [], lastUsedOn: null })
      vi.spyOn(api.costs, 'assistant').mockResolvedValue({ rows: [], outcomes: [] } as never)
      vi.spyOn(api.assistants, 'versions').mockResolvedValue([])
      await wrapper.get(`#assistant-tab-${value}`).trigger('click')
      await flushPromises()
      expect(replace).toHaveBeenLastCalledWith({ query: { tab: value } })
      expect(wrapper.get(`#assistant-panel-${value}`).attributes('aria-labelledby')).toBe(`assistant-tab-${value}`)
      expect(wrapper.get(`#assistant-tab-${value}`).text()).toBe(label)
    }
    wrapper.unmount()
    vi.unstubAllGlobals()
  })

  it('puts the test panel beside the draft from 1,280 px, folds it under the form below, and keeps the answer when the window narrows', async () => {
    signedInAs('rag-editor')
    mocks()
    vi.spyOn(api.assistants, 'test').mockResolvedValue(testResult)
    const resize = screen('wide')
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    const beside = wrapper.get('[data-test=test-beside]')
    expect(beside.classes()).toContain('sticky')
    expect(wrapper.find('[data-test=try-draft]').exists()).toBe(false)
    await beside.get('#assistant-question').setValue('Behöver jag bygglov för en altan?')
    await beside.get('form').trigger('submit')
    await flushPromises()
    expect(beside.get('[data-test=answer]').text()).toContain('Ja [1].')
    // Announced politely in a log (§5.12's accessibility table).
    expect(beside.get('[data-test=test-log]').attributes('role')).toBe('log')
    expect(beside.get('[data-test=test-log]').text()).toBe(ASSISTANT.answerReady('Answered'))

    resize('narrow')
    await flushPromises()
    expect(wrapper.find('[data-test=test-beside]').exists()).toBe(false)
    const folded = wrapper.get('[data-test=try-draft]')
    expect(folded.element.tagName).toBe('DETAILS')
    expect(folded.get('summary').text()).toBe(ASSISTANT.tryDraft)
    // Under the form: after the draft form in the panel's order.
    const panel = wrapper.get('#assistant-panel-build').element
    expect([...panel.children].indexOf(folded.element)).toBeGreaterThan([...panel.children].indexOf(wrapper.get('[data-test=draft-form]').element))
    // The same question and answer: the panel moved, its state did not.
    expect((folded.get('#assistant-question').element as HTMLTextAreaElement).value).toBe('Behöver jag bygglov för en altan?')
    expect(folded.get('[data-test=answer]').text()).toContain('Ja [1].')
    wrapper.unmount()
    vi.unstubAllGlobals()
  })

  it('says the panel tests the saved draft while the form has unsaved changes', async () => {
    signedInAs('rag-editor')
    mocks()
    screen('wide')
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    expect(wrapper.find('[data-test=test-unsaved]').exists()).toBe(false)
    await wrapper.get('#assistant-prompt').setValue('Svara kort.')
    expect(wrapper.get('[data-test=test-beside] [data-test=test-unsaved]').text()).toBe(ASSISTANT.testsSavedDraft)
    wrapper.unmount()
    vi.unstubAllGlobals()
  })

  it('on a phone, opens the test as a full-height sheet from Try the draft in the save bar, with the unsaved draft kept', async () => {
    signedInAs('rag-editor')
    mocks()
    vi.spyOn(api.assistants, 'test').mockResolvedValue(testResult)
    HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) { this.open = true }
    HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) { this.open = false }
    screen('phone')
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    expect(wrapper.find('[data-test=test-panel]').exists()).toBe(false) // not in the page's flow
    // With nothing unsaved, Try the draft is the bar's only action.
    await wrapper.get('[data-test=save-bar-phone] [data-test=try-draft-phone]').trigger('click')
    await flushPromises()
    expect(document.body.querySelector('[data-test=try-draft-sheet] [data-test=test-panel]')).not.toBeNull()

    // With unsaved changes it sits beside Discard and Save changes, and the form keeps them.
    await wrapper.get('#assistant-prompt').setValue('Svara kort.')
    expect(wrapper.find('[data-test=save-bar] [data-test=try-draft-phone]').exists()).toBe(true)
    expect(wrapper.get('[data-test=save-bar-count]').text()).toBe('1 unsaved change')
    expect((wrapper.get('#assistant-prompt').element as HTMLTextAreaElement).value).toBe('Svara kort.')
    wrapper.unmount()
    vi.unstubAllGlobals()
  })

  it('tells one story on Access with one save bar for the apps and the storage, and folds Check access', async () => {
    signedInAs('rag-department-admin')
    mocks()
    vi.spyOn(api.dataProtection, 'get').mockResolvedValue({
      classification: 'internal', allowedHistoryModes: ['none'], defaultHistoryMode: 'none', retentionDefaultDays: 90, retentionMaxDays: 180, version: '1',
    })
    const audiences = vi.spyOn(api.assistants, 'audiences').mockResolvedValue({ ...assistant, audienceClientIds: ['k1'], version: 'a4' })
    const retention = vi.spyOn(api.assistants, 'retention').mockResolvedValue({ ...assistant, audienceClientIds: ['k1'], retentionDays: 30, version: 'a5' })
    route.query = { tab: 'access' }
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    const order = ['who-can-use', 'apps', 'storage', 'model-name', 'check-access']
    const panel = wrapper.get('#assistant-panel-access').element
    const at = (t: string) => [...panel.children].indexOf(panel.querySelector(`[data-test=${t}]`)!)
    expect(order.map(at)).toEqual([...order.map(at)].sort((a, b) => a - b))
    expect(wrapper.get('[data-test=check-access]').element.tagName).toBe('DETAILS')

    await wrapper.get('[data-test=apps] input[type=checkbox]').setValue(true)
    await wrapper.get('#assistant-retention').setValue('30')
    expect(wrapper.findAll('[data-test=save-bar]')).toHaveLength(1)
    expect(wrapper.get('[data-test=save-bar-count]').text()).toBe('2 unsaved changes')
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(audiences).toHaveBeenCalledWith('a1', { clientIds: ['k1'], version: 'a3' })
    expect(retention).toHaveBeenCalledWith('a1', { historyMode: 'none', retentionDays: 30, version: 'a4' })
    expect(wrapper.find('[data-test=save-bar]').exists()).toBe(false)
    wrapper.unmount()
  })

  it('saves only the listed apps, so a client held from before that the tab does not show is dropped', async () => {
    signedInAs('rag-department-admin')
    mocks()
    vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, audienceClientIds: ['console'] })
    const audiences = vi.spyOn(api.assistants, 'audiences').mockResolvedValue({ ...assistant, audienceClientIds: ['k1'], version: 'a4' })
    route.query = { tab: 'access' }
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    await wrapper.get('[data-test=apps] input[type=checkbox]').setValue(true)
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(audiences).toHaveBeenLastCalledWith('a1', { clientIds: ['k1'], version: 'a3' })
    wrapper.unmount()
  })

  it('shows on Usage the last use and the period\'s questions, not found and ratings, above the Cost card', async () => {
    signedInAs('rag-department-admin')
    mocks()
    const summary = vi.spyOn(api.feedback, 'summary').mockResolvedValue({
      totals: { answers: 1240, notFound: 31, thumbsUp: 40, thumbsDown: 0 }, imports: [], lastUsedOn: '2026-11-20',
    })
    vi.spyOn(api.costs, 'assistant').mockResolvedValue({ rows: [], outcomes: [] } as never)
    route.query = { tab: 'usage' }
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    expect(summary).toHaveBeenCalledWith(expect.objectContaining({ assistantId: 'a1' }))
    expect(wrapper.get('[data-test=usage-last-used]').text()).toContain('Last used')
    expect(wrapper.get('[data-test=usage-questions]').text()).toBe(formatNumber(1240))
    expect(wrapper.get('[data-test=usage-not-found]').text()).toBe('31')
    expect(wrapper.get('[data-test=usage-ratings]').text()).toBe('40 up · 0 down')
    const panel = wrapper.get('#assistant-panel-usage').element
    expect(panel.firstElementChild?.getAttribute('data-test')).toBe('usage-card')
    expect(panel.querySelector('[data-test=cost-card]')).not.toBeNull()
    wrapper.unmount()
  })
})

describe('Assistant: skills on Build (admin design §5.5.4; tools design §3.9, §5.1 layer 3)', () => {
  const summary = (id: string, name: string, servedVersion: string | null, overrides: Partial<SkillSummary> = {}): SkillSummary => ({
    id, slug: id, name, departmentId: 'd1', classification: 'internal', servedVersion, hasDraft: false, shared: false, updatedAt: '2026-11-30T10:00:00Z', ...overrides,
  })
  const version = (tokens: number, toolIds: string[]) => ({ label: '1.0.0', tokens, toolIds } as SkillVersion)

  function skillMocks() {
    vi.spyOn(api.skills, 'list').mockResolvedValue({ total: 4, items: [
      summary('s1', 'Avgifter', '1.0.0'), summary('s2', 'Bygglov', '2.1.0', { shared: true, departmentId: 'd2' }),
      summary('s3', 'Klarspråk', '1.0.0', { departmentId: null }), summary('s4', 'Utkast', null),
      // Another department of the user's, not shared: the assistant's department may not use it.
      summary('s5', 'Annans', '1.0.0', { departmentId: 'd2' }),
    ] })
    vi.spyOn(api.skills, 'version').mockImplementation(async (id: string) =>
      id === 's1' ? version(1_500, ['t1', 't2']) : id === 's2' ? version(3_000, []) : version(300, []))
  }

  it('lists the linked skills in order with version, size and tools, says Uses tools and which inclusion applies, and saves the links', async () => {
    signedInAs('rag-editor')
    mocks()
    skillMocks()
    vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, skills: [{ skillId: 's1', excludedToolIds: ['t2'] }, { skillId: 's2', excludedToolIds: [] }] })
    const save = vi.spyOn(api.assistants, 'saveDraft').mockResolvedValue({ ...draft, warnings: [], version: 'd8' })
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()

    const rows = wrapper.findAll('[data-test=skills] li')
    expect(rows.map((r) => r.get('.font-medium').text())).toEqual(['Avgifter', 'Bygglov'])
    expect(wrapper.get('[data-test=skill-s1] [data-test=skill-details]').text()).toBe(
      `${ASSISTANT_SKILLS.served('1.0.0')} · Internal · ${ASSISTANT_SKILLS.tokens(formatNumber(1_500))} · ${ASSISTANT_SKILLS.tools(1, 2)} (${ASSISTANT_SKILLS.excluded(1)})`)
    expect(wrapper.get('[data-test=skill-s2]').text()).toContain(`(${ASSISTANT_SKILLS.shared})`)
    expect(wrapper.find('[data-test=skill-s1] [data-test=skill-uses-tools]').exists()).toBe(true)
    expect(wrapper.find('[data-test=skill-s2] [data-test=skill-uses-tools]').exists()).toBe(false)
    // 1,500 + 3,000 estimated tokens: above the 4,000 budget, so progressive.
    expect(wrapper.get('[data-test=skill-mode]').text()).toContain(ASSISTANT_SKILLS.usesToolsHint)
    expect(wrapper.get('[data-test=skill-mode]').text()).toContain(ASSISTANT_SKILLS.modeProgressive(formatNumber(4_500)))

    // Remove Bygglov from its row menu: static; add Klarspråk from the picker (served skills not linked yet).
    await wrapper.get('[data-test=skill-s2] [data-test=menu-button]').trigger('click')
    ;[...document.body.querySelectorAll<HTMLElement>('[data-test=menu] [role=menuitem]')].find((i) => i.textContent?.includes(ASSISTANT_SKILLS.remove))!.click()
    await flushPromises()
    expect(wrapper.get('[data-test=skill-mode]').text()).toContain(ASSISTANT_SKILLS.modeStatic)
    await wrapper.get('[data-test=add-skill]').trigger('click')
    await flushPromises()
    const picker = [...document.body.querySelectorAll('[data-test=skill-picker] li')].map((li) => li.querySelector('.font-medium')!.textContent)
    expect(picker).toEqual(['Bygglov', 'Klarspråk'])
    document.body.querySelector<HTMLButtonElement>(`[aria-label="${ASSISTANT_SKILLS.pickerAdd('Klarspråk')}"]`)!.click()
    await flushPromises()

    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(save.mock.calls[0]![1].skills).toEqual([{ skillId: 's1', excludedToolIds: ['t2'] }, { skillId: 's3', excludedToolIds: [] }])
    wrapper.unmount()
  })

  it('counts tools linked directly for Uses tools and the inclusion mode (B-105), and names a skill the user cannot see', async () => {
    signedInAs('rag-editor')
    mocks()
    skillMocks()
    vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, tools: [{ toolId: 't9' }], skills: [{ skillId: 's2', excludedToolIds: [] }, { skillId: 'gone', excludedToolIds: [] }] })
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    const mode = wrapper.get('[data-test=skill-mode]').text()
    expect(mode).toContain(ASSISTANT_SKILLS.directTools(1))
    expect(mode).toContain(ASSISTANT_SKILLS.modeStatic)
    expect(wrapper.get('[data-test=skill-gone]').text()).toContain(ASSISTANT_SKILLS.unknownSkill)
    wrapper.unmount()
  })

  it('without tools says every skill is included, at most 6,000 tokens; the header says Uses tools from the published version', async () => {
    signedInAs('rag-viewer')
    mocks()
    skillMocks()
    vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, usesTools: true })
    vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, skills: [{ skillId: 's2', excludedToolIds: [] }, { skillId: 's4', excludedToolIds: [] }] })
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    expect(wrapper.get('[data-test=uses-tools]').text()).toBe(ASSISTANT_SKILLS.usesTools)
    expect(wrapper.get('[data-test=skill-mode]').text()).toBe(ASSISTANT_SKILLS.modeRag)
    expect(wrapper.get('[data-test=skill-s4]').text()).toContain(ASSISTANT_SKILLS.notServed)
    // Read only: no picker, no row menu.
    expect(wrapper.find('[data-test=add-skill]').exists()).toBe(false)
    expect(wrapper.find('[data-test=skill-s2] [data-test=menu-button]').exists()).toBe(false)
    wrapper.unmount()
  })
})

describe('Assistant: tools on Build (B-98; tools design §5.1 layer 2, §6.5)', () => {
  const tool = (id: string, name: string, over: Partial<ToolSummary> = {}): ToolSummary => ({
    id, serverId: 's1', serverSlug: 'kommun', name, title: null, state: 'active', riskLevel: 'read', isAllowed: true, allDepartments: false,
    callsPerMinute: 600, callsPerMinutePerUser: 30, pinnedDefinitionId: 'p-' + id, pendingDefinitionIds: [], ...over,
  })

  function toolMocks() {
    vi.spyOn(api.tools, 'list').mockResolvedValue([
      tool('t1', 'list_fee_types', { allDepartments: true }), tool('t2', 'calculate_fee'), tool('t3', 'pending_tool', { state: 'pending-approval' }),
      tool('t4', 'other_department'),
    ])
    vi.spyOn(api.tools, 'grants').mockImplementation(async (id: string) => ({
      toolId: id, allDepartments: false,
      grants: id === 't2' ? [{ departmentId: 'd1', departmentName: 'Stadsbyggnad', grantedBy: null, grantedAt: '2026-12-01T10:00:00Z' }] : [],
    }))
  }

  it('links a granted tool, shows the limits and saves both: the links with the draft, the limits after it', async () => {
    signedInAs('rag-editor')
    mocks()
    toolMocks()
    const save = vi.spyOn(api.assistants, 'saveDraft').mockResolvedValue({ ...draft, tools: [{ toolId: 't2' }], warnings: [], version: 'd8' })
    const limits = vi.spyOn(api.assistants, 'limits').mockResolvedValue({ ...draft, tools: [{ toolId: 't2' }], querySteps: { agent: { maxToolCalls: 5, maxSeconds: 60, maxCostUsd: 0.05, maxParallelCalls: 4 } }, warnings: [], version: 'd9' })
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    expect(wrapper.get('[data-test=tools]').text()).toContain(ASSISTANT_TOOLS.none)
    expect(wrapper.find('[data-test=agent-limits]').exists()).toBe(false)

    await wrapper.get('[data-test=add-tool]').trigger('click')
    await flushPromises()
    const picker = document.body.querySelector('[data-test=tool-picker]')!.textContent!
    // Active, allowed and granted to the assistant's department (d1): for every department, or by a grant.
    expect(picker).toContain('kommun/list_fee_types')
    expect(picker).toContain('kommun/calculate_fee')
    expect(picker).not.toContain('pending_tool')
    expect(picker).not.toContain('other_department')
    document.body.querySelector<HTMLButtonElement>('[data-test=pick-t2]')!.click()
    await flushPromises()
    expect(wrapper.get('[data-test=tool-t2]').text()).toContain('kommun/calculate_fee')

    // The limits: an editor may lower the defaults, not raise them (V14).
    expect(wrapper.find('[data-test=agent-limits]').exists()).toBe(true)
    await wrapper.get('#agent-limit-maxToolCalls').setValue('12')
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(save).not.toHaveBeenCalled()
    expect(wrapper.get('[data-test=agent-limits]').text()).toContain(ASSISTANT_TOOLS.limitInvalid('1', '8'))

    await wrapper.get('#agent-limit-maxToolCalls').setValue('5')
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(save.mock.calls[0]![1].tools).toEqual([{ toolId: 't2' }])
    expect(limits).toHaveBeenCalledWith('a1', { maxToolCalls: 5, maxSeconds: 60, maxCostUsd: 0.05, maxParallelCalls: 4, version: 'd8' })
    expect((wrapper.get('#agent-limit-maxToolCalls').element as HTMLInputElement).value).toBe('5')
    wrapper.unmount()
  })

  it('does not call a granted tool not usable once the draft has loaded (#1325)', async () => {
    signedInAs('rag-editor')
    mocks()
    toolMocks()
    vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, tools: [{ toolId: 't2' }, { toolId: 't4' }] })
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    // t2 is granted to the assistant's department (d1), t4 to none.
    expect(wrapper.find('[data-test=tool-t2] [data-test=tool-not-usable]').exists()).toBe(false)
    expect(wrapper.get('[data-test=tool-t4] [data-test=tool-not-usable]').text()).toBe(ASSISTANT_TOOLS.notUsable)
    wrapper.unmount()
  })

  it('removes a linked tool, notes one that is no longer usable, and sends no limits when they did not change', async () => {
    signedInAs('rag-platform-admin')
    mocks()
    toolMocks()
    vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, tools: [{ toolId: 't3' }, { toolId: 't1' }] })
    const save = vi.spyOn(api.assistants, 'saveDraft').mockResolvedValue({ ...draft, tools: [{ toolId: 't1' }], warnings: [], version: 'd8' })
    const limits = vi.spyOn(api.assistants, 'limits')
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    expect(wrapper.get('[data-test=tool-t3] [data-test=tool-not-usable]').text()).toBe(ASSISTANT_TOOLS.notUsable)
    expect(wrapper.find('[data-test=tool-t1] [data-test=tool-not-usable]').exists()).toBe(false)
    // A platform admin's hint names the hard cap.
    expect(wrapper.get('[data-test=agent-limits]').text()).toContain(ASSISTANT_TOOLS.limitHint('8', '20'))

    await wrapper.get('[data-test=remove-tool-t3]').trigger('click')
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(save.mock.calls[0]![1].tools).toEqual([{ toolId: 't1' }])
    expect(limits).not.toHaveBeenCalled()
    wrapper.unmount()
  })
})

describe('Assistant: what a role is offered, and the page\'s small faults (#1260)', () => {
  const draftControls = [
    '#assistant-prompt', '#assistant-model', '#assistant-top-k', '#assistant-rerank', '[data-test=condense] input', '#assistant-history',
    '[data-test=use-model-output] input', '[data-test=use-model-context] input', '#assistant-temperature', '#assistant-language',
    '#assistant-general-knowledge-off',
  ]
  const disabled = (wrapper: VueWrapper, selector: string) => (wrapper.get(selector).element as HTMLInputElement).disabled

  it('shows a viewer the draft with every field disabled, and the test panel with Test disabled and why (points 1 and 2)', async () => {
    signedInAs('rag-viewer')
    mocks()
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    for (const selector of draftControls) expect(disabled(wrapper, selector), selector).toBe(true)
    expect(wrapper.find('[data-test=add-knowledge]').exists()).toBe(false)
    await wrapper.get('#assistant-question').setValue('Behöver jag bygglov?')
    const ask = wrapper.get('[data-test=ask]')
    // UiButton stays focusable (aria-disabled), with the reason beside it.
    expect(ask.attributes('aria-disabled')).toBe('true')
    expect(disabled(wrapper, '#assistant-question')).toBe(true)
    expect(disabled(wrapper, '#assistant-test-general-knowledge')).toBe(true)
    const note = wrapper.get('[data-test=test-needs-edit]')
    expect(note.text()).toBe(ASSISTANT.testNeedsEdit)
    expect(ask.attributes('aria-describedby')).toBe(note.attributes('id'))
    wrapper.unmount()
  })

  it('lets an editor change the draft and test it, and a skill editor test a draft it cannot change (§3.3: R + test)', async () => {
    for (const [role, edits] of [['rag-editor', true], ['rag-skill-editor', false]] as const) {
      signedInAs(role)
      mocks()
      const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
      await flushPromises()
      // Rerank stays disabled for every role while the platform has no rerank model (B-16).
      for (const selector of draftControls.filter((c) => c !== '#assistant-rerank')) expect(disabled(wrapper, selector), `${role} ${selector}`).toBe(!edits)
      await wrapper.get('#assistant-question').setValue('Behöver jag bygglov?')
      expect(wrapper.get('[data-test=ask]').attributes('aria-disabled'), role).toBeUndefined()
      expect(wrapper.find('[data-test=test-needs-edit]').exists()).toBe(false)
      wrapper.unmount()
    }
  })

  it('shows the Draft badge alone before the first publish, and Published: version n after it (point 5)', async () => {
    signedInAs('rag-viewer')
    mocks()
    let wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()
    expect(wrapper.get('[data-test=draft-only]').text()).toBe(ASSISTANT.draftOnly)
    expect(wrapper.find('[data-test=published]').exists()).toBe(false)
    wrapper.unmount()

    vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, publishedVersion: 2 })
    wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()
    expect(wrapper.find('[data-test=draft-only]').exists()).toBe(false)
    expect(wrapper.get('[data-test=published]').text()).toBe(ASSISTANT.publishedVersion(2))
    wrapper.unmount()
  })

  it('offers a platform admin under Shared with us only what is shared with the assistant\'s department (point 8)', async () => {
    signedInAs('rag-platform-admin')
    mocks()
    // The caller's list holds every department's knowledge bases; the department's holds its own and what is shared with it.
    const list = vi.spyOn(api.collections, 'list').mockImplementation(async (query = {}) => query.departmentId
      ? { total: 2, items: [collectionSummary(), collectionSummary({ id: 'c2', slug: 'annan', name: 'Annan förvaltning', departmentId: 'd2', departmentName: 'Annan' })] }
      : { total: 3, items: [
          collectionSummary(),
          collectionSummary({ id: 'c2', slug: 'annan', name: 'Annan förvaltning', departmentId: 'd2', departmentName: 'Annan' }),
          collectionSummary({ id: 'c3', slug: 'egen', name: 'Inte delad', departmentId: 'd3', departmentName: 'Tredje' }),
        ] })
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    expect(list).toHaveBeenCalledWith({ pageSize: 200, view: 'all', departmentId: 'd1' })
    await wrapper.get('[data-test=add-knowledge]').trigger('click')
    await flushPromises()
    document.body.querySelector<HTMLButtonElement>('[role=tab][id$=-picker-tab-shared]')!.click()
    await flushPromises()
    const picker = () => document.body.querySelector('[data-test=picker]')!.textContent!
    expect(picker()).toContain('Annan förvaltning')
    expect(picker()).not.toContain('Inte delad')
    document.body.querySelector<HTMLButtonElement>('[role=tab][id$=-picker-tab-all]')!.click()
    await flushPromises()
    expect(picker()).not.toContain('Inte delad')
    wrapper.unmount()
  })

  it('names a link the department can no longer use from the caller\'s list, not by its id', async () => {
    signedInAs('rag-platform-admin')
    mocks()
    vi.spyOn(api.assistants, 'draft').mockResolvedValue({ ...draft, collectionLinks: [{ collectionId: 'c3', tags: [] }] })
    vi.spyOn(api.collections, 'list').mockImplementation(async (query = {}) => query.departmentId
      ? { total: 1, items: [collectionSummary()] }
      : { total: 2, items: [collectionSummary(), collectionSummary({ id: 'c3', slug: 'egen', name: 'Inte delad', departmentId: 'd3', departmentName: 'Tredje' })] })
    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()
    expect(wrapper.get('[data-test=link-c3]').text()).toContain('Inte delad')
    wrapper.unmount()
  })

  it('reads the apps without admin-console, the test panel\'s own client (point 9)', async () => {
    signedInAs('rag-department-admin')
    mocks()
    const clients = vi.spyOn(api.clients, 'list')
    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()
    expect(clients).toHaveBeenCalledWith({ apps: true })
    expect(clients).not.toHaveBeenCalledWith()
    wrapper.unmount()
  })

  it('does not ask a role without the feedback policy for the Use card\'s figures, and says who sees them', async () => {
    for (const role of ['rag-editor', 'rag-pipeline-editor', 'rag-skill-editor']) {
      signedInAs(role)
      mocks()
      const summary = vi.spyOn(api.feedback, 'summary').mockClear()
      vi.spyOn(api.costs, 'assistant').mockResolvedValue({ rows: [], outcomes: [] } as never)
      route.query = { tab: 'usage' }
      const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
      await flushPromises()
      expect(summary, role).not.toHaveBeenCalled()
      expect(wrapper.find('[data-test=usage-card]').exists()).toBe(false)
      expect(wrapper.get('[data-test=usage-no-access]').text()).toBe(USAGE.noAccess)
      expect(wrapper.find('[data-test=cost-card]').exists()).toBe(true)
      wrapper.unmount()
    }
  })

  it('shows a viewer, who holds the feedback policy, the Use card', async () => {
    signedInAs('rag-viewer')
    mocks()
    const summary = vi.spyOn(api.feedback, 'summary').mockResolvedValue({ totals: { answers: 3, notFound: 0, thumbsUp: 1, thumbsDown: 0 }, imports: [], lastUsedOn: null })
    vi.spyOn(api.costs, 'assistant').mockResolvedValue({ rows: [], outcomes: [] } as never)
    route.query = { tab: 'usage' }
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    expect(summary).toHaveBeenCalled()
    expect(wrapper.find('[data-test=usage-card]').exists()).toBe(true)
    expect(wrapper.find('[data-test=usage-no-access]').exists()).toBe(false)
    wrapper.unmount()
  })

  it.each([
    ['key', MODEL_AVAILABILITY.notAvailableToKey, MODEL_AVAILABILITY.notAvailable],
    ['platform', MODEL_AVAILABILITY.notAvailable, MODEL_AVAILABILITY.notAvailableToKey],
  ] as const)('names the key whose model list it is for an assistant with a key of its own: %s', async (availableTo, shown, other) => {
    signedInAs('rag-department-admin')
    mocks()
    vi.spyOn(api.assistants, 'get').mockResolvedValue({ ...assistant, gatewayKeyId: 'g1' } as Assistant)
    vi.spyOn(api.gateway, 'models').mockResolvedValue([
      { name: 'fors/chat-eu', kind: 'model', modelKind: 'chat', residencies: ['Eu'], available: true, availableTo },
      { name: 'claude-opus-5-5', kind: 'model', modelKind: 'chat', residencies: ['Eu'], available: false, availableTo },
    ])
    const wrapper = mount(AssistantView, { props: { id: 'a1' } })
    await flushPromises()
    const options = [...wrapper.get<HTMLSelectElement>('#assistant-model').element.options].map((o) => o.text)
    expect(options).toContain(`claude-opus-5-5 — ${shown}`)
    expect(options).not.toContain(`claude-opus-5-5 — ${other}`)
    wrapper.unmount()
  })
})
