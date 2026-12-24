import { buildUrl, http, postLogout, request } from './client'
import { postStream, type StreamEvent } from './stream'
import type {
  AdminAssistantActionResult,
  AdminAssistantCapabilities,
  AdminAssistantChatRequest,
  AdminAssistantDecision,
  AdminAssistantSettings,
  AdminAssistantSettingsRequest,
  KeyBudget,
  KeyUsage,
  CostQuery,
  CostReport,
  CostReportQuery,
  AssistantCosts,
  ObjectCosts,
  CollectionLink,
  CollectionUpdate,
  AssistantUpdate,
  CollectionRead,
  CollectionView,
  DepartmentMap,
  SharingLevel,
  Topic,
  Assistant,
  AssistantCopyRequest,
  AssistantCopyResult,
  AssistantCreate,
  AssistantTemplate,
  AssistantDraft,
  AssistantSummary,
  AssistantTestResult,
  AssistantVersion,
  AssistantVersionSummary,
  VersionDiff,
  TestQuestion,
  TestQuestionRequest,
  TestRunReport,
  AnswerEvaluation,
  ContentGapReport,
  DocumentFeedbackReport,
  TestRunSummary,
  BffUser,
  OpenWebUiCompleteRequest,
  OpenWebUiSaved,
  OpenWebUiTest,
  OpenWebUiTestRequest,
  SetupCompleteRequest,
  SetupSessionStarted,
  SetupState,
  SetupTestStarted,
  SetupValuesRequest,
  ApiKey,
  Client,
  ClientConnection,
  ClientCreated,
  ClientRequest,
  ClientSummary,
  KeyCreated,
  KeyCreateRequest,
  KeyRequest,
  KeyRotated,
  KeyRotationMode,
  GatewayKeyList,
  GatewayKeysByDepartment,
  GatewayModel,
  GeneralKnowledge,
  AccessExplanation,
  AuditDetail,
  AuditOriginFilter,
  ExplainAccessRequest,
  FeedbackItem,
  FeedbackSummary,
  AuditSummary,
  ClosedAnswers,
  Collection,
  CollectionAudienceEntry,
  CollectionSetup,
  Overview,
  PlatformHealth,
  CollectionCreate,
  CollectionSummary,
  Department,
  DataProtectionPolicy,
  DocumentSummary,
  KeysetPage,
  OrgSyncResult,
  Job,
  Level,
  OrgSyncStatus,
  Page,
  EvaluationOverview,
  EvaluationTrendRun,
  EvaluationQuestion,
  EvaluationQuestionInput,
  EvaluationResult,
  EvaluationRun,
  GenerationForecast,
  DocumentChunks,
  DocumentDetail,
  FileSort,
  FileStateFilter,
  Pipeline,
  Publication,
  PublicationStarted,
  TemplateDetail,
  HandbookIndex,
  HelpSearchResult,
  PipelineSummary,
  PreviewOutput,
  PiiFalsePositives,
  PiiReport,
  PiiVerdict,
  Run,
  RunItem,
  RunSummary,
  MoveImpact,
  MoveRequest,
  Source,
  SourceCreate,
  DeletionProposalPage,
  HeldDocument,
  QuarantinedFile,
  UploadBatch,
  UploadedFile,
  UploadFile,
  UploadSummary,
  SourceApprovalReview,
  SourceApprove,
  SourceImpact,
  SourceUpdate,
  SourceListItem,
  SourceTopicSuggestions,
  TopicRulePreview,
  PathRuleJson,
  SyncStarted,
  Skill,
  SkillCreate,
  SkillDraft,
  SkillDraftRequest,
  SkillLink,
  SkillShare,
  SkillSummary,
  SkillValidation,
  SkillVersion,
  SkillVersionSummary,
  AgentLimits,
  DriftCheckResult,
  ToolApproverKind,
  ToolDefinition,
  ToolGrants,
  ToolObservation,
  ToolPreRegistration,
  ToolServer,
  ToolServerRequest,
  ToolServerSummary,
  ToolServerTest,
  ToolSummary,
  ToolWithdrawal,
  SkillGateEstimate,
  SkillGateReport,
} from './types'
import { handbookFileUrl } from '@/utils/help'
import { encodeFileName } from '@/utils/uploads'

/** The admin API, one function per endpoint (adapted from the gateway's api/index.ts). */
export const api = {
  bff: {
    user: () => http.get<BffUser>('/bff/user'),
    logout: () => postLogout(),
    extendSession: () => http.post<{ sessionExpiresAt: string; sessionLimitAt: string | null }>('/bff/session/extend'),
    loginUrl: (returnUrl: string) => buildUrl('/bff/login', { returnUrl }),
  },
  /**
   * Setup mode (identity design §19, "Setup API"): 404 while setup is closed; a 401 is the setup session's, never the admin
   * session's. The code and a secret go only in the body.
   */
  setup: {
    session: (code: string) => request<SetupSessionStarted>('POST', '/bff/setup/session', { body: { code }, ownSession: true }),
    state: () => request<SetupState>('GET', '/bff/setup/state', { ownSession: true }),
    test: (body: SetupValuesRequest) => request<SetupTestStarted>('POST', '/bff/setup/test', { body, ownSession: true }),
    complete: (body: SetupCompleteRequest) => request<{ signInUrl: string }>('POST', '/bff/setup/complete', { body, ownSession: true }),
    /** Open WebUI's check: the back channel only, answered at once (no window, no polling). */
    testOpenWebUi: (body: OpenWebUiTestRequest) => request<OpenWebUiTest>('POST', '/bff/setup/test', { body, ownSession: true }),
    /** Saves Open WebUI's checked values; setup stays open. */
    completeOpenWebUi: (body: OpenWebUiCompleteRequest) => request<OpenWebUiSaved>('POST', '/bff/setup/complete', { body, ownSession: true }),
  },
  organisation: {
    departments: () => http.get<Department[]>('/api/organisation/departments'),
    syncStatus: () => http.get<OrgSyncStatus>('/api/organisation/sync'),
    sync: () => http.post<OrgSyncResult>('/api/organisation/sync'),
    departmentNames: () => http.get<{ id: string; name: string }[]>('/api/organisation/departments/names'),
    map: (id: string) => http.get<DepartmentMap>(`/api/organisation/departments/${id}/map`),
  },
  collections: {
    /** `departmentId`: the views relative to that department (one of the caller's), as the assistant's knowledge base picker needs. */
    list: (query: { q?: string; page?: number; pageSize?: number; view?: CollectionView; departmentId?: string } = {}) =>
      http.get<Page<CollectionSummary>>('/api/collections', query),
    get: (id: string) => http.get<CollectionRead>(`/api/collections/${id}`),
    topics: (id: string) => http.get<{ collectionId: string; topics: Topic[] }>(`/api/collections/${id}/topics`),
    /** Owning department only (404 for a department it is shared with); `under` needs `sourceId`. */
    topicSuggestions: (id: string, query: { sourceId?: string; under?: string } = {}) =>
      http.get<{ collectionId: string; sources: SourceTopicSuggestions[] }>(buildUrl(`/api/collections/${id}/topic-suggestions`, query)),
    /** EditPipelines of the owning department; an invalid rule is a 400 on `rule` (V24). Nothing is saved. */
    previewTopicRule: (id: string, body: { sourceId: string; rule: PathRuleJson }, signal?: AbortSignal) =>
      request<TopicRulePreview>('POST', `/api/collections/${id}/topic-rules/preview`, { body, signal }),
    sharing: (id: string, body: { sharedWith: SharingLevel; departmentIds: string[]; version: string }) =>
      http.put<Collection>(`/api/collections/${id}/sharing`, body),
    audiences: (id: string, body: { audiences: CollectionAudienceEntry[]; version: string }) =>
      http.put<Collection>(`/api/collections/${id}/audiences`, body),
    create: (body: CollectionCreate) => http.post<Collection>('/api/collections', body),
    publish: (id: string, version: string) => http.post<Collection>(`/api/collections/${id}/publish`, { version }),
    update: (id: string, body: CollectionUpdate) => http.put<Collection>(`/api/collections/${id}`, body),
    /** #811: what moving it to another department does (platform admins). */
    moveImpact: (id: string, body: MoveRequest) => http.post<MoveImpact>(`/api/collections/${id}/move/impact`, body),
    move: (id: string, body: MoveRequest) => http.post<Collection>(`/api/collections/${id}/move`, body),
    sources: (id: string) => http.get<SourceListItem[]>(`/api/collections/${id}/sources`),
    evaluation: (id: string) => http.get<EvaluationOverview>(`/api/collections/${id}/evaluation`),
    /** The trend chart's runs (admin design §7.1, B-69). */
    evaluationTrend: (id: string) => http.get<{ runs: EvaluationTrendRun[] }>(`/api/collections/${id}/evaluation/trend`),
    retrievalSettings: (id: string, settings: Record<string, unknown>, version: string) =>
      http.put<Collection>(`/api/collections/${id}/retrieval-settings`, { settings, version }),
    setup: (id: string) => http.get<CollectionSetup>(`/api/collections/${id}/setup`),
    /** Let MCP clients search a knowledge base with a website that isn't open to everyone, or stop them (platform admins). */
    mcp: (id: string, body: { allowed: boolean; version: string }) => http.put<Collection>(`/api/collections/${id}/mcp`, body),
    addSource: (id: string, body: SourceCreate) => http.post<Source>(`/api/collections/${id}/sources`, body),
    /** Refused with `collection_in_use` while an assistant links it or it has a source (admin design §4.5). */
    remove: (id: string, version: string) => http.del(`/api/collections/${id}?version=${encodeURIComponent(version)}`),
  },
  sources: {
    get: (id: string) => http.get<Source>(`/api/sources/${id}`),
    remove: (id: string, version: string) => http.del(`/api/sources/${id}?version=${encodeURIComponent(version)}`),
    sync: (id: string) => http.post<SyncStarted>(`/api/sources/${id}/sync`),
    /** Mark its website as not open to everyone; it can't be taken back. */
    close: (id: string, body: { closed: ClosedAnswers; version: string }) => http.post<Source>(`/api/sources/${id}/close`, body),
    /** What an approval of its website would cover, and the sources that would stop fetching it (platform administrators). */
    approval: (id: string) => http.get<SourceApprovalReview>(`/api/sources/${id}/approval`),
    approve: (id: string, body: SourceApprove) => http.post<Source>(`/api/sources/${id}/approval`, body),
    /** The approval ends now: the fetching stops, and the pages leave the answers after 90 days or, with `withhold`, at once. */
    endApproval: (id: string, version: string, withhold: boolean) => http.post<Source>(`/api/sources/${id}/approval/end`, { version, withhold }),
    /** The pages leave the answers now, for a source without an approval in force; a new approval brings them back. */
    withhold: (id: string, version: string) => http.post<Source>(`/api/sources/${id}/approval/withhold`, { version }),
    /** Stop scheduled runs (admin design §5.5.3); the source as saved. */
    pause: (id: string, version: string) => http.post<Source>(`/api/sources/${id}/pause`, { version }),
    /** Run on schedule again. */
    resume: (id: string, version: string) => http.post<Source>(`/api/sources/${id}/resume`, { version }),
    retryFailed: (id: string) => http.post<SyncStarted>(`/api/sources/${id}/retry-failed`),
    impact: (id: string, body: { settings: Record<string, unknown>; classification?: Level }) => http.post<SourceImpact>(`/api/sources/${id}/impact`, body),
    update: (id: string, body: SourceUpdate) => http.put<Source>(`/api/sources/${id}`, body),
    runs: (id: string, after?: string) => http.get<KeysetPage<RunSummary>>(`/api/sources/${id}/runs`, { after, limit: 20 }),
    held: (id: string, after?: string) => http.get<KeysetPage<HeldDocument>>(`/api/sources/${id}/held`, { after, limit: 50 }),
    releaseHeld: (id: string) => http.post<{ jobId: string }>(`/api/sources/${id}/held/release`),
    /** `q`: part of the path; `after`: the opaque cursor of the previous page's `next` (admin design §4.5, §5.5.7). */
    files: (id: string, query: { deleted?: boolean; q?: string; state?: FileStateFilter; sort?: FileSort; after?: string; limit?: number } = {}) =>
      http.get<KeysetPage<UploadFile>>(`/api/sources/${id}/files`, query),
    filesSummary: (id: string) => http.get<UploadSummary>(`/api/sources/${id}/files/summary`),
    quarantine: (id: string, after?: string) => http.get<KeysetPage<QuarantinedFile>>(`/api/sources/${id}/quarantine`, { after, limit: 50 }),
    uploadBatch: (id: string) => http.post<UploadBatch>(`/api/sources/${id}/upload-batches`),
    /** Deleted files back within the 14-day grace (platform admin; connectors §9.3): a batch that re-adds the slots. */
    restoreFiles: (id: string, uploadIds: string[]) =>
      http.post<{ batchId: string; jobId: string; entries: number }>(`/api/sources/${id}/files/restore`, { uploadIds }),
    piiReport: (id: string, notReviewed = false) => http.get<PiiReport>(`/api/sources/${id}/pii-report${notReviewed ? '?notReviewed=true' : ''}`),
    preflight: (body: { collectionId: string; sourceId?: string; type: string; settings: Record<string, unknown> }) =>
      http.post<{ jobId: string }>('/api/sources/preflight', body),
  },
  uploads: {
    /**
     * One file of a batch, raw body. `path`: its relative path (`HR/Policys/semester.pdf`, or just the name), which becomes
     * its name in the list; `replaces` names the slot whose bytes it replaces (same document).
     */
    put: (batchId: string, n: number, file: File, path: string, replaces?: string) =>
      request<UploadedFile>('PUT', `/api/upload-batches/${batchId}/files/${n}`, {
        raw: file, headers: { 'X-File-Name': encodeFileName(path), ...(replaces ? { 'X-Upload-Id': replaces } : {}) },
      }),
    commit: (batchId: string, body: { files: number[]; deletes: string[] }) =>
      http.post<{ batchId: string; jobId: string; entries: number }>(`/api/upload-batches/${batchId}/commit`, body),
    discard: (batchId: string) => http.del(`/api/upload-batches/${batchId}`),
  },
  runs: {
    get: (id: string) => http.get<Run>(`/api/runs/${id}`),
    deletions: (id: string, after?: string) => http.get<DeletionProposalPage>(`/api/runs/${id}/deletions`, { after, limit: 50 }),
    deletionsCsvUrl: (id: string) => buildUrl(`/api/runs/${id}/deletions`, { format: 'csv' }),
    confirmDeletions: (id: string, proposedCount: number) => http.post<{ jobId: string }>(`/api/runs/${id}/deletions/confirm`, { proposedCount }),
    rejectDeletions: (id: string, proposedCount: number) => http.post<{ jobId: string }>(`/api/runs/${id}/deletions/reject`, { proposedCount }),
    /** Queues `cancel-run` (409 run_not_active once the run has ended); the run is `cancelled` when that job succeeds. */
    cancel: (id: string) => http.post<{ jobId: string; runId: string }>(`/api/runs/${id}/cancel`),
    continue: (id: string) => http.post<SyncStarted>(`/api/runs/${id}/continue`),
    /** `reason`: every item of the run with that reason, earlier attempts included (the report card's link, connectors design §5.5). */
    items: (id: string, query: { outcome?: string; reason?: string; after?: number; limit?: number } = {}) =>
      http.get<KeysetPage<RunItem, number>>(`/api/runs/${id}/items`, query),
  },
  assistantTemplates: {
    /** Every role reads them: the create-assistant drawer offers the active ones (admin design §5 step 9). */
    list: () => http.get<AssistantTemplate[]>('/api/assistant-templates'),
  },
  /** An assistant's test questions and their runs (admin design §7.4, B-57). */
  assistantTests: {
    questions: (id: string) => http.get<TestQuestion[]>(`/api/assistants/${id}/test-questions`),
    create: (id: string, body: TestQuestionRequest) => http.post<TestQuestion>(`/api/assistants/${id}/test-questions`, body),
    update: (id: string, qid: string, body: TestQuestionRequest) => http.put<TestQuestion>(`/api/assistants/${id}/test-questions/${qid}`, body),
    remove: (id: string, qid: string, version: string) => http.del(`/api/assistants/${id}/test-questions/${qid}?version=${encodeURIComponent(version)}`),
    run: (id: string, target: 'Draft' | 'Published') => http.post<TestRunSummary>(`/api/assistants/${id}/test-runs`, { target }),
    runs: (id: string) => http.get<TestRunSummary[]>(`/api/assistants/${id}/test-runs`),
    report: (id: string, runId: string) => http.get<TestRunReport>(`/api/assistants/${id}/test-runs/${runId}`),
    /** The latest nightly answer evaluation beside the live uncited rate (B-58). */
    answerEvaluation: (id: string) => http.get<AnswerEvaluation>(`/api/assistants/${id}/answer-evaluation`),
  },
  assistants: {
    list: (query: { q?: string; page?: number; pageSize?: number } = {}) => http.get<Page<AssistantSummary>>('/api/assistants', query),
    get: (id: string) => http.get<Assistant>(`/api/assistants/${id}`),
    /** From any state (Decisions "Deleting knowledge bases, sources and assistants"): its name is free at once. */
    remove: (id: string, version: string) => http.del(`/api/assistants/${id}?version=${encodeURIComponent(version)}`),
    create: (body: AssistantCreate) => http.post<Assistant>('/api/assistants', body),
    draft: (id: string) => http.get<AssistantDraft>(`/api/assistants/${id}/draft`),
    saveDraft: (id: string, body: {
      gatewayModel: string | null; systemPrompt: string; collectionLinks: CollectionLink[]; querySteps: Record<string, unknown>; notFound: Record<string, unknown>
      /** Absent: the draft's skill links stay as they are (B-88). */
      skills?: SkillLink[]
      /** Tools linked directly (B-105); absent: the draft's stay as they are. */
      tools?: { toolId: string }[]
      version: string | null
    }) =>
      http.put<AssistantDraft>(`/api/assistants/${id}/draft`, body),
    /** The draft's agent limits (tools design §6.5, V14): up to the defaults, a platform admin up to the hard caps. */
    limits: (id: string, body: AgentLimits & { version: string }) => http.put<AssistantDraft>(`/api/assistants/${id}/limits`, body),
    update: (id: string, body: AssistantUpdate) => http.put<Assistant>(`/api/assistants/${id}`, body),
    /** #811: what moving it to another department does (platform admins). */
    moveImpact: (id: string, body: MoveRequest) => http.post<MoveImpact>(`/api/assistants/${id}/move/impact`, body),
    move: (id: string, body: MoveRequest) => http.post<Assistant>(`/api/assistants/${id}/move`, body),
    publish: (id: string, body: { version: string; draftVersion: string; confirmBaseChanged?: boolean; confirmGeneralKnowledge?: boolean }) =>
      http.post<Assistant>(`/api/assistants/${id}/publish`, body),
    audiences: (id: string, body: { clientIds: string[]; version: string }) => http.put<Assistant>(`/api/assistants/${id}/audiences`, body),
    test: (id: string, body: { question: string; target?: 'Draft' | 'Published'; generalKnowledge?: GeneralKnowledge }) =>
      http.post<AssistantTestResult>(`/api/assistants/${id}/test`, body),
    versions: (id: string) => http.get<AssistantVersionSummary[]>(`/api/assistants/${id}/versions`),
    version: (id: string, number: number) => http.get<AssistantVersion>(`/api/assistants/${id}/versions/${number}`),
    /** What changed from version `number` to `against` (a number or `draft`; B-56). */
    diff: (id: string, number: number, against: number | 'draft') =>
      http.get<VersionDiff>(`/api/assistants/${id}/versions/${number}/diff`, { against: String(against) }),
    restore: (id: string, number: number, version: string, confirmGeneralKnowledge = false) =>
      http.post<Assistant>(`/api/assistants/${id}/versions/${number}/restore`, { version, confirmGeneralKnowledge }),
    /** A new assistant with a draft of this one's published version (B-55). */
    copy: (id: string, body: AssistantCopyRequest) => http.post<AssistantCopyResult>(`/api/assistants/${id}/copy`, body),
    archive: (id: string, version: string) => http.post<Assistant>(`/api/assistants/${id}/archive`, { version }),
    unarchive: (id: string, version: string) => http.post<Assistant>(`/api/assistants/${id}/unarchive`, { version }),
    /** Keep on Home's unused-assistant item: not raised again for 90 days (§5.5.1, B-68). */
    keep: (id: string, version: string) => http.post<Assistant>(`/api/assistants/${id}/keep`, { version }),
    retention: (id: string, body: { historyMode: string; retentionDays: number; version: string }) => http.put<Assistant>(`/api/assistants/${id}/retention`, body),
  },
  /** Skills (tools design §3.5, §3.6; B-87): the draft, validate, publish, serve, roll back, retire and the share list. */
  skills: {
    list: (query: { q?: string; page?: number; pageSize?: number } = {}) => http.get<Page<SkillSummary>>('/api/skills', query),
    get: (id: string) => http.get<Skill>(`/api/skills/${id}`),
    create: (body: SkillCreate) => http.post<Skill>('/api/skills', body),
    update: (id: string, body: { name: string; ownerTeamId: string | null; version: string }) => http.put<Skill>(`/api/skills/${id}`, body),
    draft: (id: string) => http.get<SkillDraft>(`/api/skills/${id}/draft`),
    saveDraft: (id: string, body: SkillDraftRequest) => http.put<SkillDraft>(`/api/skills/${id}/draft`, body),
    validate: (id: string) => http.post<SkillValidation>(`/api/skills/${id}/draft/validate`),
    publish: (id: string, body: { versionLabel: string; version: string }) => http.post<SkillVersion>(`/api/skills/${id}/draft/publish`, body),
    versions: (id: string) => http.get<SkillVersionSummary[]>(`/api/skills/${id}/versions`),
    version: (id: string, label: string) => http.get<SkillVersion>(`/api/skills/${id}/versions/${encodeURIComponent(label)}`),
    serve: (id: string, body: { versionLabel: string; version: string }) => http.post<Skill>(`/api/skills/${id}/serve`, body),
    rollback: (id: string, body: { versionLabel: string; version: string }) => http.post<Skill>(`/api/skills/${id}/rollback`, body),
    retire: (id: string, label: string, version: string) =>
      http.post<Skill>(`/api/skills/${id}/versions/${encodeURIComponent(label)}/retire`, { version }),
    shares: (id: string) => http.get<SkillShare[]>(`/api/skills/${id}/shares`),
    setShares: (id: string, body: { departmentIds: string[]; version: string }) => http.put<SkillShare[]>(`/api/skills/${id}/shares`, body),
    /** The version's gate report (tools design §3.7, B-96); 404 when it has no run. */
    gate: (id: string, label: string) => http.get<SkillGateReport>(`/api/skills/${id}/versions/${encodeURIComponent(label)}/gate`),
    /** Run again: a new gate run of the version, unless one is going. */
    runGate: (id: string, label: string) => http.post<SkillGateReport>(`/api/skills/${id}/versions/${encodeURIComponent(label)}/gate`),
    /** What publishing the draft costs in gate runs. */
    gateEstimate: (id: string) => http.get<SkillGateEstimate>(`/api/skills/${id}/draft/gate-estimate`),
  },
  /**
   * Tool servers (tools design §4.4, §4.5; B-91, B-98): register, test, discover, Check now, pre-registrations. Reads show the
   * tools granted to the caller's departments; platform admins and a server's system owners read every tool (#1295).
   */
  toolServers: {
    list: (query: { q?: string; page?: number; pageSize?: number } = {}) => http.get<Page<ToolServerSummary>>('/api/tool-servers', query),
    get: (id: string) => http.get<ToolServer>(`/api/tool-servers/${id}`),
    create: (body: ToolServerRequest) => http.post<ToolServer>('/api/tool-servers', body),
    update: (id: string, body: ToolServerRequest) => http.put<ToolServer>(`/api/tool-servers/${id}`, body),
    test: (id: string) => http.post<ToolServerTest>(`/api/tool-servers/${id}/test`),
    discover: (id: string) => http.post<ToolServer>(`/api/tool-servers/${id}/discover`),
    check: (id: string) => http.post<DriftCheckResult>(`/api/tool-servers/${id}/check`),
    preRegistrations: (id: string) => http.get<ToolPreRegistration[]>(`/api/tool-servers/${id}/pre-registrations`),
    /** A listed system owner uploads the golden `tools/list` (its result object or its `tools` array). */
    preRegister: (id: string, tools: unknown) => http.post<ToolPreRegistration[]>(`/api/tool-servers/${id}/pre-registrations`, { tools }),
  },
  toolDefinitions: {
    get: (id: string) => http.get<ToolDefinition>(`/api/tool-definitions/${id}`),
    approve: (id: string, body: { approverKind: ToolApproverKind; comment?: string | null; readOnlyConfirmed?: boolean }) =>
      http.post<ToolDefinition>(`/api/tool-definitions/${id}/approvals`, body),
    withdraw: (id: string, kind: ToolApproverKind) => http.del<ToolWithdrawal>(`/api/tool-definitions/${id}/approvals/${kind}`),
  },
  tools: {
    list: (serverId?: string) => http.get<ToolSummary[]>('/api/tools', { serverId }),
    update: (id: string, body: { isAllowed: boolean; allDepartments: boolean; callsPerMinute?: number | null; callsPerMinutePerUser?: number | null }) =>
      http.put<ToolSummary>(`/api/tools/${id}`, body),
    grants: (id: string) => http.get<ToolGrants>(`/api/tools/${id}/grants`),
    grant: (id: string, departmentId: string) => http.put<ToolGrants>(`/api/tools/${id}/grants/${departmentId}`),
    revoke: (id: string, departmentId: string) => http.del<ToolGrants>(`/api/tools/${id}/grants/${departmentId}`),
    /** Platform admins: what the hub saw that differed from the pins, newest first. */
    observations: (query: { serverId?: string; toolId?: string; after?: number; limit?: number } = {}) =>
      http.get<KeysetPage<ToolObservation, number | null>>('/api/tool-observations', query),
  },
  dataProtection: {
    get: (level: string) => http.get<DataProtectionPolicy>(`/api/data-protection/${level}`),
  },
  clients: {
    /** `apps`: without `admin-console`, the test panel's own client, which no assistant is offered to (the Access tab, #1260). */
    list: (query: { apps?: boolean } = {}) => http.get<ClientSummary[]>('/api/clients', query.apps ? { apps: 'true' } : {}),
    get: (id: string) => http.get<Client>(`/api/clients/${id}`),
    /** `firstKey` and `assistantIds`: a key and the assistants it offers, made with the client in one transaction (admin design §5.9, §5.9.1). */
    create: (body: ClientRequest & { firstKey: { name: string; teamId?: string | null } | null; assistantIds?: string[] }) =>
      http.post<ClientCreated>('/api/clients', body),
    update: (id: string, body: ClientRequest) => http.put<Client>(`/api/clients/${id}`, body),
    /** The assistants that offer the client, set from its side; `version` is the client's. */
    setAssistants: (id: string, body: { assistantIds: string[]; version: string }) => http.put<Client>(`/api/clients/${id}/assistants`, body),
    connection: () => http.get<ClientConnection>('/api/clients/connection'),
  },
  keys: {
    list: (clientId?: string) => http.get<ApiKey[]>('/api/keys', { clientId }),
    create: (body: KeyCreateRequest) => http.post<KeyCreated>('/api/keys', body),
    update: (id: string, body: KeyRequest) => http.put<ApiKey>(`/api/keys/${id}`, body),
    rotate: (id: string, mode: KeyRotationMode) => http.post<KeyRotated>(`/api/keys/${id}/rotate`, { mode }),
    /** Platform admins; every reveal is audited (identity §6.4). */
    reveal: (id: string) => http.post<{ secret: string }>(`/api/keys/${id}/reveal`, { purpose: 'Reveal' }),
    revoke: (id: string) => http.post<ApiKey>(`/api/keys/${id}/revoke`),
  },
  access: {
    explain: (body: ExplainAccessRequest) => http.post<AccessExplanation>('/api/access/explain', body),
  },
  gateway: {
    /** `level`: an assistant's level, so `available` is at its ceiling; absent: the platform ceiling (Settings, V32). */
    /** `gatewayKeyId` (B-43): once the gateway acts as keys, `available` is what that key may use. */
    models: (level?: string, gatewayKeyId?: string | null) =>
      http.get<GatewayModel[]>('/api/gateway/models', { ...(level ? { level } : {}), ...(gatewayKeyId ? { gatewayKeyId } : {}) }),
    /** The department's assigned gateway keys for the key picker (B-36). */
    keys: (departmentId: string) => http.get<GatewayKeyList>('/api/gateway/keys', { departmentId }),
    /** Every department's assigned gateway keys in one call, for the admin assistant's key picker (platform admin, §18.9). */
    allKeys: () => http.get<GatewayKeysByDepartment>('/api/gateway/keys/all'),
    /** A key's budgets from the gateway's Integration API (B-45); null without the read-back. */
    keyBudget: (id: string) => http.get<KeyBudget[] | null>(`/api/gateway/keys/${id}/budget`),
    /** A key's usage per period and step as the gateway counted it (B-45); null without the read-back. */
    keyUsage: (id: string, query: CostQuery = {}) => http.get<KeyUsage | null>(`/api/gateway/keys/${id}/usage`, { ...query }),
  },
  pipelines: {
    get: (id: string) => http.get<Pipeline>(`/api/pipelines/${id}`),
    plan: (id: string, body: { parameters: Record<string, unknown>; templateVersion?: number; collectionId?: string; version: string }) =>
      http.post<PublicationStarted>(`/api/pipelines/${id}/publications`, body),
    rollback: (id: string, body: { versionId: string; version: string }) => http.post<Pipeline>(`/api/pipelines/${id}/rollback`, body),
    list: (query: { collectionId: string; sourceType: string }) => http.get<PipelineSummary[]>('/api/pipelines', query),
    preview: (id: string, body: { collectionId: string; sourceId?: string; classification?: Level; documentIds?: string[]; urls?: string[]; sitemaps?: string[] }) =>
      http.post<{ jobId: string }>(`/api/pipelines/${id}/preview`, body),
  },
  publications: {
    get: (id: string) => http.get<Publication>(`/api/publications/${id}`),
    confirm: (id: string, version: string) => http.post<Publication>(`/api/publications/${id}/confirm`, { version }),
  },
  templates: {
    get: (id: string, version: number) => http.get<TemplateDetail>(`/api/templates/${id}/versions/${version}`),
  },
  /** Help (admin design §19.4): the handbook's index, and a page's Markdown by its path in the bundle. */
  handbook: {
    index: () => http.get<HandbookIndex>('/api/handbook'),
    page: (path: string) => http.get<string>(handbookFileUrl(path)),
    /** The words go in the body, never in an address (no log, trace or history keeps them). Not counted. */
    search: (q: string) => http.post<HelpSearchResult>('/api/handbook/search', { q }),
  },
  previews: {
    /** `document`: the document's id or its index in the result; `stage`: a stage, or `before`/`after` of the site profile. */
    output: <T>(jobId: string, document: string | number, stage: string) =>
      http.get<PreviewOutput<T>>(`/api/previews/${jobId}/documents/${document}/stages/${stage}/output`),
  },
  evaluation: {
    questions: (collectionId: string, query: { layer?: string; state?: string; q?: string; after?: string; limit?: number } = {}) =>
      http.get<KeysetPage<EvaluationQuestion>>(`/api/collections/${collectionId}/evaluation/questions`, query),
    addQuestion: (collectionId: string, body: EvaluationQuestionInput) =>
      http.post<{ jobId: string; questionId: string }>(`/api/collections/${collectionId}/evaluation/questions`, body),
    updateQuestion: (collectionId: string, questionId: string, body: EvaluationQuestionInput) =>
      http.put<{ jobId: string; questionId: string }>(`/api/collections/${collectionId}/evaluation/questions/${questionId}`, body),
    retireQuestion: (collectionId: string, questionId: string) =>
      http.del<{ jobId: string; questionId: string }>(`/api/collections/${collectionId}/evaluation/questions/${questionId}`),
    run: (collectionId: string, body: { variants?: string[]; candidateSettings?: Record<string, unknown> } = {}) =>
      http.post<{ jobId: string; alreadyQueued: boolean }>(`/api/collections/${collectionId}/evaluation/run`, body),
    forecast: (collectionId: string) => http.get<GenerationForecast>(`/api/collections/${collectionId}/evaluation/generate`),
    generate: (collectionId: string) =>
      http.post<{ jobId: string; alreadyQueued: boolean; forecast: GenerationForecast }>(`/api/collections/${collectionId}/evaluation/generate`),
    getRun: (runId: string) => http.get<EvaluationRun>(`/api/evaluation-runs/${runId}`),
    results: (runId: string) => http.get<EvaluationResult[]>(`/api/evaluation-runs/${runId}/results`),
  },
  overview: () => http.get<Overview>('/api/overview'),
  /** Platform → Health (platform admins): every deployed part with its state and version. */
  platformHealth: () => http.get<PlatformHealth>('/api/platform/health'),
  /** Settings → Personal data (platform admins): per type, the documents marked false positive in the last 90 days. */
  piiFalsePositives: () => http.get<PiiFalsePositives>('/api/pii/false-positives'),
  costs: {
    assistant: (id: string, query: CostQuery = {}) => http.get<AssistantCosts>(`/api/assistants/${id}/costs`, { ...query }),
    collection: (id: string, query: CostQuery = {}) => http.get<ObjectCosts>(`/api/collections/${id}/costs`, { ...query }),
    report: (query: CostReportQuery = {}) => http.get<CostReport>('/api/costs', { ...query }),
    /** The report's CSV with the same filters (admin design §8.6). */
    csvUrl: (query: CostReportQuery = {}) => buildUrl('/api/costs', { ...query, format: 'csv' }),
  },
  gaps: {
    /** An assistant's content gaps of a period (admin design §8.7). */
    assistant: (id: string, query: { from?: string; to?: string } = {}) => http.get<ContentGapReport>(`/api/assistants/${id}/gaps`, { ...query }),
    /** The same report as CSV. */
    csvUrl: (id: string, query: { from?: string; to?: string } = {}) => buildUrl(`/api/assistants/${id}/gaps`, { ...query, format: 'csv' }),
  },
  documentFeedback: {
    /** A knowledge base's documents by the ratings of the answers that cited them (admin design §8.8). */
    collection: (id: string, query: { from?: string; to?: string } = {}) =>
      http.get<DocumentFeedbackReport>(`/api/collections/${id}/feedback`, { ...query }),
    /** The same report as CSV. */
    csvUrl: (id: string, query: { from?: string; to?: string } = {}) => buildUrl(`/api/collections/${id}/feedback`, { ...query, format: 'csv' }),
  },
  feedback: {
    list: (query: {
      from?: string; to?: string; assistantId?: string; rating?: string; outcome?: string; state?: string; documentId?: string
      after?: string; limit?: number
    }) => http.get<KeysetPage<FeedbackItem>>('/api/feedback', query),
    summary: (query: { from?: string; to?: string; assistantId?: string } = {}) => http.get<FeedbackSummary>('/api/feedback/summary', query),
    setReviewState: (id: string, state: 'open' | 'reviewed' | 'dismissed') =>
      http.put<{ id: string; reviewState: string }>(`/api/feedback/${id}/review-state`, { state }),
  },
  audit: {
    list: (query: {
      from?: string; to?: string; actor?: string; action?: string; entityType?: string; entityId?: string; service?: string; origin?: AuditOriginFilter
      after?: number; limit?: number
    }) => http.get<KeysetPage<AuditSummary, number>>('/api/audit', query),
    get: (id: number) => http.get<AuditDetail>(`/api/audit/${id}`),
  },
  jobs: {
    get: <T = unknown>(id: string) => http.get<Job<T>>(`/api/jobs/${id}`),
  },
  /** The admin assistant (admin design §18.2). */
  adminAssistant: {
    capabilities: () => http.get<AdminAssistantCapabilities>('/api/admin-assistant/capabilities'),
    /** One turn; its events arrive through `onEvent` while the answer streams. */
    chat: (body: AdminAssistantChatRequest, onEvent: (event: StreamEvent) => void, signal?: AbortSignal) =>
      postStream('/api/admin-assistant/chat', body, onEvent, signal),
    /**
     * The user's click on a proposal card (§18.11): the action's id and the decision, never arguments. `apply` answers
     * with what changed; `reject` with nothing (204).
     */
    decide: (actionId: string, decision: AdminAssistantDecision) =>
      http.post<AdminAssistantActionResult | undefined>(`/api/admin-assistant/actions/${encodeURIComponent(actionId)}`, { decision }),
    /** Its model, ceiling, key and limits (admin design §18.6), from the Settings page's section, which reads them as every section. */
    saveSettings: (body: AdminAssistantSettingsRequest) => http.put<AdminAssistantSettings>('/api/settings/admin-assistant', body),
  },
  documents: {
    list: (query: { collectionId?: string; sourceId?: string; q?: string; pii?: string; after?: string; limit?: number }) =>
      http.get<KeysetPage<DocumentSummary>>('/api/documents', query),
    get: (id: string) => http.get<DocumentDetail>(`/api/documents/${id}`),
    chunks: (id: string) => http.get<DocumentChunks>(`/api/documents/${id}/chunks`),
    /** The personal-data highlights (a preview up to the personal-data stage, audited pii.view; B-63). */
    piiPreview: (id: string) => http.post<{ jobId: string }>(`/api/documents/${id}/pii-preview`),
    /**
     * Clears a flagged document with a verdict (reason ≥ 10, V26; command clear-pii-flag): approved, or false_positive with
     * the fired types that were wrong (processing §9.5).
     */
    piiClear: (id: string, reason: string, verdict: PiiVerdict, falsePositiveTypes?: string[]) =>
      http.post<{ jobId: string }>(`/api/documents/${id}/pii-clear`, verdict === 'false_positive' ? { reason, verdict, falsePositiveTypes } : { reason, verdict }),
    /** Rejects a document (reason ≥ 10, V26; command reject-pii-document): held in every knowledge base until a clear (processing §9.5). */
    piiReject: (id: string, reason: string) => http.post<{ jobId: string }>(`/api/documents/${id}/pii-reject`, { reason }),
  },
}
