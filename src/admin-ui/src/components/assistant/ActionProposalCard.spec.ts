import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { reactive } from 'vue'
import { flushPromises, mount } from '@vue/test-utils'
import { createMemoryHistory } from 'vue-router'
import { createAppRouter } from '@/router'
import type { Proposal, ProposalState } from '@/stores/assistant'
import { confirmationEvent } from '@/test/fixtures'
import { ADMIN_ASSISTANT, ADMIN_ASSISTANT_CARD as CARD } from '@/utils/labels'
import ActionProposalCard from './ActionProposalCard.vue'

// The router scrolls to the top after each navigation, which jsdom does not implement.
beforeEach(() => {
  vi.spyOn(window, 'scrollTo').mockImplementation(() => undefined)
})
afterEach(() => {
  vi.useRealTimers()
})

function proposalOf(overrides: Partial<Proposal> = {}, card = confirmationEvent()): Proposal {
  return reactive({ card, deadline: Date.parse(card.expiresAt), state: 'waiting', result: null, message: null, ...overrides }) as Proposal
}

async function cardFor(proposal: Proposal, touch = false) {
  const router = createAppRouter(createMemoryHistory())
  await router.push('/')
  const wrapper = mount(ActionProposalCard, { props: { proposal, touch }, global: { plugins: [router] }, attachTo: document.body })
  return wrapper
}

describe('the proposal card (admin design §18.13)', () => {
  it('waits as a group named by its title, with the target as a link, the changes as a table with headers, Apply, Reject and the time left', async () => {
    const wrapper = await cardFor(proposalOf())
    const group = wrapper.get('[role=group]')
    const title = wrapper.get('[data-test=proposal-title]')
    expect(group.attributes('aria-labelledby')).toBe(title.attributes('id'))
    expect(title.text()).toBe('Pause this source?')
    expect(wrapper.get('a[data-test=proposal-target]').attributes('href')).toBe('/sources/00000000-0000-0000-0000-000000000005')
    const table = wrapper.get('table')
    expect(table.get('caption').text()).toBe(CARD.changes)
    expect(table.findAll('thead th').map((th) => [th.text(), th.attributes('scope')])).toEqual([[CARD.before, 'col'], [CARD.after, 'col']])
    const label = table.get('tbody th')
    expect(label.text()).toBe('State')
    const [before, after] = table.findAll('tbody td')
    expect(before!.text()).toBe('Active')
    expect(after!.text()).toBe('Paused')
    // Each value names its row's label and its column.
    expect(before!.attributes('headers')!.split(' ')).toEqual([label.attributes('id'), table.findAll('thead th')[0]!.attributes('id')])
    expect(wrapper.get('[data-test=proposal-apply]').text()).toBe(CARD.apply)
    expect(wrapper.get('[data-test=proposal-reject]').text()).toBe(CARD.reject)
    expect(wrapper.get('[data-test=proposal-expires]').text()).toBe(CARD.expiresIn(5))
    expect(wrapper.get('[data-test=proposal-state]').attributes('role')).toBe('status')
    expect(wrapper.get('[data-test=proposal-state]').text()).toBe('')
  })

  it('takes no focus when it appears', async () => {
    const wrapper = await cardFor(proposalOf())
    expect(wrapper.element.contains(document.activeElement)).toBe(false)
    expect(document.activeElement).not.toBe(wrapper.get('[data-test=proposal-apply]').element)
  })

  it('has 44 px buttons in the drawer and 32 px ones docked', async () => {
    expect((await cardFor(proposalOf(), true)).get('[data-test=proposal-apply]').classes()).toContain('h-ctl-lg')
    expect((await cardFor(proposalOf(), false)).get('[data-test=proposal-apply]').classes()).toContain('h-ctl-sm')
  })

  it('shows a row that keeps its value as a fact once, read with its label only, among the changes in the server\'s order', async () => {
    // As pause_source sends it: the one change, then facts about the source.
    const wrapper = await cardFor(proposalOf({}, confirmationEvent({
      changes: [
        { label: 'State', before: 'Active', after: 'Paused' },
        { label: 'Knowledge base', before: 'Bygglov', after: 'Bygglov' },
        { label: 'Schedule', before: 'Every Saturday at 01:00', after: 'Every Saturday at 01:00' },
        { label: 'Next scheduled run', before: '6 Dec 2026, 01:00', after: null },
        { label: 'Contact', before: null, after: '' },
      ],
    })))
    const groups = wrapper.findAll('[data-test=proposal-change]')
    expect(groups.map((g) => g.get('th').text())).toEqual(['State', 'Knowledge base', 'Schedule', 'Next scheduled run', 'Contact'])
    expect(groups.map((g) => g.find('[data-test=proposal-context]').exists())).toEqual([false, true, true, false, true])
    expect(wrapper.findAll('thead th').map((th) => th.text())).toEqual([CARD.before, CARD.after])
    expect(wrapper.get('caption').classes()).toContain('sr-only')
    const fact = groups[1]!.get('[data-test=proposal-context] td')
    expect(fact.attributes('colspan')).toBe('2')
    expect(fact.attributes('headers')).toBe(groups[1]!.get('th').attributes('id'))
    expect(fact.text()).toBe('Bygglov')
    expect(fact.classes()).toContain('text-fg-2')
    expect(groups[4]!.get('[data-test=proposal-context] td').text()).toBe(CARD.empty)
    // A value that goes away is a change, with Before and After.
    expect(groups[3]!.get('[data-test=proposal-before]').text()).toBe('6 Dec 2026, 01:00')
    expect(groups[3]!.get('[data-test=proposal-after]').text()).toBe(CARD.empty)
  })

  it('says so when no row changes, without Before and After headers', async () => {
    const wrapper = await cardFor(proposalOf({}, confirmationEvent({
      changes: [{ label: 'State', before: 'Paused', after: 'Paused' }, { label: 'Knowledge base', before: 'Bygglov', after: 'Bygglov' }],
      warnings: ['The source is already paused.'],
    })))
    expect(wrapper.find('thead').exists()).toBe(false)
    const caption = wrapper.get('caption')
    expect(caption.text()).toBe(CARD.noChanges)
    expect(caption.classes()).not.toContain('sr-only')
    expect(wrapper.findAll('[data-test=proposal-context]')).toHaveLength(2)
  })

  it('heads a long change and facts with their labels only, without Before and After', async () => {
    const wrapper = await cardFor(proposalOf({}, confirmationEvent({
      changes: [{ label: 'Instructions', before: 'a\nb', after: 'a\nc' }, { label: 'Model', before: 'fors/chat-eu', after: 'fors/chat-eu' }],
    })))
    expect(wrapper.find('thead').exists()).toBe(false)
    expect(wrapper.get('caption').text()).toBe(CARD.changes)
    expect(wrapper.find('[data-test=proposal-diff]').exists()).toBe(true)
  })

  it('shows the values as plain text: no Markdown, no HTML, no links made from them', async () => {
    const value = '**bold** <b>tag</b> [a link](/sources/00000000-0000-0000-0000-000000000005) https://example.org'
    const wrapper = await cardFor(proposalOf({}, confirmationEvent({ changes: [{ label: 'Name', before: null, after: value }] })))
    const changes = wrapper.get('[data-test=proposal-changes]')
    expect(changes.find('strong').exists()).toBe(false)
    expect(changes.find('b').exists()).toBe(false)
    expect(changes.find('a').exists()).toBe(false)
    expect(wrapper.get('[data-test=proposal-after]').text()).toBe(value)
    expect(wrapper.get('[data-test=proposal-before]').text()).toBe(CARD.empty)
  })

  it('shows a long text as a line diff with signs and spoken words, folded past ten lines', async () => {
    const before = Array.from({ length: 40 }, (_, i) => `Line ${i + 1}`)
    const after = [...before]
    after[4] = 'Line five, rewritten'
    after[29] = 'Line thirty, rewritten'
    const wrapper = await cardFor(proposalOf({}, confirmationEvent({
      title: 'Save these changes to the draft?',
      changes: [{ label: 'Instructions', before: before.join('\n'), after: after.join('\n') }],
    })))
    // Only long values: the row's label heads it, and no Before and After columns pretend to split the diff.
    expect(wrapper.find('thead').exists()).toBe(false)
    const rows = () => wrapper.findAll('[data-test=proposal-diff] li')
    expect(rows()).toHaveLength(10)
    const removed = rows().find((r) => r.attributes('data-kind') === 'removed')!
    expect(removed.text()).toContain(CARD.removed)
    expect(removed.get('.sr-only').text()).toBe(CARD.removed)
    expect(removed.get('[aria-hidden=true]').text()).toBe('−')
    expect(removed.element.closest('td')!.getAttribute('headers')).toBe(wrapper.get('tbody th').attributes('id'))
    const fold = wrapper.get('[data-test=proposal-fold]')
    expect(fold.attributes('aria-expanded')).toBe('false')
    expect(fold.attributes('aria-controls')).toBe(wrapper.get('[data-test=proposal-diff]').attributes('id'))
    expect(fold.text()).toBe(CARD.showAll(15))
    await fold.trigger('click')
    expect(rows()).toHaveLength(15)
    expect(rows().filter((r) => r.attributes('data-kind') === 'skipped').map((r) => r.text())).toEqual([CARD.unchanged(2).replace(/^/, '⋯'), CARD.unchanged(20).replace(/^/, '⋯'), CARD.unchanged(8).replace(/^/, '⋯')])
    expect(fold.attributes('aria-expanded')).toBe('true')
    expect(fold.text()).toBe(CARD.showFewer)
  })

  it('marks inside a replaced line the words that differ, as deleted and inserted text, and nothing of the text as markup', async () => {
    const paragraph = 'Answer questions about building permits in plain Swedish, name the page of umea.se you used, and never guess a fee <b>or</b> a deadline that the page does not state.'
    const wrapper = await cardFor(proposalOf({}, confirmationEvent({
      title: 'Save these changes to the draft?',
      changes: [{ label: 'Instructions', before: paragraph, after: `${paragraph} Offer the Kontaktcenter number when unsure.` }],
    })))
    const [removed, added] = wrapper.findAll('[data-test=proposal-diff] li')
    expect(removed!.attributes('data-kind')).toBe('removed')
    expect(removed!.find('del').exists()).toBe(false)
    expect(removed!.get('[data-test=proposal-words]').text()).toBe(paragraph)
    expect(added!.get('.sr-only').text()).toBe(CARD.added)
    expect(added!.findAll('ins').map((i) => i.text())).toEqual(['Offer the Kontaktcenter number when unsure.'])
    expect(added!.get('[data-test=proposal-words]').text()).toBe(`${paragraph} Offer the Kontaktcenter number when unsure.`)
    expect(added!.find('b').exists()).toBe(false)
  })

  it('strikes through a removed word and underlines its replacement', async () => {
    const before = 'Answer in plain Swedish and name the page you used for every answer you give to a resident who asks about building permits or fees.'
    const wrapper = await cardFor(proposalOf({}, confirmationEvent({
      changes: [{ label: 'Instructions', before, after: before.replace('plain', 'simple') }],
    })))
    const del = wrapper.get('[data-kind=removed] del')
    const ins = wrapper.get('[data-kind=added] ins')
    expect([del.text(), ins.text()]).toEqual(['plain', 'simple'])
    expect(del.classes()).toContain('line-through')
    expect(ins.classes()).toContain('underline')
  })

  it('shows the warnings in the attention colour with an icon and a spoken word, never by colour alone', async () => {
    const wrapper = await cardFor(proposalOf({}, confirmationEvent({ warnings: ['The source has a run in progress; it finishes first.'] })))
    const warnings = wrapper.get('[data-test=proposal-warnings]')
    expect(warnings.classes()).toEqual(expect.arrayContaining(['bg-warn-soft', 'text-warn']))
    const item = warnings.get('li')
    expect(item.get('.icon').text()).toBe('warning')
    expect(item.get('.sr-only').text()).toBe(CARD.warning)
    expect(item.text()).toContain('The source has a run in progress; it finishes first.')
  })

  it('counts the time left down by the clock', async () => {
    vi.useFakeTimers({ now: Date.parse('2026-12-02T10:00:00Z') })
    const card = confirmationEvent({ expiresAt: '2026-12-02T10:05:00Z' })
    const wrapper = await cardFor(proposalOf({}, card))
    expect(wrapper.get('[data-test=proposal-expires]').text()).toBe(CARD.expiresIn(5))
    vi.advanceTimersByTime(2 * 60_000)
    await flushPromises()
    expect(wrapper.get('[data-test=proposal-expires]').text()).toBe(CARD.expiresIn(3))
    vi.advanceTimersByTime(2 * 60_000 + 30_000)
    await flushPromises()
    expect(wrapper.get('[data-test=proposal-expires]').text()).toBe(CARD.expiresIn(1))
    expect(CARD.expiresIn(1)).toBe('Expires within a minute')
  })

  it('asks the store to apply or reject, and moves focus to the state line once the buttons are gone', async () => {
    const proposal = proposalOf()
    const wrapper = await cardFor(proposal)
    const apply = wrapper.get('[data-test=proposal-apply]')
    ;(apply.element as HTMLElement).focus()
    await apply.trigger('click')
    expect(wrapper.emitted('decide')).toEqual([[proposal.card.actionId, 'apply']])
    proposal.state = 'applying'
    await flushPromises()
    expect(wrapper.find('[data-test=proposal-apply]').exists()).toBe(false)
    expect(document.activeElement).toBe(wrapper.get('[data-test=proposal-state]').element)
    expect(wrapper.get('[data-test=proposal-state]').text()).toContain(CARD.applying)
    await wrapper.setProps({ proposal: proposalOf() })
    await wrapper.get('[data-test=proposal-reject]').trigger('click')
    expect(wrapper.emitted('decide')![1]).toEqual([proposal.card.actionId, 'reject'])
  })

  const states: [ProposalState, string, string | null][] = [
    ['applying', CARD.applying, null],
    ['rejecting', CARD.rejecting, null],
    ['rejected', CARD.rejected, null],
    ['expired', CARD.expired, ADMIN_ASSISTANT.askAgain],
    ['replaced', CARD.replaced, null],
    ['changed', CARD.changed, CARD.previewAgain],
    ['gone', CARD.notApplied, ADMIN_ASSISTANT.askAgain],
    ['refused', CARD.notApplied, null],
  ]
  for (const [state, text, again] of states) {
    it(`when ${state}, has no Apply or Reject, says so${again ? ` and offers ${again}` : ''}`, async () => {
      const wrapper = await cardFor(proposalOf({ state, message: state === 'gone' || state === 'refused' ? 'The reason.' : null }))
      expect(wrapper.find('[data-test=proposal-apply]').exists()).toBe(false)
      expect(wrapper.find('[data-test=proposal-reject]').exists()).toBe(false)
      expect(wrapper.find('[data-test=proposal-expires]').exists()).toBe(false)
      expect(wrapper.get('[data-test=proposal-state]').text()).toContain(text)
      expect(wrapper.attributes('data-state')).toBe(state)
      if (state === 'gone' || state === 'refused') expect(wrapper.get('[data-test=proposal-message]').text()).toBe('The reason.')
      const button = wrapper.find('[data-test=proposal-again]')
      expect(button.exists() ? button.text().replace(/^refresh/, '') : null).toBe(again)
      if (again) {
        await button.trigger('click')
        expect(wrapper.emitted('ask-again')).toHaveLength(1)
      }
    })
  }

  it('when applied, says what changed and links the page the server named', async () => {
    const wrapper = await cardFor(proposalOf({
      state: 'applied',
      result: { target: { id: '00000000-0000-0000-0000-000000000005', name: 'www.umea.se', route: '/sources/00000000-0000-0000-0000-000000000005' }, route: '/sources/00000000-0000-0000-0000-000000000005', summary: 'The source is paused.' },
    }))
    const line = wrapper.get('[data-test=proposal-state]')
    expect(line.text()).toContain(CARD.applied)
    expect(line.text()).toContain('The source is paused.')
    expect(wrapper.get('a[data-test=proposal-result]').attributes('href')).toBe('/sources/00000000-0000-0000-0000-000000000005')
    expect(wrapper.find('[data-test=proposal-apply]').exists()).toBe(false)
  })

  it('shows a target or a result route that is no admin page as text, not as a link', async () => {
    const wrapper = await cardFor(proposalOf({}, confirmationEvent({ target: { name: 'Elsewhere', route: 'https://example.org/x' } })))
    expect(wrapper.get('[data-test=proposal-target]').element.tagName).toBe('SPAN')
  })
})
