import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, type VueWrapper } from '@vue/test-utils'
import { reactive } from 'vue'
import { routeLocationKey } from 'vue-router'
import { api } from '@/api'
import { useAssistantContext } from '@/composables/useAssistantContext'
import { ApiError } from '@/api/client'
import type { Skill, SkillDraft, SkillGateReport, SkillVersion } from '@/api/types'
import { signedInAs } from '@/test/helpers'
import { SKILL, UNSAVED } from '@/utils/labels'
import { ERROR_MESSAGES } from '@/utils/messages'
import { formatRatio, formatUsdCost } from '@/utils/format'
import SkillView from './SkillView.vue'

const route = vi.hoisted(() => ({ path: '/skills/s1', name: 'skill', params: { id: 's1' }, query: {} as Record<string, string> }))
const replace = vi.hoisted(() => vi.fn())
vi.mock('vue-router', async (original) => ({
  ...(await original<typeof import('vue-router')>()), useRoute: () => route, useRouter: () => ({ push: vi.fn(), replace }),
  onBeforeRouteLeave: () => undefined, onBeforeRouteUpdate: () => undefined,
}))

const skill: Skill = {
  id: 's1', slug: 'bygglov', name: 'Bygglov', departmentId: 'd1', ownerTeamId: null, classification: 'internal', servedVersion: '1.1.0',
  draft: { updatedAt: '2026-11-30T10:00:00Z', updatedBy: 'anna', version: 'v7' },
  versions: [
    { label: '1.2.0', state: 'published', served: false, classification: 'internal', publishedAt: '2026-11-29T10:00:00Z', publishedBy: 'anna', publishedByName: 'Anna Andersson', gateRunId: null },
    { label: '1.1.0', state: 'published', served: true, classification: 'internal', publishedAt: '2026-11-20T10:00:00Z', publishedBy: 'anna', gateRunId: null },
    { label: '1.0.0', state: 'published', served: false, classification: 'internal', publishedAt: '2026-11-10T10:00:00Z', publishedBy: 'anna', gateRunId: null },
    { label: '0.9.0', state: 'retired', served: false, classification: 'internal', publishedAt: '2026-11-01T10:00:00Z', publishedBy: 'anna', gateRunId: null },
  ],
  sharedWith: [{ departmentId: 'd2', departmentName: 'Kultur', sharedBy: 'anna', sharedAt: '2026-11-15T10:00:00Z' }],
  shared: false, canEdit: true, updatedAt: '2026-11-30T10:00:00Z', updatedBy: 'anna', version: 'k3',
}

const draft: SkillDraft = {
  version: 'v7', description: 'Besvarar frågor om bygglov.', instructions: '# Bygglov\nSvara utifrån PBL.', license: null, classification: 'internal',
  manifest: { schema: 'kalla-skill/1', classification: 'internal', language: 'sv', tools: [] },
  testQuestions: {
    skill_name: 'bygglov',
    evals: [
      { id: 1, prompt: 'Behöver jag bygglov för en altan?', expected_output: 'Nej, oftast inte.', assertions: ['Nämner höjdgränsen'], kalla: { expect_skill: true } },
      { id: 2, prompt: 'När töms soptunnorna?', kalla: { expect_skill: false } },
    ],
  },
  files: [{ path: 'references/avgifter.md', mediaType: 'text/markdown', content: 'Avgifter', bytes: 8 }],
  toolIds: ['t1'], tokens: 9, nextLabel: '1.3.0', warnings: [{ code: 'skill_tests_too_few', params: null, affected: [] }], updatedAt: '2026-11-30T10:00:00Z',
}

const refused = (status: number, code: string, params: Record<string, string> | null = null, extra: Record<string, unknown> = {}) =>
  new ApiError(status, 'POST', { status, code, params: params ?? undefined, ...extra })

function mocks(overrides: Partial<Skill> = {}, draftOverrides: Partial<SkillDraft> | null = {}) {
  vi.spyOn(api.skills, 'get').mockResolvedValue({ ...skill, ...overrides })
  const d = vi.spyOn(api.skills, 'draft')
  if (draftOverrides === null) d.mockRejectedValue(new ApiError(404, 'GET', { status: 404, code: 'not_found' }))
  else d.mockResolvedValue({ ...draft, ...draftOverrides })
  vi.spyOn(api.organisation, 'departmentNames').mockResolvedValue([
    { id: 'd1', name: 'Bygg' }, { id: 'd2', name: 'Kultur' }, { id: 'd3', name: 'Skola' },
  ])
  // B-96: no gate run unless a test gives one; the estimate of a draft with five questions on one model.
  vi.spyOn(api.skills, 'gate').mockRejectedValue(new ApiError(404, 'GET', { status: 404, code: 'not_found' }))
  vi.spyOn(api.skills, 'gateEstimate').mockResolvedValue({ questions: 5, models: ['fors/chat-eu'], stepsPerQuestion: 2, estimatedUsd: 0.0123 })
}

async function open(): Promise<VueWrapper> {
  const wrapper = mount(SkillView, { props: { id: 's1' }, attachTo: document.body, global: { stubs: { RouterLink: true } } })
  await flushPromises()
  return wrapper
}

/** The open action dialog (its content renders only while open). */
const dialog = () => document.body.querySelector('[data-test=dialog-confirm]')?.closest('dialog') ?? null
async function confirmDialog(): Promise<void> {
  document.body.querySelector<HTMLButtonElement>('[data-test=dialog-confirm]')!.click()
  await flushPromises()
}
function type(selector: string, value: string): void {
  const el = document.body.querySelector<HTMLInputElement | HTMLTextAreaElement>(selector)!
  el.value = value
  el.dispatchEvent(new Event('input'))
}

beforeEach(() => {
  vi.restoreAllMocks()
  route.query = {}
})

describe('Skill: the editor (tools design §3.6)', () => {
  it('fills the draft with its warnings, the token estimate, files, tools and test questions', async () => {
    signedInAs('rag-skill-editor')
    mocks()
    const wrapper = await open()
    expect(wrapper.get('h1').text()).toBe('Bygglov')
    expect(wrapper.get('[data-test=served]').text()).toBe(SKILL.servedVersion('1.1.0'))
    expect(wrapper.find('[data-test=draft-badge]').exists()).toBe(true)
    expect(wrapper.get('[data-test=draft-lead]').text()).toBe(SKILL.draftLead.served('1.1.0'))
    expect(wrapper.get('[data-test=warnings]').text()).toContain(ERROR_MESSAGES.skill_tests_too_few)
    expect(wrapper.get<HTMLTextAreaElement>('#skill-instructions').element.value).toBe(draft.instructions)
    // ⌈28 ÷ 3⌉ = 10 tokens, as the API estimates.
    expect(wrapper.text()).toContain(SKILL.instructionsHint('10', '28'))
    expect(wrapper.get('[data-test=files]').text()).toContain('references/avgifter.md')
    expect(wrapper.get('[data-test=tools]').text()).toContain(SKILL.toolsLinked(1))
    expect(wrapper.get('[data-test=questions-count]').text()).toBe(SKILL.questionsCount(2, 1))
    expect(wrapper.get('[data-test=questions-count]').classes()).toContain('text-warn')
    // The header: Validate and Publish draft, the one primary action.
    expect(wrapper.get('header').findAll('.bg-accent').map((b) => b.text())).toEqual([SKILL.publish])
    expect(wrapper.find('[data-test=validate]').exists()).toBe(true)
    expect(wrapper.findAll('[role=tab]').map((t) => t.text())).toEqual([SKILL.tabs.draft, SKILL.tabs.versions, SKILL.tabs.sharing])
  })

  it('warns while typing: a description above 300 characters and instructions above 12,000', async () => {
    signedInAs('rag-skill-editor')
    mocks()
    const wrapper = await open()
    expect(wrapper.find('[data-test=description-long]').exists()).toBe(false)
    type('#skill-description', 'x'.repeat(301))
    type('#skill-instructions', 'y'.repeat(12_001))
    await flushPromises()
    expect(wrapper.get('[data-test=description-long]').text()).toBe(SKILL.descriptionLong)
    expect(wrapper.get('[data-test=instructions-long]').text()).toBe(SKILL.instructionsLong)
    expect(wrapper.get('[data-test=description-count]').text()).toBe(SKILL.descriptionCount('301'))
  })

  it('saves the draft through the save bar with the questions numbered and the manifest, links and other members kept; Publish waits for it', async () => {
    signedInAs('rag-skill-editor')
    mocks()
    const save = vi.spyOn(api.skills, 'saveDraft').mockResolvedValue({ ...draft, version: 'v8', warnings: [] })
    const wrapper = await open()
    expect(wrapper.find('[data-test=save-bar]').exists()).toBe(false)

    type('#skill-description', 'Bygglov, anmälan och startbesked.')
    await wrapper.get('[data-test=add-question]').trigger('click')
    await wrapper.get('[data-test=remove-question-0]').trigger('click')
    await flushPromises()
    type('[data-test=question-1] textarea', 'Vad kostar ett bygglov?')
    await wrapper.get('[data-test=add-file]').trigger('click')
    await flushPromises()
    expect(wrapper.get('[data-test=save-bar-count]').text()).toBe(UNSAVED.count(3))
    expect(wrapper.get('[data-test=save-bar-consequence]').text()).toContain(SKILL.consequence('1.1.0'))
    // Publish and Validate act on the saved draft.
    expect(wrapper.get('[data-test=publish]').attributes('aria-disabled')).toBe('true')
    expect(wrapper.get('[data-test=publish-unsaved]').text()).toBe(UNSAVED.publishFirst)

    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    const body = save.mock.calls[0]![1]
    expect(body).toMatchObject({
      version: 'v7', description: 'Bygglov, anmälan och startbesked.', instructions: draft.instructions, license: null, classification: 'internal',
      toolIds: ['t1'], manifest: draft.manifest,
      files: [{ path: 'references/avgifter.md', content: 'Avgifter' }, { path: 'references/', content: '' }],
    })
    expect(body.testQuestions).toEqual({
      skill_name: 'bygglov',
      evals: [
        { id: 1, prompt: 'När töms soptunnorna?', kalla: { expect_skill: false } },
        { id: 2, prompt: 'Vad kostar ett bygglov?', kalla: { expect_skill: true } },
      ],
    })
    expect(wrapper.find('[data-test=warnings]').exists()).toBe(false)
  })

  it('keeps a test question\'s other members and marks a question the skill should not answer', async () => {
    signedInAs('rag-skill-editor')
    mocks()
    const save = vi.spyOn(api.skills, 'saveDraft').mockResolvedValue(draft)
    const wrapper = await open()
    await wrapper.get('[data-test=negative-0] input').setValue(true)
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(save.mock.calls[0]![1].testQuestions.evals[0]).toEqual({
      id: 1, prompt: 'Behöver jag bygglov för en altan?', expected_output: 'Nej, oftast inte.', assertions: ['Nämner höjdgränsen'], kalla: { expect_skill: false },
    })
  })

  it('keeps advice apart from what must be fixed before a publish (#1317)', async () => {
    signedInAs('rag-skill-editor')
    mocks({}, { warnings: [], advice: [{ code: 'skill_tests_too_few', params: null, affected: [] }] })
    const wrapper = await open()
    expect(wrapper.find('[data-test=warnings]').exists()).toBe(false)
    expect(wrapper.get('[data-test=advice]').text()).toContain(SKILL.advice)
  })

  it('without a draft shows the latest version the next edit starts from, and no Publish', async () => {
    signedInAs('rag-skill-editor')
    mocks({ draft: null }, { version: null, warnings: [] })
    const wrapper = await open()
    expect(wrapper.get('[data-test=draft-lead]').text()).toBe(SKILL.draftLead.fromLatest('1.2.0'))
    expect(wrapper.find('[data-test=publish]').exists()).toBe(false)
    expect(wrapper.find('[data-test=validate]').exists()).toBe(false)
    const save = vi.spyOn(api.skills, 'saveDraft').mockResolvedValue(draft)
    type('#skill-license', 'Proprietary. Umeå kommun.')
    await flushPromises()
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(save.mock.calls[0]![1]).toMatchObject({ version: null, license: 'Proprietary. Umeå kommun.' })
  })

  it('shows a skill seen through a share read only: Versions only, no draft, no actions', async () => {
    signedInAs('rag-editor')
    mocks({ shared: true, canEdit: false, draft: null, sharedWith: [] }, null)
    const wrapper = await open()
    expect(wrapper.get('[data-test=read-only]').text()).toBe(SKILL.readOnly)
    expect(wrapper.findAll('[role=tab]').map((t) => t.text())).toEqual([SKILL.tabs.versions])
    expect(wrapper.find('[data-test=draft-form]').exists()).toBe(false)
    expect(wrapper.find('[data-test=versions]').exists()).toBe(true)
    expect(wrapper.find('[data-test="serve-1.2.0"]').exists()).toBe(false)
    expect(api.skills.draft).not.toHaveBeenCalled()
  })

  it('tells the admin assistant the tab that shows: Draft with no tab in the address, Versions when a non-owner\'s says draft (#1542)', async () => {
    // The page header reads the route it is given; the page context, the route the page has.
    const opened = async () => {
      const wrapper = mount(SkillView, {
        props: { id: 's1' }, attachTo: document.body,
        global: { stubs: { RouterLink: true }, provide: { [routeLocationKey as symbol]: reactive(route) } },
      })
      await flushPromises()
      return wrapper
    }
    const { context } = useAssistantContext()
    signedInAs('rag-skill-editor')
    mocks()
    const owner = await opened()
    expect(context.value).toEqual({ route: '/skills/s1', tab: 'draft' })
    owner.unmount()
    expect(context.value).toEqual({ route: '/skills/s1' })

    signedInAs('rag-editor')
    route.query = { tab: 'draft' }
    mocks({ shared: true, canEdit: false, draft: null, sharedWith: [] }, null)
    const reader = await opened()
    expect(reader.findAll('[role=tab]').map((t) => t.text())).toEqual([SKILL.tabs.versions])
    expect(context.value).toEqual({ route: '/skills/s1', tab: 'versions' })
    reader.unmount()
  })

  it('shows the owning department\'s draft read only to a role without EditSkills, although the API says canEdit', async () => {
    // The API's canEdit is ownership (SkillEndpoints.DetailAsync): an editor of the owning department gets true.
    signedInAs('rag-editor')
    mocks()
    const wrapper = await open()
    expect(wrapper.get<HTMLTextAreaElement>('#skill-instructions').element.disabled).toBe(true)
    expect(wrapper.find('[data-test=add-question]').exists()).toBe(false)
    expect(wrapper.find('[data-test=publish]').exists()).toBe(false)
    expect(wrapper.find('[data-test=validate]').exists()).toBe(false)
    expect(wrapper.find('[data-test=add-file]').exists()).toBe(false)
    expect(wrapper.findAll('[role=tab]').map((t) => t.text())).toEqual([SKILL.tabs.draft, SKILL.tabs.versions])
    // No Serve, Roll back or Retire either.
    await wrapper.get('#skill-tab-versions').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-test="serve-1.2.0"]').exists()).toBe(false)
    expect(wrapper.find('[data-test="version-menu-1.2.0"]').exists()).toBe(false)
  })

  it('keeps a new file open while its content is typed', async () => {
    signedInAs('rag-skill-editor')
    mocks()
    const wrapper = await open()
    await wrapper.get('[data-test=add-file]').trigger('click')
    await flushPromises()
    const details = () => wrapper.get('[data-test=file-1] details').element as HTMLDetailsElement
    expect(details().open).toBe(true)
    await wrapper.get('[data-test=file-1] textarea').setValue('A')
    await wrapper.get('[data-test=file-1] textarea').setValue('Avgifter för altaner')
    expect(details().open).toBe(true)
    // The loaded file starts folded and stays as the user leaves it.
    expect((wrapper.get('[data-test=file-0] details').element as HTMLDetailsElement).open).toBe(false)
  })

  it('shows a failed draft read as the page\'s error, not as no draft', async () => {
    signedInAs('rag-skill-editor')
    mocks()
    vi.spyOn(api.skills, 'draft').mockRejectedValue(new ApiError(500, 'GET', { status: 500 }))
    const wrapper = await open()
    expect(wrapper.find('[role=alert]').exists()).toBe(true)
    expect(wrapper.find('[data-test=draft-form]').exists()).toBe(false)
  })

  it('validates the saved draft: the problems publish would refuse, then a clean pass', async () => {
    signedInAs('rag-skill-editor')
    mocks()
    const validate = vi.spyOn(api.skills, 'validate').mockResolvedValue({
      valid: false, tokens: 9, advice: [],
      problems: [{ code: 'skill_below_link', params: { level: 'sensitive' }, affected: ['kommun/calculate_fee'] }],
    })
    const wrapper = await open()
    await wrapper.get('[data-test=validate]').trigger('click')
    await flushPromises()
    expect(wrapper.get('[data-test=validation]').text()).toContain(SKILL.invalid)
    expect(wrapper.get('[data-test=validation]').text()).toContain(
      'The skill’s level is below what a linked tool returns (sensitive). Raise the skill’s level or remove the tool. (kommun/calculate_fee)')
    validate.mockResolvedValue({ valid: true, tokens: 9, advice: [], problems: [] })
    await wrapper.get('[data-test=validate]').trigger('click')
    await flushPromises()
    expect(wrapper.get('[data-test=validation]').text()).toContain(SKILL.valid)
  })

  it('publishes with the proposed label, checks its form first, and reloads the skill', async () => {
    signedInAs('rag-skill-editor')
    mocks()
    const publish = vi.spyOn(api.skills, 'publish').mockResolvedValue({ label: '1.3.0' } as SkillVersion)
    const wrapper = await open()
    await wrapper.get('[data-test=publish]').trigger('click')
    await flushPromises()
    expect(dialog()!.textContent).toContain(SKILL.publishConsequence)
    const label = document.body.querySelector<HTMLInputElement>('#skill-version-label')!
    expect(label.value).toBe('1.3.0')
    type('#skill-version-label', '1.3')
    await flushPromises()
    await confirmDialog()
    expect(publish).not.toHaveBeenCalled()
    expect(dialog()!.textContent).toContain(SKILL.publishLabelInvalid)
    type('#skill-version-label', '2.0.0')
    await flushPromises()
    await confirmDialog()
    expect(publish).toHaveBeenCalledWith('s1', { versionLabel: '2.0.0', version: 'v7' })
    expect(dialog()).toBeNull()
    expect(api.skills.get).toHaveBeenCalledTimes(2)
  })

  it('offers Serve above the served version, Roll back below it, and Retire in the row\'s menu', async () => {
    signedInAs('rag-skill-editor')
    route.query = { tab: 'versions' }
    mocks()
    const serve = vi.spyOn(api.skills, 'serve').mockResolvedValue({ ...skill, servedVersion: '1.2.0' })
    const rollback = vi.spyOn(api.skills, 'rollback').mockResolvedValue({ ...skill, servedVersion: '1.0.0' })
    const wrapper = await open()
    expect(wrapper.find('[data-test="serve-1.2.0"]').exists()).toBe(true)
    expect(wrapper.find('[data-test="rollback-1.0.0"]').exists()).toBe(true)
    // The served and the retired version have no action.
    expect(wrapper.find('[data-test="version-menu-1.1.0"]').exists()).toBe(false)
    expect(wrapper.find('[data-test="version-menu-0.9.0"]').exists()).toBe(false)
    expect(wrapper.get('[data-test=report-none]').text()).toBe(SKILL.reportNone)
    // #1317: the publisher by name when the audit has one, else the id.
    expect(wrapper.get('[data-test=versions]').text()).toContain('Anna Andersson')

    await wrapper.get('[data-test="serve-1.2.0"]').trigger('click')
    await flushPromises()
    expect(dialog()!.textContent).toContain(SKILL.serveConsequence('1.2.0'))
    await confirmDialog()
    expect(serve).toHaveBeenCalledWith('s1', { versionLabel: '1.2.0', version: 'k3' })
    expect(wrapper.get('[data-test=served]').text()).toBe(SKILL.servedVersion('1.2.0'))

    await wrapper.get('[data-test="rollback-1.0.0"]').trigger('click')
    await flushPromises()
    expect(dialog()!.textContent).toContain(SKILL.rollBackConsequence('1.0.0'))
    await confirmDialog()
    expect(rollback).toHaveBeenCalledWith('s1', { versionLabel: '1.0.0', version: 'k3' })
  })

  it('saves the share list of the departments other than the owner', async () => {
    signedInAs('rag-skill-editor')
    route.query = { tab: 'sharing' }
    mocks()
    const set = vi.spyOn(api.skills, 'setShares').mockResolvedValue([])
    const wrapper = await open()
    const boxes = wrapper.findAll('[data-test=shares] input')
    expect(wrapper.get('[data-test=shares]').text()).not.toContain('Bygg')
    expect(boxes.map((b) => (b.element as HTMLInputElement).checked)).toEqual([true, false])
    await boxes[1]!.setValue(true)
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(set).toHaveBeenCalledWith('s1', { departmentIds: ['d2', 'd3'], version: 'k3' })
  })
})

describe('Skill: each refusal in plain words (admin design §4.2)', () => {
  const formatFault = new ApiError(400, 'PUT', {
    status: 400, errors: { instructions: ['x'], 'testQuestions.evals[0].prompt': ['y'], 'testQuestions.evals[1].prompt': ['y'] },
    errorCodes: {
      instructions: [{ code: 'skill_format', params: { rule: 'the body must be at most 20000 characters' } }],
      'testQuestions.evals[0].prompt': [{ code: 'skill_format', params: { rule: 'prompt must be a text of 1–4000 characters' } }],
      'testQuestions.evals[1].prompt': [{ code: 'skill_format', params: { rule: 'prompt must be a text of 1–4000 characters' } }],
    },
  })

  it('shows every format rule a save breaks', async () => {
    signedInAs('rag-skill-editor')
    mocks()
    vi.spyOn(api.skills, 'saveDraft').mockRejectedValue(formatFault)
    const wrapper = await open()
    type('#skill-license', 'MIT')
    await flushPromises()
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    const lines = wrapper.findAll('[data-test=refusal] li').map((li) => li.text())
    expect(lines).toEqual([
      'Instructions: The skill breaks a format rule: the body must be at most 20000 characters.',
      'Question 1: The skill breaks a format rule: prompt must be a text of 1–4000 characters.',
      'Question 2: The skill breaks a format rule: prompt must be a text of 1–4000 characters.',
    ])
    // The form keeps the changes.
    expect(wrapper.find('[data-test=save-bar]').exists()).toBe(true)
  })

  const cases: [string, 'publish' | 'serve-1.2.0' | 'rollback-1.0.0' | 'retire', ApiError, string[]][] = [
    ['skill_tests_too_few', 'publish', refused(409, 'skill_tests_too_few'), [ERROR_MESSAGES.skill_tests_too_few!]],
    ['tool_grant_missing', 'publish', refused(409, 'tool_grant_missing', null, { affected: ['kommun/calculate_fee'] }),
      [`${ERROR_MESSAGES.tool_grant_missing} (kommun/calculate_fee)`]],
    ['skill_below_link', 'publish', refused(409, 'skill_below_link', { level: 'sensitive' }),
      ['The skill’s level is below what a linked tool returns (sensitive). Raise the skill’s level or remove the tool.']],
    ['version_not_increasing', 'publish', refused(409, 'version_not_increasing', { latest: '1.2.0' }),
      ['The version must be greater than every existing version (1.2.0).']],
    ['several problems', 'publish', refused(409, 'platform_rule', null, {
      problems: [{ code: 'skill_tests_too_few', params: null, affected: [] }, { code: 'skill_below_link', params: { level: 'internal' }, affected: ['a/b'] }],
    }), [ERROR_MESSAGES.skill_tests_too_few!, 'The skill’s level is below what a linked tool returns (internal). Raise the skill’s level or remove the tool. (a/b)']],
    ['serve_breaks_assistants', 'serve-1.2.0', refused(409, 'serve_breaks_assistants', null, {
      affected: ['Bygglovsassistenten'],
      assistants: [{ id: 'a1', name: 'Bygglovsassistenten', problems: [{ code: 'assistant_below_skill', params: { level: 'sensitive' }, affected: ['Bygglov'] }] }],
    }), [
      `${ERROR_MESSAGES.serve_breaks_assistants} (Bygglovsassistenten)`,
      'Bygglovsassistenten: The assistant’s level is below a linked skill (sensitive). Raise the assistant’s level or remove the skill. (Bygglov)',
    ]],
    ['skill_version_not_servable', 'rollback-1.0.0', refused(409, 'skill_version_not_servable', { version: '1.0.0' }), ['Version 1.0.0 cannot be served.']],
    ['skill_version_served', 'retire', refused(409, 'skill_version_served', { version: '1.2.0' }),
      ['Version 1.2.0 is served. Serve another version before retiring it.']],
  ]

  it.each(cases)('%s', async (_name, action, error, lines) => {
    signedInAs('rag-skill-editor')
    route.query = action === 'publish' ? {} : { tab: 'versions' }
    mocks()
    vi.spyOn(api.skills, 'publish').mockRejectedValue(error)
    vi.spyOn(api.skills, 'serve').mockRejectedValue(error)
    vi.spyOn(api.skills, 'rollback').mockRejectedValue(error)
    vi.spyOn(api.skills, 'retire').mockRejectedValue(error)
    const wrapper = await open()
    if (action === 'retire') {
      await wrapper.get('[data-test="version-menu-1.2.0"] [data-test=menu-button]').trigger('click')
      document.body.querySelector<HTMLElement>('[data-test=menu] [role=menuitem]')!.click()
    } else await wrapper.get(`[data-test="${action}"]`).trigger('click')
    await flushPromises()
    await confirmDialog()
    const items = [...document.body.querySelectorAll('[data-test=dialog-refusal] li')].map((li) => li.textContent)
    expect(items).toEqual(lines)
    // The dialog stays open with the refusal; nothing changed on the page.
    expect(dialog()).not.toBeNull()
  })

  it('skill_shared_in_use names the assistants that still link the skill', async () => {
    signedInAs('rag-skill-editor')
    route.query = { tab: 'sharing' }
    mocks()
    vi.spyOn(api.skills, 'setShares').mockRejectedValue(refused(409, 'skill_shared_in_use', { skill: 'Bygglov' }, { affected: ['Kulturassistenten (Kultur)'] }))
    const wrapper = await open()
    await wrapper.findAll('[data-test=shares] input')[0]!.setValue(false)
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    // #1317: beside the departments, the assistants as a list.
    const box = wrapper.get('[data-test=shares-refusal]')
    expect(box.text()).toContain(ERROR_MESSAGES.skill_shared_in_use)
    expect(box.findAll('li').map((li) => li.text())).toEqual(['Kulturassistenten (Kultur)'])
    expect(wrapper.find('[data-test=refusal]').exists()).toBe(false)
  })
})

describe('Skill: the gate report (B-96; tools design §3.7, admin design §7.2)', () => {
  const report: SkillGateReport = {
    runId: 'r2', state: 'finished', questions: 5, startedAt: '2026-12-03T10:00:00Z', finishedAt: '2026-12-03T10:05:00Z', comparedVersion: '1.1.0',
    models: [{
      model: 'fors/chat-eu',
      retrieval: { questions: 1, tooFew: true, recallAt10: 0, mrr: 0, comparedRecallAt10: null, comparedMrr: null },
      toolUse: { questions: 1, value: 1, compared: 1 },
      restraint: { questions: 2, value: 0.5, compared: 1 },
    }],
    worse: [{ question: 'Hur långt är det till månen?', model: 'fors/chat-eu', measure: 'restraint' }],
  }

  it('shows each model\'s measures against the served version, what got worse, and Serve once the run has finished', async () => {
    signedInAs('rag-skill-editor')
    route.query = { tab: 'versions' }
    mocks()
    const gate = vi.spyOn(api.skills, 'gate').mockResolvedValue(report)
    const wrapper = await open()
    expect(gate).toHaveBeenCalledWith('s1', '1.2.0') // the newest version that is not retired
    const card = wrapper.get('[data-test="report-model-fors/chat-eu"]')
    expect(card.get('[data-test=retrieval-too-few]').text()).toBe(SKILL.tooFew)
    expect(card.get('[data-test=restraint]').text()).toContain(SKILL.measureValue(formatRatio(0.5), '2'))
    expect(card.get('[data-test=restraint]').text()).toContain(SKILL.compared(formatRatio(1)))
    expect(wrapper.get('[data-test=report-finished]').text()).toContain(SKILL.reportCompared('1.1.0'))
    expect(wrapper.get('[data-test=report-worse]').text()).toContain(SKILL.worseLine('Hur långt är det till månen?', 'fors/chat-eu', 'restraint'))
    await wrapper.get('[data-test=report-serve]').trigger('click')
    await flushPromises()
    expect(dialog()).not.toBeNull()
  })

  it('says the run is going, and Run again starts a new one', async () => {
    signedInAs('rag-skill-editor')
    route.query = { tab: 'versions' }
    mocks()
    vi.spyOn(api.skills, 'gate').mockResolvedValue({ ...report, state: 'running', finishedAt: null, models: [], worse: [] })
    const run = vi.spyOn(api.skills, 'runGate').mockResolvedValue({ ...report, runId: 'r3' })
    const wrapper = await open()
    expect(wrapper.get('[data-test=report-running]').text()).toBe(SKILL.reportRunning('5'))
    expect(wrapper.find('[data-test=report-serve]').exists()).toBe(false)
    await wrapper.get('[data-test=run-again]').trigger('click')
    await flushPromises()
    expect(run).toHaveBeenCalledWith('s1', '1.2.0')
    expect(wrapper.find('[data-test="report-model-fors/chat-eu"]').exists()).toBe(true)
    wrapper.unmount()
  })

  it('shows no Run again to a reader, and the publish dialog says what the gate run costs', async () => {
    signedInAs('rag-viewer')
    route.query = { tab: 'versions' }
    mocks()
    const wrapper = await open()
    expect(wrapper.find('[data-test=run-again]').exists()).toBe(false)
    wrapper.unmount()

    signedInAs('rag-skill-editor')
    route.query = {}
    mocks()
    const editor = await open()
    await editor.get('[data-test=publish]').trigger('click')
    await flushPromises()
    expect(document.body.querySelector('[data-test=gate-estimate]')!.textContent).toBe(SKILL.estimate('5', SKILL.modelCount(1), formatUsdCost(0.0123)))
  })
})

