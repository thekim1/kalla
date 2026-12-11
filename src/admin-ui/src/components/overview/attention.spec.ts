import { describe, expect, it } from 'vitest'
import type { AttentionItem } from '@/api/types'
import { ATTENTION } from '@/utils/labels'
import { attentionLink } from './attention'

describe('the downvoted-document attention item (admin design §5.5.1, §8.8, B-66)', () => {
  const item: AttentionItem = {
    kind: 'document_downvoted', objectType: 'collection', objectId: 'c1', objectName: 'Bygglov', departmentId: 'd1', since: null,
    details: { documentId: 'doc1', documentTitle: 'Altan och uteplats', downvotes: '3', days: '7' },
  }

  it('names the document, its knowledge base and the downvotes, and opens the knowledge base\'s Overview', () => {
    expect(ATTENTION.kinds.document_downvoted!(item.details, item.objectName)).toBe('Cited in 3 downvoted answers in the last 7 days: Altan och uteplats in Bygglov')
    expect(attentionLink(item)).toEqual({ name: 'collection', params: { id: 'c1' }, query: { tab: 'overview' } })
  })
})

describe('the evaluation items\' links (admin design §5.5.1, §5.5.2; #1049)', () => {
  const item = (kind: string): AttentionItem => ({ kind, objectType: 'collection', objectId: 'c1', objectName: 'Bygglov', departmentId: 'd1', since: null, details: {} })

  it('opens the knowledge base\'s Quality tab for a worse or below-median evaluation', () => {
    for (const kind of ['evaluation_worse', 'recall_below_median']) {
      expect(attentionLink(item(kind))).toEqual({ name: 'collection', params: { id: 'c1' }, query: { tab: 'quality' } })
    }
  })
})

describe('the tool items (admin design §5.5.1 "Tool drift and pending approvals"; B-98)', () => {
  const item = (kind: string, details: Record<string, string>): AttentionItem => ({
    kind, objectType: 'tool_server', objectId: 's1', objectName: 'Kommunens verktyg', departmentId: 'd1', since: null, details,
  })

  it('says which tool drifted or which definitions wait, and opens the tool server', () => {
    const drift = item('tool_drift', { tool: 'calculate_fee', state: 'disabled-changed' })
    expect(ATTENTION.kinds.tool_drift!(drift.details, drift.objectName)).toBe(
      'The tool calculate_fee of Kommunens verktyg changed its definition unexpectedly and is turned off until two people approve it again',
    )
    expect(ATTENTION.kinds.tool_drift!({ tool: 'calculate_fee', state: 'removed' }, 'Kommunens verktyg')).toBe(
      'The tool calculate_fee is no longer listed by Kommunens verktyg, so it is turned off',
    )
    const approvals = item('tool_approvals', { definitions: '2', tools: 'calculate_fee, list_fee_types' })
    expect(ATTENTION.kinds.tool_approvals!(approvals.details, approvals.objectName)).toBe(
      '2 tool definitions wait for your approval on Kommunens verktyg: calculate_fee, list_fee_types',
    )
    for (const i of [drift, approvals]) expect(attentionLink(i)).toEqual({ name: 'tool-server', params: { id: 's1' } })
  })
})

describe('the site-profile proposal item (admin design §5.5.1; B-101)', () => {
  const item: AttentionItem = {
    kind: 'site_profile_proposal', objectType: 'site_profile', objectId: 'sp1', objectName: 'www.umea.se', departmentId: null, since: null,
    details: { level: 'public', version: '3' },
  }

  it('names the host and the version, and opens the site profiles under Settings', () => {
    expect(ATTENTION.kinds.site_profile_proposal!(item.details, item.objectName)).toBe(
      'A newly learned site profile for www.umea.se failed its check and waits for your decision (version 3)',
    )
    expect(attentionLink(item)).toEqual({ name: 'platform-settings', params: { section: 'site-profiles' } })
  })
})
