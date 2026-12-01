import { describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import { api } from '@/api'
import type { Assistant, AssistantDraft, Run, Source } from '@/api/types'
import { pageObjectChanged } from '@/composables/useAssistantContext'
import { signedInAs } from '@/test/helpers'
import { CHANGED_ELSEWHERE } from '@/utils/labels'
import AssistantView from './AssistantView.vue'
import RunView from './RunView.vue'
import SourceView from './SourceView.vue'

vi.mock('vue-router', async (original) => ({
  ...(await original<typeof import('vue-router')>()),
  useRoute: () => ({ query: {} }),
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
}))

const stubs = { RouterLink: RouterLinkStub }

const assistant: Assistant = {
  id: 'a1', slug: 'bygglov', name: 'Bygglovsassistenten', description: null, contactName: null, contactEmail: null, departmentId: 'd1', ownerTeamId: null,
  classification: 'internal', historyMode: 'none', retentionDays: 90, state: 'active', publishedVersion: null, generalKnowledge: null, rerankers: [],
  draft: { number: 1, updatedAt: '2026-11-01T10:00:00Z', baseChanged: false, version: 'd7' }, audienceClientIds: [], updatedAt: '2026-11-01T10:00:00Z',
  updatedBy: null, version: 'a3',
}
const draft: AssistantDraft = {
  number: 1, gatewayModel: null, systemPrompt: 'Svara kort.', querySteps: {}, notFound: {}, collectionLinks: [], updatedAt: '', version: 'd7', warnings: [],
}

function assistantMocks() {
  const get = vi.spyOn(api.assistants, 'get').mockResolvedValue(assistant)
  vi.spyOn(api.assistants, 'draft').mockResolvedValue(draft)
  vi.spyOn(api.gateway, 'models').mockResolvedValue([])
  vi.spyOn(api.collections, 'list').mockResolvedValue({ total: 0, items: [] })
  vi.spyOn(api.clients, 'list').mockResolvedValue([])
  vi.spyOn(api.assistantTests, 'questions').mockResolvedValue([])
  return get
}

describe('the page behind an applied proposal (admin design §18.13)', () => {
  it('reloads the assistant\'s page when the change was to that assistant and nothing is unsaved', async () => {
    signedInAs('rag-editor')
    const get = assistantMocks()
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    expect(get).toHaveBeenCalledTimes(1)
    pageObjectChanged('another')
    pageObjectChanged('A1')
    await flushPromises()
    expect(get).toHaveBeenCalledTimes(2)
    expect(wrapper.find('[data-test=changed-elsewhere]').exists()).toBe(false)
  })

  it('does not reload the assistant\'s page over unsaved edits, says it was changed elsewhere, and reloads when asked', async () => {
    signedInAs('rag-editor')
    const get = assistantMocks()
    const wrapper = mount(AssistantView, { props: { id: 'a1' }, attachTo: document.body })
    await flushPromises()
    await wrapper.get('#assistant-prompt').setValue('Svara kort och vänligt.')
    pageObjectChanged('a1')
    await flushPromises()
    expect(get).toHaveBeenCalledTimes(1)
    expect((wrapper.get('#assistant-prompt').element as HTMLTextAreaElement).value).toBe('Svara kort och vänligt.')
    const notice = wrapper.get('[data-test=changed-elsewhere]')
    expect(notice.text()).toContain(CHANGED_ELSEWHERE.title)
    expect(notice.text()).toContain(CHANGED_ELSEWHERE.body)
    await notice.get('[data-test=changed-elsewhere-reload]').trigger('click')
    await flushPromises()
    expect(get).toHaveBeenCalledTimes(2)
    expect((wrapper.get('#assistant-prompt').element as HTMLTextAreaElement).value).toBe('Svara kort.')
    expect(wrapper.find('[data-test=changed-elsewhere]').exists()).toBe(false)
  })

  it('reloads the source\'s page and the run\'s page', async () => {
    signedInAs('rag-editor')
    const source = { id: 's1', collectionId: 'c1', type: 'crawl', name: 'umea.se', classification: 'public', state: 'active', settings: {}, schedule: null, version: '3' } as unknown as Source
    const getSource = vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)
    vi.spyOn(api.collections, 'get').mockRejectedValue(new Error('not needed'))
    mount(SourceView, { props: { id: 's1' }, global: { stubs: { ...stubs, FilesPanel: true } } })
    await flushPromises()
    expect(getSource).toHaveBeenCalledTimes(1)
    pageObjectChanged('s1')
    await flushPromises()
    expect(getSource).toHaveBeenCalledTimes(2)

    const run = { run: { id: 'r1', kind: 'sync', trigger: 'manual', state: 'succeeded', startedAt: '2026-11-01T01:12:00Z' }, sourceId: 's1', report: null } as unknown as Run
    const getRun = vi.spyOn(api.runs, 'get').mockResolvedValue(run)
    vi.spyOn(api.runs, 'items').mockResolvedValue({ items: [], next: null })
    mount(RunView, { props: { id: 'r1' }, global: { stubs } })
    await flushPromises()
    expect(getRun).toHaveBeenCalledTimes(1)
    pageObjectChanged('r1')
    await flushPromises()
    expect(getRun).toHaveBeenCalledTimes(2)
  })
})
