import { afterEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { api } from '@/api'
import type { ClientSummary, Collection } from '@/api/types'
import { collection as collectionFixture } from '@/test/fixtures'
import { button, buttonByLabel, signedInAs } from '@/test/helpers'
import CollectionSharing from './CollectionSharing.vue'

const client = (overrides: Partial<ClientSummary>): ClientSummary => ({
  id: 'x', name: 'x', kind: 'mcp-client', classificationCeiling: 'internal', isEnabled: true, isManagedByDeployment: false, activeKeys: 1, lastUsedAt: null, ...overrides,
})
const clients = [
  client({ id: 'mcp1', name: 'Copilot' }),
  client({ id: 'mcp2', name: 'Publik agent', classificationCeiling: 'public' }),
  client({ id: 'owui', name: 'Open WebUI', kind: 'open-webui' }),
]

function setup(collection: Collection = collectionFixture()) {
  signedInAs('rag-department-admin')
  vi.spyOn(api.organisation, 'departmentNames').mockResolvedValue([{ id: 'd1', name: 'Stadsbyggnad' }, { id: 'd2', name: 'Kultur' }])
  vi.spyOn(api.clients, 'list').mockResolvedValue(clients)
  return collection
}

const mountTab = (collection: Collection, canManage = true) =>
  mount(CollectionSharing, { props: { collection, canManage }, attachTo: document.body })

afterEach(() => vi.restoreAllMocks())

describe('Access over MCP on the Sharing tab (knowledge design §4.2)', () => {
  it('starts empty, offers only MCP clients with their ceiling, and saves added clients and groups', async () => {
    const collection = setup()
    const sharing = vi.spyOn(api.collections, 'sharing')
    const audiences = vi.spyOn(api.collections, 'audiences').mockResolvedValue(collectionFixture({
      version: '2', audiences: [{ kind: 'client', clientId: 'mcp1', clientName: 'Copilot' }, { kind: 'group', group: 'ks-bygg' }],
    }))
    const wrapper = mountTab(collection)
    await flushPromises()

    expect(wrapper.get('[data-test=mcp-access-empty]').text()).toBe('No MCP client can search this knowledge base.')
    const options = wrapper.findAll('#mcp-access-client option').filter((o) => o.attributes('value'))
    expect(options.map((o) => o.text())).toEqual(['Copilot (up to Internal)', 'Publik agent (up to Public)'])
    expect(options[1]!.attributes('disabled')).toBeDefined()
    expect(api.clients.list).toHaveBeenCalledWith({ apps: true }) // the apps, without the test panel's admin-console

    await wrapper.get('#mcp-access-client').setValue('mcp1')
    await wrapper.get('[data-test=mcp-access-add-client]').trigger('click')
    await wrapper.get('#mcp-access-group').setValue('  ks-bygg ')
    await wrapper.get('form').trigger('submit')
    const rows = wrapper.findAll('[data-test=mcp-access-row]')
    expect(rows.map((r) => r.text())).toEqual(['ClientCopilotRemove', 'Groupks-byggRemove'])
    expect(wrapper.findAll('#mcp-access-client option').map((o) => o.text())).not.toContain('Copilot (up to Internal)')

    await button(wrapper, 'Save').trigger('click')
    await flushPromises()
    expect(sharing).not.toHaveBeenCalled()
    expect(audiences).toHaveBeenCalledWith('c1', { audiences: [{ kind: 'client', clientId: 'mcp1' }, { kind: 'group', group: 'ks-bygg' }], version: '1' })
    wrapper.unmount()
  })

  it('removes a row, and saves the sharing first and the access with the version it returned', async () => {
    const collection = setup(collectionFixture({ audiences: [{ kind: 'client', clientId: 'mcp1', clientName: 'Copilot' }, { kind: 'group', group: 'ks-bygg' }] }))
    const order: string[] = []
    vi.spyOn(api.collections, 'sharing').mockImplementation(async () => {
      order.push('sharing')
      return collectionFixture({ sharedWith: 'municipality', version: '2', audiences: collection.audiences })
    })
    const audiences = vi.spyOn(api.collections, 'audiences').mockImplementation(async () => {
      order.push('audiences')
      return collectionFixture({ sharedWith: 'municipality', version: '3', audiences: [{ kind: 'group', group: 'ks-bygg' }] })
    })
    const wrapper = mountTab(collection)
    await flushPromises()

    await buttonByLabel(wrapper, 'Remove Copilot').trigger('click')
    await wrapper.get('#sharing-municipality').setValue(true)
    await button(wrapper, 'Save').trigger('click')
    await flushPromises()

    expect(order).toEqual(['sharing', 'audiences'])
    expect(audiences).toHaveBeenCalledWith('c1', { audiences: [{ kind: 'group', group: 'ks-bygg' }], version: '2' })
    expect(wrapper.emitted('saved')).toHaveLength(2)
    wrapper.unmount()
  })

  it('is not shown to someone who cannot manage the knowledge base', async () => {
    const collection = setup()
    const list = vi.mocked(api.clients.list)
    const wrapper = mountTab(collection, false)
    await flushPromises()
    expect(wrapper.find('[data-test=mcp-access]').exists()).toBe(false)
    expect(list).not.toHaveBeenCalled()
    wrapper.unmount()
  })
})

describe('With a website that isn’t open to everyone', () => {
  const closed = { hosts: ['intra.example'], removing: false, mcpAllowedAt: null, mcpAllowedBy: null, mcpAllowedByName: null }
  const allowed = { ...closed, mcpAllowedAt: '2026-12-20T10:00:00Z', mcpAllowedBy: 'p1', mcpAllowedByName: 'Kim Platform' }

  it('says so beside a wider sharing, which is saved as for any knowledge base', async () => {
    const sharing = vi.spyOn(api.collections, 'sharing').mockResolvedValue(collectionFixture({ closed, sharedWith: 'municipality', version: '2' }))
    const wrapper = mountTab(setup(collectionFixture({ closed })))
    await flushPromises()
    expect(wrapper.find('[data-test=sharing-closed]').exists()).toBe(false)
    await wrapper.get('#sharing-municipality').setValue(true)
    expect(wrapper.get('[data-test=sharing-closed]').text()).toBe(
      'Shared with the whole organisation. Some of the pages come from intra.example, which isn’t open to everyone.')
    await button(wrapper, 'Save').trigger('click')
    await flushPromises()
    expect(sharing).toHaveBeenCalledWith('c1', { sharedWith: 'municipality', departmentIds: [], version: '1' })
    wrapper.unmount()
  })

  it('tells a department administrator that MCP is off and whom to ask, without a button', async () => {
    const wrapper = mountTab(setup(collectionFixture({ closed, audiences: [{ kind: 'client', clientId: 'mcp1', clientName: 'Copilot' }] })))
    await flushPromises()
    const box = wrapper.get('[data-test=mcp-switch]')
    expect(box.text()).toContain('MCP clients can’t search this knowledge base, not even those listed below.')
    expect(box.text()).toContain('Answers from this knowledge base would go to another product. Ask a platform administrator.')
    expect(box.find('button').exists()).toBe(false)
    wrapper.unmount()
  })

  it('is a platform administrator’s to allow, after a confirmation, and to stop', async () => {
    const collection = setup(collectionFixture({ closed }))
    signedInAs('rag-platform-admin')
    const mcp = vi.spyOn(api.collections, 'mcp').mockResolvedValueOnce(collectionFixture({ closed: allowed, version: '2' }))
      .mockResolvedValueOnce(collectionFixture({ closed, version: '3' }))
    const wrapper = mountTab(collection)
    await flushPromises()
    await wrapper.get('[data-test=mcp-allow]').trigger('click')
    await flushPromises()
    expect(mcp).not.toHaveBeenCalled()
    expect(document.body.textContent).toContain('The text goes to another product, also from intra.example, which isn’t open to everyone.')
    ;[...document.body.querySelectorAll<HTMLButtonElement>('[role=dialog] button, dialog button')].find((b) => b.textContent!.includes('Allow MCP clients'))!.click()
    await flushPromises()
    expect(mcp).toHaveBeenLastCalledWith('c1', { allowed: true, version: '1' })
    const saved = wrapper.emitted('saved')!.at(-1)![0] as Collection
    await wrapper.setProps({ collection: saved })
    expect(wrapper.get('[data-test=mcp-switch]').text()).toContain('Allowed by Kim Platform')
    await wrapper.get('[data-test=mcp-stop]').trigger('click')
    await flushPromises()
    expect(mcp).toHaveBeenLastCalledWith('c1', { allowed: false, version: '2' })
    wrapper.unmount()
  })

  it('has no switch when every website is open', async () => {
    const wrapper = mountTab(setup())
    await flushPromises()
    await wrapper.get('#sharing-municipality').setValue(true)
    expect(wrapper.find('[data-test=mcp-switch]').exists()).toBe(false)
    expect(wrapper.find('[data-test=sharing-closed]').exists()).toBe(false)
    wrapper.unmount()
  })
})
