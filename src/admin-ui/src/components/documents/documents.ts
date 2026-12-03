import type { RouteLocationRaw } from 'vue-router'
import type { DocumentAttachment } from '@/api/types'
import type { Tone } from '@/utils/labels'
import { DOCUMENT, RUN_OUTCOME_LABEL } from '@/utils/labels'

// Helpers of a document's page and an e-mail's attachments (B-104; connectors design §10).

/** The query key of the Documents tab that opens a document's page over it. */
export const DOCUMENT_QUERY = 'document'

/** A document's page: the knowledge base's Documents tab with the document's panel open. */
export const documentRoute = (collectionId: string, documentId: string): RouteLocationRaw => ({
  name: 'collection', params: { id: collectionId }, query: { tab: 'documents', [DOCUMENT_QUERY]: documentId },
})

/** An attachment's outcome in words: its newest run item's, or Processing while its first fetch waits. */
export const outcomeText = (a: Pick<DocumentAttachment, 'outcome'>): string =>
  a.outcome === null ? DOCUMENT.processing : (RUN_OUTCOME_LABEL[a.outcome] ?? a.outcome)

const DONE = new Set(['added', 'updated', 'unchanged'])
const WARN = new Set(['skipped', 'degraded', 'superseded'])

export const outcomeTone = (a: Pick<DocumentAttachment, 'outcome'>): Tone =>
  a.outcome === null ? 'neutral' : DONE.has(a.outcome) ? 'ok' : WARN.has(a.outcome) ? 'warn' : 'danger'

/** An attachment's name: its sanitised file name, else its place in the e-mail. */
export const attachmentName = (a: Pick<DocumentAttachment, 'displayName' | 'ordinal'>): string => a.displayName ?? `#${a.ordinal}`
