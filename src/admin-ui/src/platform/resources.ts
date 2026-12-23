import { http } from '@/api/client'
import type { GatewayContextInfo, OrgSyncStatus } from '@/api/types'
import { formatDateTime, formatNumber, formatRatio } from '@/utils/format'
import { LEVEL_LABEL, PLATFORM, RESIDENCY_LABEL } from '@/utils/labels'
import type { ModelField } from './modelFields'

/**
 * The platform objects with a generic form (admin design §5.8). Each entry names its endpoints as written in the
 * OpenAPI document; the form's fields come from that operation's request schema (schema.ts).
 */

export type Row = Record<string, unknown>

export interface Operation {
  method: 'post' | 'put'
  /** The path as in the OpenAPI document; `{param}` is replaced by the row's key. */
  path: string
}

/**
 * A row's non-CRUD action: one whose request has fields opens the form, any other is sent at once (after `confirm`'s
 * question, when it has one). `path`'s first placeholder is the row's key; a later one names a row member (`{a.b}`).
 */
export interface RowAction extends Operation {
  id: string
  label: string
  /** Whether the row has the action; every row when absent. */
  when?: (row: Row) => boolean
  /** The question asked before an action without fields is sent. */
  confirm?: (row: Row) => string
  /** The body of an action sent at once, whatever fields its request has. */
  body?: (row: Row) => Row
  /** Fields the action's form asks for although its request can do without them. */
  required?: readonly string[]
}

export interface ResourceColumn {
  key: string
  label: string
  /** The cell's value when it is not `row[key]`. */
  value?: (row: Row) => unknown
}

/** A read-only section of the row's drawer: facts as label and value, or a plain list. */
export interface Details {
  title: string
  items?: { label: string; value: string }[]
  lines?: string[]
  /** A sentence under the facts. */
  note?: string
}

/** A page of the gateway's admin where the rows are edited (admin design §2.3). */
export interface GatewayPage {
  /** Appended to the gateway's `admin_url`. */
  path: string
  label: string
}

export type ResourcePanel = 'gateway-context' | 'embedding-profiles' | 'embedding-canary'

export interface PlatformResource {
  id: string
  label: string
  description: string
  /** Extra words search finds the resource by (its section in the platform page's search entry). */
  keywords?: readonly string[]
  icon: string
  /** The GET that lists the rows (an array or a page `{ items }`). */
  list?: string
  key: string
  columns: ResourceColumn[]
  /** Read-only facts about the row, shown above its form (or alone, for a row without an edit). */
  details?: (row: Row) => Details[]
  /** Linked in the page header when the gateway's admin URL is known. */
  gatewayPage?: GatewayPage
  create?: Operation
  /** The create drawer's title ("New site profile"); set with `create`. */
  createTitle?: string
  update?: Operation
  /**
   * The row's changes are commands the worker carries out (their response names a `jobId`): the list follows the job, reads the
   * rows again when it has succeeded and says why when it has not.
   */
  followJobs?: boolean
  /** The row's history in its drawer. */
  history?: 'site-profile'
  /** Whether a row takes `update`; every row when absent. A row that does not opens its details alone. */
  editable?: (row: Row) => boolean
  /** The values an edit starts from; the row itself when absent. */
  load?: (row: Row) => Promise<Row>
  actions?: RowAction[]
  /**
   * The row's DELETE (`{param}` replaced by the row's key, its `version` sent as the query's `version`); the drawer of an
   * existing row then has a Delete button that asks first, adding `deleteNote`.
   */
  remove?: { path: string; deleteNote?: string }
  /** A heading above the list, for a page whose panels come first. */
  listTitle?: string
  /** Panels shown above the list (above the tabs, with `tabs`), in order. */
  panels?: readonly ResourcePanel[]
  /**
   * The page's tabs (admin design §5.10, Models): the list's own tab first, named `list`, then a tab per entry of
   * `others` with its panels. The address names a tab other than the first (`?tab=<id>`).
   */
  tabs?: { label: string; list: string; others: readonly { id: string; label: string; panels: readonly ResourcePanel[] }[] }
  /** Rows the list hides behind *Show test models* (admin design §5.10: the FakeGateway's `fake-*` models). */
  testRow?: (row: Row) => boolean
  /** The row's edit fields that pick a gateway model (#466); the form then loads the mirror with its availability. */
  modelFields?: (row: Row) => readonly ModelField[] | undefined
}

export function urlOf(path: string, row: Row | null, key: string): string {
  if (!row) return path
  let first = true
  return path.replace(/\{([^}]+)\}/g, (_, name: string) => {
    const value = first ? row[key] : name.split('.').reduce<unknown>((v, part) => (v && typeof v === 'object' ? (v as Row)[part] : undefined), row)
    first = false
    return encodeURIComponent(String(value))
  })
}

/** A site profile's open proposal as `GET /api/site-profiles` lists it (admin design §4.5; B-101). */
interface SiteProfileProposal {
  number: number
  createdAt: string
  check: {
    passed: boolean
    largestLoss: number
    emptyPages: number
    boilerplateBefore: number
    boilerplateAfter: number
    pages: { url: string; wordsBefore: number; wordsAfter: number; lost: number }[]
  } | null
  reasons?: string[]
  changes: { field: string; before: string | null; after: string | null }[]
}

/** A proposal's check, the fields it changes and its sample pages (most text lost first), above the profile's form. */
export function siteProfileProposalDetails(row: Row): Details[] {
  const p = row.proposal as SiteProfileProposal | null | undefined
  if (!p) return []
  const S = PLATFORM.siteProfiles
  const check = p.check
  const sections: Details[] = [
    {
      title: S.proposalTitle(p.number),
      items: [
        { label: S.learned, value: formatDateTime(p.createdAt) },
        ...(p.reasons?.length ? [{ label: S.why, value: p.reasons.map((r) => S.reasons[r] ?? r).join('; ') }] : []),
        ...(check
          ? [
              { label: S.check, value: check.passed ? S.passed : S.failed },
              { label: S.largestLoss, value: formatRatio(check.largestLoss) },
              { label: S.emptyPages, value: formatNumber(check.emptyPages) },
              { label: S.boilerplate, value: `${formatRatio(check.boilerplateBefore)} → ${formatRatio(check.boilerplateAfter)}` },
            ]
          : []),
      ],
      note: S.proposalNote,
    },
  ]
  if (p.changes.length > 0) {
    sections.push({ title: S.changes, lines: p.changes.map((c) => S.change(c.field, c.before ?? S.notSet, c.after ?? S.notSet)) })
  }
  if (check && check.pages.length > 0) {
    sections.push({
      title: S.pages,
      lines: [...check.pages].sort((a, b) => b.lost - a.lost).map((page) => S.page(page.url, formatNumber(page.wordsBefore), formatNumber(page.wordsAfter), formatRatio(page.lost))),
    })
  }
  return sections
}

/** The organisation sync's status (`GET /api/organisation/sync`); null when it cannot be read. */
export async function orgSyncStatus(): Promise<OrgSyncStatus | null> {
  try {
    return await http.get<OrgSyncStatus>('/api/organisation/sync')
  } catch {
    return null
  }
}

/**
 * The gateway's last context as the organisation sync holds it in memory, without a gateway call (the same value
 * `GET /api/gateway/status` returns as `gateway`, admin design §4.10); null before the first read or when the status
 * cannot be read.
 */
export async function gatewayContext(): Promise<GatewayContextInfo | null> {
  return (await orgSyncStatus())?.gateway ?? null
}

/**
 * The gateway links' address (admin design §2.3): the status's `adminUrl`, which is the context's `admin_url`, else
 * `Admin:GatewayAdminUrl`; null when neither is set or the status cannot be read. Links are made with `gatewayHref`, which
 * takes only an http(s) address.
 */
export async function gatewayAdminUrl(): Promise<string | null> {
  return (await orgSyncStatus())?.adminUrl ?? null
}

export async function listRows(resource: PlatformResource): Promise<Row[]> {
  const payload = await http.get<Row[] | { items: Row[] }>(resource.list!)
  return Array.isArray(payload) ? payload : payload.items
}

const L = PLATFORM.resources

/** A coded value in its words from `names`; one without a name is shown as written. */
function named(names: Record<string, string>, value: unknown): unknown {
  return typeof value === 'string' ? (names[value] ?? value) : value
}

/** A list of coded values, each in its words. */
function namedList(names: Record<string, string>, value: unknown): unknown {
  return Array.isArray(value) ? value.map((v) => named(names, v)) : named(names, value)
}

export const platformResources: PlatformResource[] = [
  {
    id: 'data-protection',
    ...L.dataProtection,
    icon: 'shield_lock',
    list: '/api/data-protection',
    key: 'classification',
    columns: [
      { key: 'classification', label: PLATFORM.columns.level, value: (row) => named(LEVEL_LABEL, row.classification) },
      { key: 'defaultHistoryMode', label: PLATFORM.columns.historyMode, value: (row) => named(PLATFORM.dataProtection.historyModes, row.defaultHistoryMode) },
      { key: 'retentionDefaultDays', label: PLATFORM.columns.retentionDays },
      { key: 'encryptionRequired', label: PLATFORM.columns.encryption },
    ],
    update: { method: 'put', path: '/api/data-protection/{level}' },
  },
  {
    id: 'site-profiles',
    ...L.siteProfiles,
    icon: 'web',
    list: '/api/site-profiles',
    key: 'id',
    columns: [
      { key: 'host', label: PLATFORM.columns.host },
      { key: 'presetId', label: PLATFORM.columns.preset },
      { key: 'appliedVersion', label: PLATFORM.columns.version },
      // Learned, edited by hand or a preset (connectors design §5.6; B-101).
      { key: 'origin', label: PLATFORM.columns.origin, value: (row) => (row.appliedVersion ? (PLATFORM.siteProfiles.origins[String(row.origin)] ?? row.origin) : PLATFORM.siteProfiles.noVersion) },
      { key: 'appliedAt', label: PLATFORM.columns.appliedAt },
      {
        key: 'proposal',
        label: PLATFORM.columns.proposal,
        value: (row) => ((row.proposal as SiteProfileProposal | null) ? PLATFORM.siteProfiles.proposalCell((row.proposal as SiteProfileProposal).number) : ''),
      },
    ],
    followJobs: true,
    history: 'site-profile',
    // A re-learned version that did not apply itself waits for a platform admin (connectors design §5.6).
    details: siteProfileProposalDetails,
    create: { method: 'post', path: '/api/site-profiles' },
    createTitle: L.siteProfiles.createTitle,
    update: { method: 'put', path: '/api/site-profiles/{id}' },
    // An edit is a new version on top of the applied one (admin design §4.5): the version's profile, the number as base.
    // A host whose first learning failed has none: the form starts empty and its first version has no base.
    load: async (row) => {
      if (!row.appliedVersion) return { presetId: row.presetId, version: null }
      const applied = await http.get<Row>(`/api/site-profiles/${String(row.id)}/versions/${String(row.appliedVersion)}`)
      return { presetId: row.presetId, profile: applied.profile, version: row.appliedVersion }
    },
    actions: [
      {
        id: 'approve',
        label: PLATFORM.siteProfiles.approve,
        method: 'post',
        path: '/api/site-profiles/{id}/versions/{proposal.number}/approve',
        when: (row) => !!row.proposal,
        confirm: (row) => PLATFORM.siteProfiles.approveConfirm(String(row.host), (row.proposal as SiteProfileProposal).number),
      },
      {
        id: 'reject',
        label: PLATFORM.siteProfiles.reject,
        method: 'post',
        path: '/api/site-profiles/{id}/versions/{proposal.number}/reject',
        when: (row) => !!row.proposal,
        confirm: (row) => PLATFORM.siteProfiles.rejectConfirm((row.proposal as SiteProfileProposal).number),
      },
      {
        // One click: the version applied before the current one, sent as the one the question named, with the
        // applied version seen, so another admin's change is a conflict.
        id: 'restore-previous',
        label: PLATFORM.siteProfiles.restorePrevious,
        method: 'post',
        path: '/api/site-profiles/{id}/rollback',
        when: (row) => !!row.appliedVersion && !!row.previousVersion,
        confirm: (row) => PLATFORM.siteProfiles.restorePreviousConfirm(
          String(row.host), Number(row.previousVersion), Number(row.appliedVersion), (row.proposal as SiteProfileProposal | null)?.number ?? null,
        ),
        body: (row) => ({ toVersion: row.previousVersion, version: row.appliedVersion }),
      },
      {
        // An older one, by its number. Without a number the request means the previous version, so the form asks for it.
        id: 'rollback', label: PLATFORM.actions.rollback, method: 'post', path: '/api/site-profiles/{id}/rollback', when: (row) => !!row.appliedVersion,
        required: ['toVersion'],
      },
    ],
  },
  {
    // Assistant templates (admin design §4.5, B-54): a section of the Settings page, under Chat and answers.
    id: 'assistant-templates',
    ...L.assistantTemplates,
    icon: 'library_books',
    list: '/api/assistant-templates',
    key: 'id',
    columns: [
      { key: 'name', label: PLATFORM.columns.name },
      { key: 'description', label: PLATFORM.fields.description! },
      { key: 'isActive', label: PLATFORM.columns.enabled },
    ],
    create: { method: 'post', path: '/api/assistant-templates' },
    createTitle: L.assistantTemplates.createTitle,
    update: { method: 'put', path: '/api/assistant-templates/{id}' },
    remove: { path: '/api/assistant-templates/{id}', deleteNote: L.assistantTemplates.deleteNote },
  },
  {
    id: 'gateway-models',
    ...L.gatewayModels,
    icon: 'hub',
    list: '/api/gateway/models',
    key: 'name',
    columns: [
      { key: 'name', label: PLATFORM.columns.name },
      { key: 'kind', label: PLATFORM.columns.kind, value: (row) => named(PLATFORM.gatewayModels.kinds, row.kind) },
      { key: 'residencies', label: PLATFORM.columns.residencies, value: (row) => namedList(RESIDENCY_LABEL, row.residencies) },
      { key: 'source', label: PLATFORM.columns.source, value: (row) => named(PLATFORM.gatewayModels.sources, row.source) },
      { key: 'contextWindow', label: PLATFORM.fields.contextWindow! },
      { key: 'maxOutputTokens', label: PLATFORM.fields.maxOutputTokens! },
      { key: 'limitsSource', label: PLATFORM.gatewayModels.limitsSource, value: (row) => PLATFORM.gatewayModels.limitsSources[String(row.limitsSource)] },
    ],
    // A row's limits (Decisions "Answer length from the model", admin design §4.10): set here until the gateway's catalogue
    // sends them; from then on they are read-only, and the API refuses a write (platform_rule limits_from_gateway).
    update: { method: 'put', path: '/api/gateway/models/{name}' },
    editable: (row) => row.limitsSource !== 'catalog',
    details: (row) =>
      row.limitsSource === 'catalog'
        ? [
            {
              title: PLATFORM.gatewayModels.limits,
              items: [
                { label: PLATFORM.fields.contextWindow!, value: formatNumber(row.contextWindow as number | null) },
                { label: PLATFORM.fields.maxOutputTokens!, value: formatNumber(row.maxOutputTokens as number | null) },
              ],
              note: PLATFORM.gatewayModels.limitsFromGateway,
            },
          ]
        : [],
    // Admin design §5.10: the gateway's version and features in a small card on top, then Models (first) and Embedding.
    panels: ['gateway-context'],
    tabs: {
      label: PLATFORM.gatewayModels.tabs.label,
      list: PLATFORM.gatewayModels.tabs.models,
      others: [{ id: 'embedding', label: PLATFORM.gatewayModels.tabs.embedding, panels: ['embedding-profiles', 'embedding-canary'] }],
    },
    testRow: (row) => String(row.name).startsWith('fake-'),
  },
]

export async function rowsOf(resource: PlatformResource): Promise<Row[]> {
  return listRows(resource)
}

export function resourceById(id: string): PlatformResource | undefined {
  return platformResources.find((r) => r.id === id)
}
