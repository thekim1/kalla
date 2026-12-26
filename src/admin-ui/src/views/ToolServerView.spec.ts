import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, type VueWrapper } from '@vue/test-utils'
import { api } from '@/api'
import { ApiError } from '@/api/client'
import type { ToolServer, ToolSummary } from '@/api/types'
import { signedInAs } from '@/test/helpers'
import { useUiStore } from '@/stores/ui'
import { TOOL_SERVER } from '@/utils/labels'
import ToolServerView from './ToolServerView.vue'

vi.mock('vue-router', async (original) => ({
  ...(await original<typeof import('vue-router')>()), useRoute: () => ({ query: {} }), useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
  onBeforeRouteLeave: () => undefined, onBeforeRouteUpdate: () => undefined,
}))

const tool = (over: Partial<ToolSummary>): ToolSummary => ({
  id: 't1', serverId: 's1', serverSlug: 'kommun', name: 'calculate_fee', title: 'Beräkna avgift', state: 'active', riskLevel: 'read', isAllowed: true,
  allDepartments: false, callsPerMinute: 600, callsPerMinutePerUser: 30, pinnedDefinitionId: 'def1', pendingDefinitionIds: [], ...over,
})

const server: ToolServer = {
  id: 's1', name: 'Kommunens verktyg', slug: 'kommun', url: 'https://kalla-mcp-kommun:8443/mcp', hosting: 'hosted', authMode: 'client-credentials',
  scope: 'kalla-mcp-kommun', clearance: 'internal', resultClassification: 'public', residency: 'OnPrem', containsThirdPartyText: false, timeoutMs: 10000,
  maxResponseBytes: 1048576, maxConcurrentCalls: 8, ownerDepartmentId: 'd1', ownerTeamId: null, systemOwnerSubjects: ['oid-bo'], protocolVersion: '2025-11-25',
  serverInfo: null, instructions: 'Använd verktygen för avgifter.', lastDiscoveredAt: '2026-12-01T10:00:00Z', state: 'active', isSystemOwner: false,
  tools: [tool({}), tool({ id: 't2', name: 'list_fee_types', state: 'disabled-changed', pendingDefinitionIds: ['def9'] })],
  updatedAt: '2026-12-01T10:00:00Z', updatedBy: 'anna', version: '4',
}

async function open(s: ToolServer = server): Promise<VueWrapper> {
  vi.spyOn(api.toolServers, 'get').mockResolvedValue(s)
  vi.spyOn(api.organisation, 'departmentNames').mockResolvedValue([{ id: 'd1', name: 'Stadsbyggnad' }])
  const wrapper = mount(ToolServerView, { props: { id: 's1' }, attachTo: document.body, global: { stubs: { RouterLink: true } } })
  await flushPromises()
  return wrapper
}

beforeEach(() => {
  vi.restoreAllMocks()
  document.body.innerHTML = ''
})

describe('a tool server (tools design §4.4, §4.5; admin design §3.3; B-98)', () => {
  it('gives a platform admin the test, discovery, Check now, the planned changes and the observations', async () => {
    signedInAs('rag-platform-admin')
    vi.spyOn(api.toolServers, 'preRegistrations').mockResolvedValue([])
    const observations = vi.spyOn(api.tools, 'observations').mockResolvedValue({
      items: [{ id: 3, toolServerId: 's1', toolId: 't2', toolName: 'list_fee_types', kind: 'changed', observedHash: null, definition: null, observedAt: '2026-12-02T10:00:00Z' }],
      next: null,
    })
    const wrapper = await open()
    for (const action of ['edit', 'test', 'check', 'discover']) expect(wrapper.find(`[data-test=${action}]`).exists()).toBe(true)
    expect(observations).toHaveBeenCalledWith({ serverId: 's1', limit: 20 })
    expect(wrapper.get('[data-test=observations]').text()).toContain('list_fee_types')
    expect(wrapper.get('[data-test=waiting]').text()).toBe(TOOL_SERVER.waiting(1))
    expect(wrapper.get('[data-test=tool-state-list_fee_types]').text()).toContain('Off: definition changed')
    expect(wrapper.find('[data-test=review-list_fee_types]').exists()).toBe(true)
    expect(wrapper.get('[data-test=details]').text()).toContain('https://kalla-mcp-kommun:8443/mcp')
    // A long text scrolls in its box: the keyboard reaches it, by name (#1676).
    expect(wrapper.get('[data-test=instructions] pre').attributes()).toMatchObject({ tabindex: '0', role: 'group', 'aria-label': TOOL_SERVER.instructions })
  })

  it('gives a listed system owner Check now and the upload, not the platform admin’s actions', async () => {
    signedInAs('rag-viewer')
    vi.spyOn(api.toolServers, 'preRegistrations').mockResolvedValue([
      { definitionId: 'def9', toolId: 't2', toolName: 'list_fee_types', preRegisteredBy: 'oid-bo', capturedAt: '2026-12-01T10:00:00Z', approvedAt: null },
    ])
    const observations = vi.spyOn(api.tools, 'observations')
    const check = vi.spyOn(api.toolServers, 'check').mockResolvedValue({
      serverId: 's1', ok: true, error: null, listed: 2, repinned: [], disabled: ['calculate_fee'], added: [], instructionsChanged: false, checkedAt: '2026-12-02T10:00:00Z',
    })
    const wrapper = await open({ ...server, isSystemOwner: true })
    expect(wrapper.find('[data-test=discover]').exists()).toBe(false)
    expect(wrapper.find('[data-test=test]').exists()).toBe(false)
    expect(wrapper.find('[data-test=observations]').exists()).toBe(false)
    expect(observations).not.toHaveBeenCalled()
    expect(wrapper.find('[data-test=owner-badge]').exists()).toBe(true)
    expect(wrapper.get('[data-test=planned-list_fee_types]').text()).toContain(TOOL_SERVER.preWaiting)
    expect(wrapper.find('[data-test=upload]').exists()).toBe(true)

    await wrapper.get('[data-test=check]').trigger('click')
    await flushPromises()
    expect(check).toHaveBeenCalledWith('s1')
    expect(useUiStore().toasts.at(-1)?.message).toContain('Turned off after an unexpected change: calculate_fee.')
  })

  it('shows a granted department’s reader the tools without actions on the server', async () => {
    signedInAs('rag-skill-editor')
    const pre = vi.spyOn(api.toolServers, 'preRegistrations')
    const wrapper = await open({ ...server, url: null, systemOwnerSubjects: [], instructions: null, tools: [tool({})] })
    for (const action of ['edit', 'test', 'check', 'discover', 'upload']) expect(wrapper.find(`[data-test=${action}]`).exists()).toBe(false)
    expect(wrapper.find('[data-test=instructions]').exists()).toBe(false)
    expect(wrapper.find('[data-test=pre-registrations]').exists()).toBe(false)
    expect(pre).not.toHaveBeenCalled()
    expect(wrapper.get('[data-test=tools]').text()).toContain(TOOL_SERVER.toolsReader)
  })

  it('drops the connection test once discovery has registered what it found (#1325)', async () => {
    signedInAs('rag-platform-admin')
    vi.spyOn(api.toolServers, 'preRegistrations').mockResolvedValue([])
    vi.spyOn(api.tools, 'observations').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.toolServers, 'test').mockResolvedValue({
      ok: true, error: null, protocolVersion: '2025-06-18', serverInfo: null, instructionsChanged: false,
      tools: [{ name: 'new_tool', registered: false, state: null, matchesPinned: false }],
    })
    vi.spyOn(api.toolServers, 'discover').mockResolvedValue(server)
    const wrapper = await open()
    await wrapper.get('[data-test=test]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-test=test-result]').exists()).toBe(true)
    await wrapper.get('[data-test=discover]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-test=test-result]').exists()).toBe(false)
  })

  it('says why discovery failed, in the words of messages.ts', async () => {
    signedInAs('rag-platform-admin')
    vi.spyOn(api.toolServers, 'preRegistrations').mockResolvedValue([])
    vi.spyOn(api.tools, 'observations').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.toolServers, 'discover').mockRejectedValue(new ApiError(502, 'POST', { status: 502, code: 'toolserver_unreachable', params: { reason: 'timeout' } }))
    const wrapper = await open()
    await wrapper.get('[data-test=discover]').trigger('click')
    await flushPromises()
    expect(wrapper.get('[data-test=action-error]').text()).toBe('The tool server could not be reached (timeout). Check its address and that it is running.')
  })
})
