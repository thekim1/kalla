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
