import { afterEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import { api } from '@/api'
import type { HealthPart, PlatformHealth } from '@/api/types'
import { HEALTH } from '@/utils/labels'
import HealthView from './HealthView.vue'

const checkedAt = '2026-12-19T12:00:00Z'

function part(p: Partial<HealthPart> & Pick<HealthPart, 'id' | 'service' | 'name' | 'state'>): HealthPart {
  return {
    kind: 'service', attention: false, replaced: false, version: '1.0.0', versions: ['1.0.0'], versionMismatch: false, lastSeenAt: '2026-12-19T11:59:50Z',
    liveInstances: 1, instances: [], checks: [], details: {}, ...p,
  }
}

const health: PlatformHealth = {
  checkedAt,
  silentAfterSeconds: 120,
  parts: [
    part({ id: 'kalla_api:kalla-api', service: 'kalla-api', name: 'kalla-api', state: 'healthy', version: '1.0.0', versions: ['1.0.0', '1.1.0'], versionMismatch: true }),
    part({
      id: 'kalla_api:kalla-api-b', service: 'kalla-api', name: 'kalla-api-b', state: 'unhealthy', attention: true, version: '1.1.0', versions: ['1.0.0', '1.1.0'],
      versionMismatch: true, checks: [{ name: 'config', status: 'unhealthy', description: 'The configuration is not confirmed.' }],
      instances: [{
        instanceId: '0193aaaa-0000-7000-8000-00000000abcd', slot: 'kalla-api-b', buildVersion: '1.1.0', startedAt: '2026-12-19T11:00:00Z', lastHeartbeatAt: '2026-12-19T11:59:50Z',
        state: 'unhealthy', starting: false, replaced: false, checks: [{ name: 'config', status: 'unhealthy', description: 'The configuration is not confirmed.' }],
      }],
    }),
    part({ id: 'kalla_worker:w1', service: 'kalla-worker', name: 'kalla-worker', state: 'silent', attention: true, liveInstances: 0, lastSeenAt: '2026-12-19T11:55:00Z' }),
    part({ id: 'kalla_worker:w0', service: 'kalla-worker', name: 'kalla-worker', state: 'silent', replaced: true, liveInstances: 0, lastSeenAt: '2026-12-19T09:00:00Z' }),
    part({ id: 'dependency:clamav', kind: 'dependency', service: 'clamav', name: 'clamav', state: 'healthy', version: null, versions: [], liveInstances: 1, details: { reporting: '1' } }),
    part({
      id: 'tool_server:t1', kind: 'tool_server', service: 'kalla-mcp-kommun', name: 'kalla-mcp-kommun', state: 'degraded', version: null, versions: [], liveInstances: 0,
      details: { toolServerId: 't1', serverState: 'active', checked: 'false' },
    }),
    part({
      id: 'database:postgres', kind: 'database', service: 'postgres', name: 'postgres', state: 'healthy', version: '20261219130754_ServiceInstances', liveInstances: 0,
      lastSeenAt: checkedAt, details: { serverVersion: '17.2', pending: '0', unknown: '0' },
    }),
    part({ id: 'gateway:gateway', kind: 'gateway', service: 'gateway', name: 'gateway', state: 'healthy', version: '0.14.0', liveInstances: 0, details: { configured: 'true', failures: '0' } }),
  ],
}

afterEach(() => {
  vi.restoreAllMocks()
  vi.useRealTimers()
  document.body.innerHTML = ''
})

async function mounted(answer: PlatformHealth = health) {
  const read = vi.spyOn(api, 'platformHealth').mockResolvedValue(answer)
  const wrapper = mount(HealthView, { attachTo: document.body, global: { stubs: { RouterLink: RouterLinkStub } } })
  await flushPromises()
  return { wrapper, read }
}

const rowOf = (wrapper: Awaited<ReturnType<typeof mounted>>['wrapper'], id: string) => wrapper.get(`[data-test="part-${id}"]`).element.closest('tr')!

describe('Platform → Health (K-1; proposal health-page, The design 2)', () => {
  it('shows every part with its state, version and last heartbeat, and the line about what is not on it', async () => {
    const { wrapper } = await mounted()
    expect(wrapper.findAll('tbody tr')).toHaveLength(health.parts.length)
    expect(wrapper.get('[data-test="state-kalla_api:kalla-api"]').text()).toBe(HEALTH.states.healthy)
    expect(wrapper.get('[data-test="state-kalla_api:kalla-api-b"]').text()).toBe(HEALTH.states.unhealthy)
    expect(wrapper.get('[data-test="checks-kalla_api:kalla-api-b"]').text()).toBe('config: Unhealthy. The configuration is not confirmed.')
    expect(wrapper.get('[data-test="state-kalla_worker:w1"]').text()).toBe(HEALTH.states.silent)
    expect(rowOf(wrapper, 'kalla_worker:w1').textContent).toContain('5 min ago')
    expect(wrapper.get('[data-test="version-database:postgres"]').text()).toBe('20261219130754_ServiceInstances')
    expect(rowOf(wrapper, 'database:postgres').textContent).toContain('Postgres 17.2')
    expect(wrapper.get('[data-test="part-gateway:gateway"]').text()).toBe('AI gateway')
    expect(rowOf(wrapper, 'dependency:clamav').textContent).toContain('Reported by 1 running worker')
    expect(wrapper.get('[data-test="outside"]').text()).toBe(HEALTH.outside)
  })

  it('flags the version mismatch on each part of the service and names the versions', async () => {
    const { wrapper } = await mounted()
    for (const id of ['kalla_api:kalla-api', 'kalla_api:kalla-api-b']) {
      expect(wrapper.get(`[data-test="mismatch-${id}"]`).text()).toBe(HEALTH.versionMismatch)
      expect(rowOf(wrapper, id).textContent).toContain(HEALTH.versionMismatchHint(['1.0.0', '1.1.0']))
    }
    expect(wrapper.find('[data-test="mismatch-gateway:gateway"]').exists()).toBe(false)
    expect(wrapper.findAll('[data-test="summary-tile-attention"]').map((t) => t.text())).toContain(HEALTH.versionMismatch)
  })

  it('colours only what needs attention: a replaced silent part is grey, a silent one red', async () => {
    const { wrapper } = await mounted()
    expect(wrapper.get('[data-test="state-kalla_worker:w1"]').classes()).toContain('text-danger')
    expect(wrapper.get('[data-test="state-kalla_worker:w0"]').classes()).toContain('text-fg-2')
    expect(rowOf(wrapper, 'kalla_worker:w0').textContent).toContain(HEALTH.replaced)
    expect(wrapper.get('[data-test="state-kalla_api:kalla-api"]').classes()).not.toContain('text-ok')
    expect(wrapper.get('[data-test="state-tool_server:t1"]').classes()).toContain('text-warn')
    const tiles = wrapper.findAll('[data-test="summary-tile-value"]').map((t) => t.text())
    expect(tiles[0]).toBe(HEALTH.needAttention(2, health.parts.length))
  })

  it('lists a part’s instances with their checks and links the tool server to its page', async () => {
    const { wrapper } = await mounted()
    const instances = wrapper.get('[data-test="instances-kalla_api:kalla-api-b"]')
    expect(instances.find('summary').text()).toBe(HEALTH.instancesTitle(1))
    expect(instances.text()).toContain(HEALTH.instanceLine('0000abcd', 'kalla-api-b', '1.1.0'))
    expect(instances.text()).toContain('config: Unhealthy. The configuration is not confirmed.')
    const link = wrapper.findAllComponents(RouterLinkStub).find((l) => l.text() === HEALTH.openToolServer)!
    expect(link.props('to')).toEqual({ name: 'tool-server', params: { id: 't1' } })
    expect(rowOf(wrapper, 'tool_server:t1').textContent).toContain(HEALTH.toolServer({ checked: 'false' }))
  })

  it('says so when a read fails after a good one, and keeps the last answer', async () => {
    vi.useFakeTimers()
    const { wrapper, read } = await mounted()
    expect(wrapper.find('[data-test="stale"]').exists()).toBe(false)
    read.mockRejectedValue(new Error('down'))
    await vi.advanceTimersByTimeAsync(30_000)
    await flushPromises()
    expect(wrapper.get('[data-test="stale"]').text()).toContain('The page could not be read again.')
    expect(wrapper.findAll('tbody tr')).toHaveLength(health.parts.length)
    wrapper.unmount()
  })

  it('says all is working when nothing needs attention, and reads again every 30 seconds', async () => {
    vi.useFakeTimers()
    const calm = { ...health, parts: health.parts.filter((p) => !p.attention).map((p) => ({ ...p, versionMismatch: false })) }
    const { wrapper, read } = await mounted(calm)
    expect(wrapper.findAll('[data-test="summary-tile-value"]')[0]!.text()).toBe(HEALTH.allHealthy)
    expect(wrapper.find('[data-test="summary-tile-attention"]').exists()).toBe(false)
    expect(read).toHaveBeenCalledTimes(1)
    await vi.advanceTimersByTimeAsync(30_000)
    expect(read).toHaveBeenCalledTimes(2)
    wrapper.unmount()
    await vi.advanceTimersByTimeAsync(60_000)
    expect(read).toHaveBeenCalledTimes(2)
  })
})
