import { afterEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import { api } from '@/api'
import type { Assistant, AttentionItem } from '@/api/types'
import { useUiStore } from '@/stores/ui'
import { signedInAs } from '@/test/helpers'
import { ATTENTION } from '@/utils/labels'
import { attentionLink } from './attention'
import NeedsAttention from './NeedsAttention.vue'

const unused: AttentionItem = {
  kind: 'assistant_unused', objectType: 'assistant', objectId: 'a1', objectName: 'Bygglovsguiden', departmentId: 'd1', since: '2026-07-01T00:00:00Z',
  details: { days: '90', lastUsed: '2026-07-01' },
}

function setup(roles: string[]) {
  signedInAs(...roles)
  vi.spyOn(api.assistants, 'get').mockResolvedValue({ id: 'a1', version: '42' } as Assistant)
  return mount(NeedsAttention, { props: { items: [unused] }, attachTo: document.body, global: { stubs: { RouterLink: RouterLinkStub } } })
}

afterEach(() => {
  vi.restoreAllMocks()
  document.body.innerHTML = ''
})

describe('the unused-assistant attention item (admin design §5.5.1, B-68)', () => {
  it('says how long and when it was last asked, and opens the assistant', () => {
    expect(ATTENTION.kinds.assistant_unused!({ days: '90', lastUsed: '1 Jul 2026' }, 'Bygglovsguiden')).toBe('No questions in 90 days: Bygglovsguiden, last asked 1 Jul 2026')
    expect(ATTENTION.kinds.assistant_unused!({ days: '90' }, 'Bygglovsguiden')).toBe('No questions in 90 days: Bygglovsguiden, never asked')
    expect(attentionLink(unused)).toEqual({ name: 'assistant', params: { id: 'a1' } })
  })

  it('keeps it with the assistant\'s version, says so and asks Home to read the list again', async () => {
    const wrapper = setup(['rag-editor'])
    const keep = vi.spyOn(api.assistants, 'keep').mockResolvedValue({} as Assistant)
    expect(wrapper.get('[data-test=attention-item]').text()).toContain('last asked 1 Jul 2026')
    expect(wrapper.get('[data-test=attention-keep]').attributes('aria-label')).toBe(ATTENTION.keepFor('Bygglovsguiden'))
    await wrapper.get('[data-test=attention-keep]').trigger('click')
    await flushPromises()
    expect(keep).toHaveBeenCalledWith('a1', '42')
    expect(useUiStore().toasts.at(-1)?.message).toBe(ATTENTION.kept('Bygglovsguiden'))
    expect(wrapper.emitted('changed')).toHaveLength(1)
  })

  it('archives it only after the confirmation', async () => {
    const wrapper = setup(['rag-editor'])
    const archive = vi.spyOn(api.assistants, 'archive').mockResolvedValue({} as Assistant)
    await wrapper.get('[data-test=attention-archive]').trigger('click')
    expect(archive).not.toHaveBeenCalled()
    document.querySelector<HTMLButtonElement>('[data-test=confirm]')!.click()
    await flushPromises()
    expect(archive).toHaveBeenCalledWith('a1', '42')
    expect(wrapper.emitted('changed')).toHaveLength(1)
  })

  it('offers neither to a reader', () => {
    const wrapper = setup(['rag-viewer'])
    expect(wrapper.find('[data-test=attention-keep]').exists()).toBe(false)
    expect(wrapper.find('[data-test=attention-archive]').exists()).toBe(false)
    expect(wrapper.find('[data-test=attention-link]').exists()).toBe(true)
  })
})

describe('the backup items (admin design §5.5.1, #1134)', () => {
  const backup = (kind: string, details: Record<string, string>): AttentionItem => ({
    kind, objectType: 'backup', objectId: null, objectName: 'ragdb', departmentId: null, since: null, details,
  })

  it('says what is wrong for each kind, with no link (dealt with on the host)', () => {
    const k = ATTENTION.kinds
    expect(k.backup_status_stale!({}, 'ragdb')).toBe('The backup status can’t be read. Check that rag-backup-status.timer runs on the host.')
    expect(k.backup_stanza!({ status: '99' }, 'ragdb')).toBe('Backups: there is no pgBackRest stanza, or the backup target can’t be reached')
    expect(k.backup_stanza!({ status: '1' }, 'ragdb')).toBe('Backups: pgBackRest reports status 1 for the stanza')
    expect(k.backup_wal_behind!({ minutes: '12' }, 'ragdb')).toBe('Backups: the WAL archive is 12 minutes behind (at most 5 allowed)')
    expect(k.backup_wal_behind!({ minutes: '12', readySegments: '7' }, 'ragdb')).toBe('Backups: the WAL archive is 12 minutes behind (at most 5 allowed), 7 segments waiting')
    expect(k.backup_wal_behind!({ readySegments: '7' }, 'ragdb')).toBe('Backups: 7 WAL segments are waiting to be archived')
    expect(k.backup_old!({ noFull: 'true' }, 'ragdb')).toBe('Backups: there is no full backup of the database')
    for (const kind of ['backup_status_stale', 'backup_stanza', 'backup_wal_behind', 'backup_old']) expect(attentionLink(backup(kind, {}))).toBeNull()
  })

  it('shows the times as a date and time', () => {
    const wrapper = mount(NeedsAttention, {
      props: { items: [backup('backup_status_stale', { statusAt: '2026-11-29T11:50:00Z' }), backup('backup_old', { newestAt: '2026-11-28T09:59:00Z', hours: '26' })] },
      global: { stubs: { RouterLink: RouterLinkStub } },
    })
    const rows = wrapper.findAll('[data-test=attention-item]')
    expect(rows[0]!.text()).toContain('The backup status hasn’t been updated since 29 Nov 2026, 12:50.')
    expect(rows[1]!.text()).toContain('Backups: no backup in the last 26 hours, the newest is from 28 Nov 2026, 10:59')
    expect(wrapper.find('[data-test=attention-link]').exists()).toBe(false)
  })
})

describe('the platform health item (K-1; proposal health-page, The design 3)', () => {
  const health = (details: Record<string, string>, name = 'kalla-worker'): AttentionItem => ({
    kind: 'platform_health', objectType: 'health', objectId: null, objectName: name, departmentId: null, since: '2026-12-19T10:00:00Z', details,
  })

  it('names the silent or unhealthy part, or counts them, and links to Platform → Health', () => {
    const k = ATTENTION.kinds
    expect(k.platform_health!({ parts: '1', state: 'silent', names: 'kalla-worker' }, 'kalla-worker')).toBe('kalla-worker has sent no heartbeat for 2 minutes')
    expect(k.platform_health!({ parts: '1', state: 'unhealthy', names: 'clamav' }, 'clamav')).toBe('clamav is unhealthy')
    expect(k.platform_health!({ parts: '2', state: 'unhealthy', names: 'kalla-api (kalla-api-b), kalla-worker' }, 'kalla-api (kalla-api-b)'))
      .toBe('2 parts of the platform are unhealthy or silent: kalla-api (kalla-api-b), kalla-worker')
    expect(attentionLink(health({ parts: '1', state: 'silent' }))).toEqual({ name: 'platform-health' })
  })

  it('shows the item on Home with a link to the page', () => {
    const wrapper = mount(NeedsAttention, {
      props: { items: [health({ parts: '1', state: 'silent', names: 'kalla-worker' })] },
      global: { stubs: { RouterLink: RouterLinkStub } },
    })
    expect(wrapper.get('[data-test=attention-item]').text()).toContain('kalla-worker has sent no heartbeat for 2 minutes')
    expect(wrapper.getComponent(RouterLinkStub).props('to')).toEqual({ name: 'platform-health' })
  })
})
