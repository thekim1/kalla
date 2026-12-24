import type { RouteLocationRaw } from 'vue-router'
import type { AttentionItem } from '@/api/types'

// Where each Needs-attention item (admin design §5.5.1, B-59) is dealt with.

const SETTINGS_SECTION: Record<string, string> = {
  'Settings.EvaluationModel': 'evaluation',
  'Settings.EvaluationJudgeModel': 'evaluation',
  'Settings.Chat.CondenseModel': 'chat',
  'Settings.Retrieval.rerankModel': 'retrieval',
  'Settings.Retrieval.gatewayRerankModel': 'retrieval',
}

/** Where the item is dealt with; null when no page of the admin UI is (a worker update). */
export function attentionLink(item: AttentionItem): RouteLocationRaw | null {
  const d = item.details
  switch (item.kind) {
    case 'deletion_waiting':
    case 'run_degraded':
    case 'source_failing':
      return d.runId ? { name: 'run', params: { id: d.runId } } : null
    case 'source_incomplete':
    case 'closed_waiting':
    case 'closed_ending':
    case 'closed_ended':
    case 'host_reserved':
      return item.objectId ? { name: 'source', params: { id: item.objectId } } : null
    case 'evaluation_worse':
    case 'recall_below_median':
      return item.objectId ? { name: 'collection', params: { id: item.objectId }, query: { tab: 'quality' } } : null
    case 'personal_data_public':
      return item.objectId ? { name: 'collection', params: { id: item.objectId }, query: { tab: 'documents', pii: 'flagged' } } : null
    case 'assistant_unused':
      return item.objectId ? { name: 'assistant', params: { id: item.objectId } } : null
    case 'assistant_tests_worse':
      return item.objectId ? { name: 'assistant', params: { id: item.objectId }, query: { tab: 'quality' } } : null
    case 'answers_below_median':
      // Last night's answer evaluation is on Quality (§5.5.4).
      return item.objectId ? { name: 'assistant', params: { id: item.objectId }, query: { tab: 'quality' } } : null
    case 'document_downvoted':
      // The knowledge base's Overview, where its Feedback on documents card is (§8.8).
      return item.objectId ? { name: 'collection', params: { id: item.objectId }, query: { tab: 'overview' } } : null
    case 'gateway_key':
      if (!item.objectId) return null
      return item.objectType === 'assistant' ? { name: 'assistant', params: { id: item.objectId } } : { name: 'collection', params: { id: item.objectId } }
    case 'feedback_import_failing':
      return { name: 'feedback' }
    case 'sync_failing':
      return item.objectName === 'models' ? { name: 'platform-models' } : { name: 'organisation' }
    case 'platform_model':
      return { name: 'platform-settings', params: { section: SETTINGS_SECTION[item.objectName] ?? 'evaluation' } }
    case 'tool_drift':
    case 'tool_approvals':
      // The tool server's page, where the definitions are reviewed and approved (B-98).
      return item.objectId ? { name: 'tool-server', params: { id: item.objectId } } : null
    case 'platform_health':
      // Platform → Health, where each part's checks and instances are (K-1).
      return { name: 'platform-health' }
    case 'site_profile_proposal':
      // The site profiles under Settings, where the proposal is approved or rejected (B-101).
      return { name: 'platform-settings', params: { section: 'site-profiles' } }
    case 'backup_status_stale':
    case 'backup_stanza':
    case 'backup_wal_behind':
    case 'backup_old':
      // Dealt with on the host (docs/backup-and-restore.md, deploy/doctor.sh), not in the admin UI.
      return null
    default:
      return null
  }
}
