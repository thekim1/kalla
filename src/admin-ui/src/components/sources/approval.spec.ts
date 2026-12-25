import { afterEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { api } from '@/api'
import { ApiError } from '@/api/client'
import type { ReservedHostConflict, Role, Source, SourceApproval, SourceApprovalReview } from '@/api/types'
import { signedInAs } from '@/test/helpers'
import { closedFixture } from '@/test/fixtures'
import { ERROR_MESSAGES } from '@/utils/messages'
import SourceApprovalCard from './SourceApprovalCard.vue'
import { todayInSweden } from './closed'

const inDays = (days: number) => new Date(Date.now() + days * 24 * 3600 * 1000).toISOString()
const source = (approval: Partial<SourceApproval> = {}): Source => ({
  id: 's1', collectionId: 'c1', type: 'crawl', name: 'Staff pages', classification: 'internal', state: 'active', settings: { startUrls: ['https://staff.example/'] },
  schedule: null, scheduleInForce: null, nextRunAt: null, pipelineId: 'p1', containsThirdPartyText: true, updatedAt: '', updatedBy: null, version: '7',
  closed: closedFixture(approval),
})
const given = { approvedAt: '2026-12-20T10:00:00Z', approvedBy: 'p1', approvedByName: 'Kim Platform' }
const approved = { ...given, state: 'approved' as const, until: inDays(300), withheldFrom: inDays(390) }
const conflict = (overrides: Partial<ReservedHostConflict> = {}): ReservedHostConflict => ({
  host: 'staff.example', sourceId: 'o1', sourceName: 'Web', collectionId: 'c9', collectionName: 'Webb', departmentName: 'Teknik', pages: 12, public: false, ...overrides,
})
const review = (overrides: Partial<SourceApprovalReview> = {}): SourceApprovalReview => ({
  sourceId: 's1', version: '8', hosts: ['staff.example'], newHosts: ['staff.example'], method: 'server-address', readers: 'everyone', ownerAgreedBy: 'Web team', ownerAgreedOn: '2026-12-01',
  until: '2027-12-24T10:00:00Z', own: false, conflicts: [], conflictToken: null, ...overrides,
})

const text = () => document.body.textContent!
const find = <T extends HTMLElement = HTMLElement>(selector: string) => document.body.querySelector<T>(selector)
async function click(selector: string): Promise<void> {
  find(selector)!.click()
  await flushPromises()
}
function card(approval: Partial<SourceApproval> = {}, role: Role = 'rag-platform-admin') {
  signedInAs(role)
  return mount(SourceApprovalCard, { props: { source: source(approval) }, attachTo: document.body })
}
const buttons = () => ['approve', 'check-website', 'end-approval', 'withhold'].filter((name) => find(`[data-test=${name}]`))

afterEach(() => {
  vi.restoreAllMocks()
  document.body.innerHTML = ''
})

describe('The approval of a website that is not open to everyone', () => {
  it.each([
    ['rag-platform-admin', {}, ['approve', 'withhold']],
    ['rag-department-admin', {}, []],
    ['rag-platform-admin', approved, ['approve', 'check-website', 'end-approval']],
    ['rag-department-admin', approved, ['check-website']],
    ['rag-editor', approved, []],
    ['rag-viewer', approved, []],
    ['rag-department-admin', { ...given, state: 'ended', until: inDays(-1), withheldFrom: inDays(89) }, []],
    ['rag-platform-admin', { ...given, state: 'ended', until: inDays(-1), withheldFrom: inDays(89) }, ['approve', 'withhold']],
    ['rag-platform-admin', { ...given, state: 'withheld', until: inDays(-1), withheldFrom: inDays(-1), withheldAt: inDays(-1) }, ['approve']],
    ['rag-platform-admin', { ...approved, state: 'changed', newHosts: ['pay.example'] }, ['approve', 'end-approval']],
  ] as [Role, Partial<SourceApproval>, string[]][])('gives %s in %o the actions %o', (role, approval, expected) => {
    const wrapper = card(approval, role)
    expect(buttons()).toEqual(expected)
    // Who can't approve is told who can, while it matters.
    expect(!!find('[data-test=approval-ask]')).toBe(role !== 'rag-platform-admin' && approval.state !== 'approved')
    wrapper.unmount()
  })

  it.each([
    [{}, 'Waits for approval', 'Pages that the source already has go on answering until 20 Mar 2027.'],
    [{ state: 'withheld' }, 'Out of the answers', 'Nobody approved the website within 90 days, so its pages left every answer on 20 Mar 2027.'],
    [{ ...given, state: 'withheld', until: inDays(-1), withheldFrom: '2026-12-24T10:00:00Z', withheldAt: '2026-12-24T10:00:00Z' }, 'Out of the answers', 'A platform administrator took the pages out of every answer on 24 Dec 2026.'],
    [{ ...approved, state: 'changed', newHosts: ['pay.example'] }, 'Waits for a new approval', 'pay.example has been added since the website was approved.'],
    [approved, 'Approved', 'Källa may fetch this website until'],
    [{ ...approved, until: inDays(20) }, 'Ends soon', 'The fetching then stops, unless a platform administrator renews it before.'],
    [{ ...given, state: 'ended', until: inDays(-1), withheldFrom: inDays(89) }, 'Approval ended', 'so nothing is fetched. The pages go on answering until'],
    [{ ...given, state: 'withheld', until: inDays(-91), withheldFrom: inDays(-1) }, 'Out of the answers', 'they answer at once, without being fetched again'],
  ] as [Partial<SourceApproval>, string, string][])('says where it stands and what happens next: %o', (approval, badge, lead) => {
    const wrapper = card(approval)
    expect(find('[data-test=approval-state]')!.textContent).toContain(badge)
    expect(find('[data-test=approval-lead]')!.textContent).toContain(lead)
    wrapper.unmount()
  })

  it('names who approved, that it was their own, and who ended it', () => {
    const wrapper = card({ ...given, state: 'ended', own: true, until: '2026-12-22T10:00:00Z', withheldFrom: '2027-03-22T10:00:00Z', endedAt: '2026-12-22T10:00:00Z', endedBy: 'p2', endedByName: 'Robin Platform' })
    expect(find('[data-test=approved-by]')!.textContent).toContain('Kim Platform')
    expect(find('[data-test=approval-own]')!.textContent).toBe('By the same person who marked the source.')
    expect(find('[data-test=ended-by]')!.textContent).toContain('Robin Platform')
    wrapper.unmount()
  })

  it('is given with the check ticked and the owner’s consent, for the source as it was read', async () => {
    vi.spyOn(api.sources, 'approval').mockResolvedValue(review())
    const save = vi.spyOn(api.sources, 'approve').mockResolvedValue(source(approved))
    const wrapper = card()
    await click('[data-test=approve]')
    expect(find<HTMLInputElement>('#approve-agreed-by')!.value).toBe('Web team')
    expect(find('[data-test=conflicts]')).toBeNull()
    await click('[data-test=save-approval]')
    expect(save).not.toHaveBeenCalled()
    expect(document.activeElement?.id).toBe('approve-checked')
    await click('#approve-checked')
    await click('[data-test=save-approval]')
    expect(save).toHaveBeenCalledWith('s1', { version: '8', checked: true, ownerAgreedBy: 'Web team', ownerAgreedOn: '2026-12-01', conflictToken: null })
    expect(wrapper.emitted('saved')).toHaveLength(1)
    wrapper.unmount()
  })

  it('names the public pages first, takes a confirmation of its own, and asks again when another source has come', async () => {
    const load = vi.spyOn(api.sources, 'approval')
      .mockResolvedValueOnce(review({ conflicts: [conflict(), conflict({ sourceId: 'o2', sourceName: 'Open', collectionName: 'Öppet', pages: 1, public: true })], conflictToken: 't1' }))
      .mockResolvedValue(review({ version: '9', conflicts: [conflict()], conflictToken: 't2' }))
    const save = vi.spyOn(api.sources, 'approve')
      .mockRejectedValueOnce(new ApiError(409, 'POST', { status: 409, title: 'x', code: 'host_in_use', params: { host: 'staff.example' } })).mockResolvedValue(source(approved))
    const wrapper = card()
    await click('[data-test=approve]')
    expect(find('[data-test=conflicts-public]')!.textContent).toContain('Öppet, Teknik, has 1 page from staff.example.')
    expect([...document.body.querySelectorAll('[data-test=conflicts] li')].map((l) => l.textContent)).toEqual(['Open in Öppet, Teknik: staff.example', 'Web in Webb, Teknik: staff.example'])
    expect(find('[data-test=conflicts-public]')!.compareDocumentPosition(find('[data-test=conflicts]')!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    await click('#approve-checked')
    await click('[data-test=save-approval]')
    expect(save).not.toHaveBeenCalled()
    await click('#approve-stop')
    await click('[data-test=save-approval]')
    expect(save.mock.calls[0]![1].conflictToken).toBe('t1')
    expect(text()).toContain(ERROR_MESSAGES.host_in_use!.replace('{host}', 'staff.example'))
    expect(load).toHaveBeenCalledTimes(2)
    // Read again, and neither box is ticked for what is new.
    expect([find<HTMLInputElement>('#approve-stop')!.checked, find<HTMLInputElement>('#approve-checked')!.checked]).toEqual([false, false])
    await click('#approve-stop')
    await click('#approve-checked')
    await click('[data-test=save-approval]')
    expect(save.mock.calls[1]![1]).toMatchObject({ version: '9', conflictToken: 't2' })
    wrapper.unmount()
  })

  it('refuses a consent dated tomorrow, before it is sent', async () => {
    vi.spyOn(api.sources, 'approval').mockResolvedValue(review())
    const save = vi.spyOn(api.sources, 'approve')
    const wrapper = card()
    await click('[data-test=approve]')
    await click('#approve-checked')
    const date = find<HTMLInputElement>('#approve-agreed-on')!
    date.value = '2999-01-01'
    date.dispatchEvent(new Event('input'))
    await click('[data-test=save-approval]')
    expect(save).not.toHaveBeenCalled()
    expect(todayInSweden() < '2999-01-01').toBe(true)
    wrapper.unmount()
  })

  it('is ended after a confirmation that says what stops and when', async () => {
    const end = vi.spyOn(api.sources, 'endApproval').mockResolvedValue(source({ ...given, state: 'ended' }))
    const wrapper = card(approved)
    await click('[data-test=end-approval]')
    expect(end).not.toHaveBeenCalled()
    expect(text()).toContain('The fetching stops at once, also a run that is going. The pages go on answering for 90 days.')
    await click('[data-test=confirm]')
    expect(end).toHaveBeenLastCalledWith('s1', '7', false)
    expect(wrapper.emitted('saved')).toHaveLength(1)

    // The choice for an owner who no longer agrees: not ticked from the start, and not the next time either.
    await click('[data-test=end-approval]')
    expect(find<HTMLInputElement>('#end-withhold')!.checked).toBe(false)
    await click('#end-withhold')
    expect(text()).toContain('and the pages leave every answer. They answer again only when a platform administrator has approved the website again.')
    await click('[data-test=confirm]')
    expect(end).toHaveBeenLastCalledWith('s1', '7', true)
    await click('[data-test=end-approval]')
    expect(find<HTMLInputElement>('#end-withhold')!.checked).toBe(false)
    wrapper.unmount()
  })

  it.each([{}, { ...given, state: 'ended', until: inDays(-1), withheldFrom: inDays(89) }] as Partial<SourceApproval>[])('takes the pages out afterwards, after a confirmation: %o', async (approval) => {
    const withhold = vi.spyOn(api.sources, 'withhold').mockResolvedValue(source({ state: 'withheld' }))
    const wrapper = card(approval)
    await click('[data-test=withhold]')
    expect(withhold).not.toHaveBeenCalled()
    expect(text()).toContain('No search, assistant, MCP client or link gives the pages any more.')
    await click('[data-test=confirm]')
    expect(withhold).toHaveBeenCalledWith('s1', '7')
    expect(wrapper.emitted('saved')).toHaveLength(1)
    wrapper.unmount()
  })

  it('says who took them out', () => {
    const wrapper = card({ state: 'withheld', withheldAt: '2026-12-24T10:00:00Z', withheldBy: 'p3', withheldByName: 'Alex Platform' })
    expect(find('[data-test=withheld-by]')!.textContent).toContain('Alex Platform')
    wrapper.unmount()
  })

  it('is previewed for the source it belongs to, by its administrators', async () => {
    const preview = vi.spyOn(api.pipelines, 'preview').mockResolvedValue({ jobId: 'j1' } as never)
    vi.spyOn(api.jobs, 'get').mockResolvedValue({ id: 'j1', state: 'running' } as never)
    const wrapper = card(approved, 'rag-department-admin')
    await click('[data-test=check-website]')
    await click('[data-test=run-check]')
    expect(preview).toHaveBeenCalledWith('p1', { collectionId: 'c1', sourceId: 's1', urls: ['https://staff.example/'] })
    wrapper.unmount()
  })
})
