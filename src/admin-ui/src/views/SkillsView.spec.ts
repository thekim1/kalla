import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import { api } from '@/api'
import type { SkillSummary } from '@/api/types'
import { department } from '@/test/fixtures'
import { signedInAs } from '@/test/helpers'
import { SKILLS } from '@/utils/labels'
import SkillsView from './SkillsView.vue'

const push = vi.fn()
vi.mock('vue-router', async (original) => ({ ...(await original<typeof import('vue-router')>()), useRouter: () => ({ push }) }))

const row = (overrides: Partial<SkillSummary>): SkillSummary => ({
  id: 's1', slug: 'bygglov', name: 'Bygglov', departmentId: 'd1', classification: 'internal', servedVersion: null, hasDraft: true, shared: false,
  updatedAt: '2026-11-30T10:00:00Z', ...overrides,
})

function mocks(items: SkillSummary[]) {
  vi.spyOn(api.organisation, 'departments').mockResolvedValue([department({ id: 'd1', name: 'Bygg' }), department({ id: 'd3', name: 'Nedlagd', isActive: false })])
  vi.spyOn(api.organisation, 'departmentNames').mockResolvedValue([{ id: 'd1', name: 'Bygg' }, { id: 'd2', name: 'Kultur' }])
  vi.spyOn(api.skills, 'list').mockResolvedValue({ total: items.length, items })
}
const mountView = () => mount(SkillsView, { attachTo: document.body, global: { stubs: { RouterLink: RouterLinkStub } } })

beforeEach(() => vi.restoreAllMocks())

describe('Skills (tools design §3.6; admin design §5.3)', () => {
  it('lists the skills with owner, level and served version; a share and a platform skill are marked', async () => {
    signedInAs('rag-viewer')
    mocks([
      row({}), row({ id: 's2', name: 'Avgifter', servedVersion: '1.2.0', hasDraft: false, departmentId: 'd2', shared: true }),
      row({ id: 's3', name: 'Klarspråk', departmentId: null, servedVersion: '2.0.0', hasDraft: false }),
    ])
    const wrapper = mountView()
    await flushPromises()
    expect(wrapper.get('[data-test=owner-s1]').text()).toBe('Bygg')
    expect(wrapper.get('[data-test=served-s1]').text()).toBe(`${SKILLS.notServed} · ${SKILLS.draftOnly}`)
    expect(wrapper.get('[data-test=owner-s2]').text()).toBe('Kultur')
    expect(wrapper.get('[data-test=shared-s2]').text()).toBe(SKILLS.sharedWithUs)
    expect(wrapper.get('[data-test=served-s2]').text()).toBe('1.2.0')
    expect(wrapper.get('[data-test=owner-s3]').text()).toBe(SKILLS.platform)
    // Viewers read; only EditSkills creates.
    expect(wrapper.find('[data-test=create]').exists()).toBe(false)
  })

  it('creates a skill in the department, or a platform skill for a platform admin, and opens it', async () => {
    signedInAs('rag-platform-admin')
    mocks([])
    const create = vi.spyOn(api.skills, 'create').mockResolvedValue({ id: 's9', name: 'Ny' } as never)
    const wrapper = mountView()
    await flushPromises()
    expect(wrapper.text()).toContain(SKILLS.empty)
    await wrapper.get('[data-test=create]').trigger('click')
    await flushPromises()
    const form = document.body.querySelector<HTMLFormElement>('#skill-create')!
    form.dispatchEvent(new Event('submit'))
    await flushPromises()
    // Name, department and level are asked for first; the department's error is not its placeholder (#1317).
    expect(form.textContent).toContain(SKILLS.nameRequired)
    expect(form.textContent).toContain(SKILLS.departmentRequired)
    expect(form.querySelector('[data-test=level-error] .icon')).not.toBeNull()
    expect(form.textContent).toContain(SKILLS.levelRequired)
    expect(create).not.toHaveBeenCalled()

    const name = document.body.querySelector<HTMLInputElement>('#skill-name')!
    name.value = 'Klarspråk'
    name.dispatchEvent(new Event('input'))
    const select = document.body.querySelector<HTMLSelectElement>('#skill-department')!
    expect([...select.options].map((o) => o.text)).toContain(SKILLS.platformSkill)
    // An inactive department owns nothing new (#1317).
    expect([...select.options].map((o) => o.text)).not.toContain('Nedlagd')
    select.value = 'platform'
    select.dispatchEvent(new Event('change'))
    const level = document.body.querySelector<HTMLInputElement>('#skill-level-public')!
    level.checked = true
    level.dispatchEvent(new Event('change'))
    form.dispatchEvent(new Event('submit'))
    await flushPromises()
    expect(create).toHaveBeenCalledWith({ name: 'Klarspråk', slug: null, departmentId: null, classification: 'public', description: null })
    expect(push).toHaveBeenCalledWith({ name: 'skill', params: { id: 's9' } })
  })

  it('shows a name the API refuses by its format rule on the name field', async () => {
    signedInAs('rag-skill-editor')
    mocks([])
    const { ApiError } = await import('@/api/client')
    vi.spyOn(api.skills, 'create').mockRejectedValue(new ApiError(400, 'POST', {
      errors: { slug: ['x'] }, errorCodes: { slug: [{ code: 'skill_format', params: { rule: 'the name must be lowercase' } }] },
    }))
    const wrapper = mountView()
    await flushPromises()
    await wrapper.get('[data-test=create]').trigger('click')
    await flushPromises()
    const set = (sel: string, v: string, ev = 'input') => {
      const el = document.body.querySelector<HTMLInputElement>(sel)!
      el.value = v
      el.dispatchEvent(new Event(ev))
    }
    set('#skill-name', 'Bygg')
    set('#skill-slug', 'Bygg Lov')
    // One department: chosen already.
    expect(document.body.querySelector<HTMLSelectElement>('#skill-department')!.value).toBe('d1')
    const level = document.body.querySelector<HTMLInputElement>('#skill-level-internal')!
    level.checked = true
    level.dispatchEvent(new Event('change'))
    document.body.querySelector<HTMLFormElement>('#skill-create')!.dispatchEvent(new Event('submit'))
    await flushPromises()
    expect(document.body.querySelector('#skill-create')!.textContent).toContain('The skill breaks a format rule: the name must be lowercase.')
  })
})
