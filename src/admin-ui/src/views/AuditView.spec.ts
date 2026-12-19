import { afterEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import { api } from '@/api'
import type { AuditSummary } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { bffUser } from '@/test/fixtures'
import { AUDIT, AUDIT_EVENTS, AUDIT_OBJECT_TYPES, PLATFORM, FILTERS } from '@/utils/labels'
import AuditView from './AuditView.vue'

function entry(id: number, overrides: Partial<AuditSummary> = {}): AuditSummary {
  return {
    id, timestamp: '2026-11-02T09:15:00Z', actor: 'o-anna', actorName: 'Anna Andersson', action: 'retrieval-settings', entityType: 'collection',
    entityId: 'c1', entityName: 'Bygglov', entityExists: true, service: null, departmentId: 'd1', classification: 'internal', configVersion: null,
    reason: null, origin: null, ...overrides,
  }
}

function mountPage() {
  return mount(AuditView, { attachTo: document.body, global: { stubs: { RouterLink: RouterLinkStub } } })
}

afterEach(() => {
  vi.restoreAllMocks()
  vi.useRealTimers()
  document.body.innerHTML = ''
})

describe('Granskningslogg (admin design §9.1)', () => {
  it.each([
    ['rag-platform-admin', 'Who changed what, and when. You see every event.'],
    ['rag-department-admin', 'Who changed what, and when. You see the events of your departments.'],
  ])('says in the lead which events %s sees, and gives services as the Service hint\'s example (#1271 points 16, 17)', async (role, lead) => {
    const auth = useAuthStore()
    auth.user = bffUser({ roles: [role] })
    auth.status = 'authenticated'
    vi.spyOn(api.audit, 'list').mockResolvedValue({ items: [], next: null })
    const wrapper = mountPage()
    await flushPromises()
    expect(wrapper.get('header').text()).toContain(lead)
    expect(AUDIT.lead(role === 'rag-platform-admin')).toBe(lead)
    expect(wrapper.get('[data-test=more-filters]').text()).toContain('For example kalla-admin or kalla-worker')
    expect(AUDIT.serviceHint).not.toContain('system:')
    wrapper.unmount()
  })

  it('lists entries newest first, filters by period and event, pages by keyset and shows the snapshot as JSON text', async () => {
    vi.useFakeTimers()
    const list = vi.spyOn(api.audit, 'list').mockImplementation(async (q) =>
      q.after ? { items: [entry(5, { action: 'publish' })], next: null } : { items: [entry(9), entry(8, { service: 'system:retention', actorName: null, actor: 'system' })], next: 8 },
    )
    vi.spyOn(api.audit, 'get').mockResolvedValue({
      ...entry(9), recordedAt: '2026-11-02T09:15:01Z', actorRoles: 'rag-editor', actorDepartments: '1000', requestId: 'req-1', sourceAddress: null, userAgent: null,
      details: '{"before":{"candidates":100},"after":{"candidates":120}}',
    })

    const wrapper = mountPage()
    await flushPromises()
    expect(wrapper.text()).toContain('Anna Andersson')
    expect(wrapper.text()).toContain(AUDIT_EVENTS['collection.retrieval-settings'])
    expect(wrapper.text()).toContain('system:retention')

    await wrapper.get('[data-test=more]').trigger('click')
    await flushPromises()
    expect(list).toHaveBeenLastCalledWith(expect.objectContaining({ after: 8 }))
    expect(wrapper.text()).toContain(AUDIT_EVENTS['collection.publish'])

    await wrapper.get('#audit-event').setValue('collection.publish')
    // The period chip's custom range (§5.12 Filters).
    await wrapper.get('[data-test="chip-Period"] select').setValue('custom')
    await wrapper.get('#audit-from').setValue('2026-11-01')
    await wrapper.get('#audit-from').trigger('change')
    await wrapper.get('#audit-to').setValue('2026-11-01')
    await wrapper.get('#audit-to').trigger('change')
    await vi.advanceTimersByTimeAsync(350)
    await flushPromises()
    const last = list.mock.lastCall![0]
    expect(last.action).toBe('publish')
    expect(last.entityType).toBe('collection') // the event's type of object
    expect(last.after).toBeUndefined()
    // The to-day is inclusive: the API's `to` is exclusive, so it is the next day's start.
    expect(new Date(last.to!).getTime() - new Date(last.from!).getTime()).toBe(24 * 3600 * 1000)

    await wrapper.findAll('tbody tr')[0]!.find('button').trigger('click')
    await flushPromises()
    const snapshot = document.body.querySelector('[data-test=snapshot]')!.textContent!
    expect(snapshot).toContain('"candidates": 120')
    expect(document.body.querySelector('[data-test=detail-code]')!.textContent).toBe('collection.retrieval-settings')
    wrapper.unmount()
  })

  it('shows events in plain words with the code as title, and an unknown event as its code', async () => {
    vi.spyOn(api.audit, 'list').mockResolvedValue({
      items: [entry(2, { entityType: 'source', action: 'sync' }), entry(1, { entityType: 'widget', action: 'frobnicate' })], next: null,
    })
    const wrapper = mountPage()
    await flushPromises()
    const events = wrapper.findAll('[data-test=event]')
    expect(events.map((e) => e.text())).toEqual(['Fetch started', 'widget.frobnicate'])
    expect(events.map((e) => e.attributes('title'))).toEqual(['source.sync', 'widget.frobnicate'])
    wrapper.unmount()
  })

  it('names the object, links it to its page while it exists, and shows the id when there is no name', async () => {
    vi.spyOn(api.audit, 'list').mockResolvedValue({
      items: [
        entry(6, { entityType: 'collection', entityId: 'c1', entityName: 'Bygglov', entityExists: true }),
        entry(5, { entityType: 'source', entityId: 's1', entityName: 'Webbsidor', entityExists: false }), // deleted: the snapshot's name
        entry(4, { entityType: 'run', entityId: 'r1', entityName: null, entityExists: true }),
        entry(3, { entityType: 'settings', action: 'update', entityId: 'chat', entityName: null, entityExists: null }),
        entry(2, { entityType: 'pipeline', action: 'publish', entityId: 'p1', entityName: null, entityExists: null }),
        entry(1, { entityType: 'gateway-models', action: 'sync', entityId: null, entityName: null, entityExists: null }),
      ],
      next: null,
    })
    const wrapper = mountPage()
    await flushPromises()
    const rows = wrapper.findAll('tbody tr')
    const links = wrapper.findAllComponents(RouterLinkStub)
    expect(links.map((l) => [l.text(), l.props('to')])).toEqual([
      ['Bygglov', { name: 'collection', params: { id: 'c1' } }],
      ['r1', { name: 'run', params: { id: 'r1' } }],
      [PLATFORM.settingsSections.chat, { name: 'platform-settings', params: { section: 'chat' } }],
    ])
    expect(rows[1]!.get('[data-test=object-name]').text()).toBe('Webbsidor')
    expect(rows[4]!.get('[data-test=object-name]').text()).toBe('p1')
    expect(rows[5]!.get('[data-test=object-name]').text()).toBe('–')
    expect(rows[5]!.find('[data-test=only-this]').exists()).toBe(false)
    wrapper.unmount()
  })

  it('offers the type of object and the event as pickers, and Only this object sets the object filter under More filters', async () => {
    vi.useFakeTimers()
    const list = vi.spyOn(api.audit, 'list').mockResolvedValue({
      items: [entry(2, { entityType: 'source', action: 'sync', entityId: 's1', entityName: 'Webbsidor' })], next: null,
    })
    const open = vi.spyOn(api.audit, 'get')
    const wrapper = mountPage()
    await flushPromises()

    const typeChip = wrapper.get('[data-test="chip-Type of object"]')
    expect(typeChip.get('label').text()).toBe(`${AUDIT.entityType}:`)
    const types = typeChip.findAll('option')
    expect(types[0]!.text()).toBe(AUDIT.any)
    expect(types.map((o) => o.text())).toContain(AUDIT_OBJECT_TYPES.collection)
    expect(wrapper.get('#audit-event').findAll('option').length).toBe(Object.keys(AUDIT_EVENTS).length + 1)

    // A type narrows the events to its own.
    await typeChip.get('select').setValue('source')
    const events = wrapper.get('#audit-event').findAll('option').map((o) => o.attributes('value'))
    expect(events[0]).toBe('')
    expect(events.slice(1).every((v) => v!.startsWith('source.'))).toBe(true)
    await wrapper.get('#audit-event').setValue('source.sync')
    await vi.advanceTimersByTimeAsync(350)
    await flushPromises()
    expect(list.mock.lastCall![0]).toEqual(expect.objectContaining({ entityType: 'source', action: 'sync' }))

    // Another type clears an event of the old one.
    await typeChip.get('select').setValue('collection')
    await vi.advanceTimersByTimeAsync(350)
    await flushPromises()
    expect(list.mock.lastCall![0]).toEqual(expect.objectContaining({ entityType: 'collection', action: undefined }))

    const details = wrapper.get('[data-test=more-filters]')
    expect(details.attributes('open')).toBeUndefined()
    const button = wrapper.get('[data-test=only-this]')
    expect(button.attributes('aria-label')).toBe(AUDIT.onlyThisLabel('Webbsidor'))
    await button.trigger('click')
    await vi.advanceTimersByTimeAsync(350)
    await flushPromises()
    expect(open).not.toHaveBeenCalled() // the row's detail stays closed
    expect(list.mock.lastCall![0]).toEqual(expect.objectContaining({ entityType: 'source', entityId: 's1', action: undefined }))
    expect(details.attributes('open')).toBeDefined()
    expect((wrapper.get('#audit-entity-id').element as HTMLInputElement).value).toBe('s1')
    wrapper.unmount()
  })

  it('has Who and Type of object as chips, the event, service and object under More filters, and Clear filters', async () => {
    vi.useFakeTimers()
    const list = vi.spyOn(api.audit, 'list').mockResolvedValue({ items: [], next: null })
    const wrapper = mountPage()
    await flushPromises()
    const row = wrapper.get('[data-test=filters]')
    const chips = row.findAll('[data-test^="chip-"]').map((c) => c.attributes('data-test')).filter((t) => !['chip-select', 'chip-input', 'chip-remove'].includes(t!))
    expect(chips).toEqual(['chip-Period', 'chip-Who', 'chip-Type of object', 'chip-Origin'])
    const more = wrapper.get('[data-test=more-filters]')
    for (const id of ['#audit-event', '#audit-service', '#audit-entity-id']) expect(more.find(id).exists()).toBe(true)

    const who = wrapper.get('[data-test="chip-Who"]')
    await who.get('input').setValue('anna')
    await vi.advanceTimersByTimeAsync(350)
    await flushPromises()
    expect(list.mock.lastCall![0]).toEqual(expect.objectContaining({ actor: 'anna' }))
    expect(who.get('[data-test=chip-remove]').attributes('aria-label')).toBe(FILTERS.remove('Who'))
    await wrapper.get('[data-test=clear]').trigger('click')
    await vi.advanceTimersByTimeAsync(350)
    await flushPromises()
    expect(list.mock.lastCall![0]).toEqual(expect.objectContaining({ actor: undefined }))
    expect(wrapper.get('[data-test=filter-count]').attributes('aria-live')).toBe('polite')
    wrapper.unmount()
    vi.useRealTimers()
  })

  it('marks an entry made through the assistant beside its actor, and nothing for the pages', async () => {
    vi.spyOn(api.audit, 'list').mockResolvedValue({
      items: [entry(2, { entityType: 'source', action: 'pause', origin: 'admin-assistant' }), entry(1, { entityType: 'source', action: 'pause' })], next: null,
    })
    vi.spyOn(api.audit, 'get').mockResolvedValue({
      ...entry(2, { entityType: 'source', action: 'pause', origin: 'admin-assistant' }), recordedAt: '2026-11-02T09:15:01Z', actorRoles: null,
      actorDepartments: null, requestId: null, sourceAddress: null, userAgent: null, details: null,
    })
    const wrapper = mountPage()
    await flushPromises()
    const rows = wrapper.findAll('tbody tr')
    expect(rows[0]!.get('[data-test=origin]').text()).toBe(AUDIT.originMarks['admin-assistant'])
    expect(rows[0]!.text()).toContain('Anna Andersson')
    expect(rows[1]!.find('[data-test=origin]').exists()).toBe(false)

    await rows[0]!.find('button').trigger('click')
    await flushPromises()
    expect(document.body.querySelector('[data-test=detail-origin]')!.textContent).toBe('via the assistant')
    wrapper.unmount()
  })

  it('filters by origin: All, the pages or the assistant', async () => {
    vi.useFakeTimers()
    const list = vi.spyOn(api.audit, 'list').mockResolvedValue({ items: [], next: null })
    const wrapper = mountPage()
    await flushPromises()
    expect(list.mock.lastCall![0].origin).toBeUndefined()

    const chip = wrapper.get('[data-test="chip-Origin"]')
    expect(chip.get('label').text()).toBe(`${AUDIT.origin}:`)
    expect(chip.findAll('option').map((o) => [o.attributes('value'), o.text()])).toEqual([
      ['', 'All'], ['pages', 'The pages'], ['admin-assistant', 'The assistant'],
    ])
    await chip.get('select').setValue('admin-assistant')
    await vi.advanceTimersByTimeAsync(350)
    await flushPromises()
    expect(list.mock.lastCall![0]).toEqual(expect.objectContaining({ origin: 'admin-assistant' }))
    await chip.get('select').setValue('pages')
    await vi.advanceTimersByTimeAsync(350)
    await flushPromises()
    expect(list.mock.lastCall![0]).toEqual(expect.objectContaining({ origin: 'pages' }))

    await wrapper.get('[data-test=clear]').trigger('click')
    await vi.advanceTimersByTimeAsync(350)
    await flushPromises()
    expect(list.mock.lastCall![0].origin).toBeUndefined()
    wrapper.unmount()
  })

  it('says so when nothing matches', async () => {
    vi.spyOn(api.audit, 'list').mockResolvedValue({ items: [], next: null })
    const wrapper = mountPage()
    await flushPromises()
    expect(wrapper.text()).toContain('No events match')
  })

  it('loads nothing after the page is left while a filter change waits', async () => {
    vi.useFakeTimers()
    const list = vi.spyOn(api.audit, 'list').mockResolvedValue({ items: [], next: null })
    const wrapper = mountPage()
    await flushPromises()
    expect(list).toHaveBeenCalledTimes(1)

    await wrapper.get('[data-test="chip-Who"] input').setValue('anna')
    wrapper.unmount()
    await vi.advanceTimersByTimeAsync(1_000)
    expect(list).toHaveBeenCalledTimes(1)
  })

  it('names every event of the assistant templates and test questions, so their type chip has events to pick (#1072)', () => {
    for (const code of ['assistanttemplate.create', 'assistanttemplate.update', 'assistanttemplate.delete', 'assistanttest.create', 'assistanttest.update', 'assistanttest.delete', 'assistanttest.run']) {
      expect(AUDIT_EVENTS[code], code).toBeDefined()
    }
    expect(AUDIT_OBJECT_TYPES.department).toBeUndefined() // nothing is audited on a department
  })
})
