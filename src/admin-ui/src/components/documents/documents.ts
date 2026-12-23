import type { RouteLocationRaw } from 'vue-router'
import type { DocumentAttachment, ParseObservation } from '@/api/types'
import { formatRatio } from '@/utils/format'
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

const QUALITY = DOCUMENT.parseQuality
const SHARE = 'strategy.'

/**
 * A strategy in words (processing §3.4): a page's method, or how a whole file, a text file or a web page was read. An
 * unknown one is shown as the parser names it. Tolerates a string cut short, as older observations hold.
 */
export function methodText(strategy: string | null): string {
  if (!strategy || strategy === 'unknown') return QUALITY.unknownMethod
  const page = QUALITY.pageMethods[strategy]
  if (page) return page
  if (strategy.startsWith('parse=html(profile=')) return QUALITY.webPageProfile(/@(\d+)\)$/.exec(strategy)?.[1])
  if (strategy.startsWith('parse=html')) return QUALITY.webPage
  if (strategy.startsWith('parse=text')) return QUALITY.text
  if (strategy.startsWith('parse=csv')) return QUALITY.csv
  if (strategy.startsWith('parse=auto')) return QUALITY.wholeFile
  return strategy
}

/** An observation's methods: each page method with its share, largest first, or the one way the whole document was read. */
export function methodLines(o: Pick<ParseObservation, 'strategy' | 'metrics'>): string[] {
  const pages = Object.entries(o.metrics)
    .filter(([key]) => key.startsWith(SHARE) && QUALITY.pageMethods[key.slice(SHARE.length)])
    .sort(([a, x], [b, y]) => y - x || a.localeCompare(b))
  return pages.length ? pages.map(([key, share]) => QUALITY.share(methodText(key.slice(SHARE.length)), formatRatio(share))) : [methodText(o.strategy)]
}

/** The applied parse rule in words, with a built-in rule's version: `Minutes (protokoll@1)`. */
export function ruleText(rule: string): string {
  const label = QUALITY.rules[rule.split('@')[0]!]
  return label ? `${label} (${rule})` : QUALITY.adminRule
}
