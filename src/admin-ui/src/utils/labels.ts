import type { AdminAssistantEntityType, DepartmentSource, Level, Role, SharingLevel, SourceType } from '@/api/types'
import { formatDecimal, formatNumber } from './format'

/**
 * Every word of the admin UI except error messages (those are in messages.ts). English now; Swedish comes later as a
 * translation with the same structure (Decisions, "Admin UI in English"). Admin design §5.7: one glossary, plain
 * English, "you", sentence case, verbs on buttons. Components never hold their own UI text.
 */

export type Tone = 'ok' | 'warn' | 'danger' | 'neutral' | 'accent'

/** Copied from the gateway. */
export const TONE_CLASSES: Record<Tone, string> = {
  ok: 'bg-ok-soft text-ok',
  warn: 'bg-warn-soft text-warn',
  danger: 'bg-danger-soft text-danger',
  neutral: 'bg-sunken text-fg-2',
  accent: 'bg-accent-soft text-accent-ink',
}

/** The product's name (Decisions "Product names"). */
export const APP = {
  name: 'Källa',
  titleSuffix: 'Källa',
  loading: 'Loading …',
} as const

export const ROLE_LABEL: Record<Role, string> = {
  'rag-platform-admin': 'Platform administrator',
  'rag-department-admin': 'Department administrator',
  'rag-pipeline-editor': 'Processing editor',
  'rag-reviewer': 'Reviewer',
  'rag-skill-editor': 'Skill editor',
  'rag-editor': 'Editor',
  'rag-viewer': 'Read access',
}

export const DEPARTMENT_SOURCE_LABEL: Record<DepartmentSource, string> = {
  claim: 'From your account',
  group: 'Through a member group',
}

/** Where a model runs (the gateway's residencies, admin design §5.7 glossary). An unknown one is shown as written. */
export const RESIDENCY_LABEL: Record<string, string> = {
  OnPrem: 'Own servers',
  Eu: 'EU',
  External: 'Outside the EU',
}

export const COMMON = {
  loading: 'Loading',
  retry: 'Try again',
  empty: 'Nothing to show yet.',
  clearFilters: 'Clear filters',
  cancel: 'Cancel',
  close: 'Close',
  previous: 'Previous',
  next: 'Next',
  yes: 'Yes',
  no: 'No',
  active: 'Active',
  inactive: 'Inactive',
  /** Read after a link that opens a new browser tab (WCAG 3.2.5). */
  opensInNewTab: '(opens in a new tab)',
} as const

export const PAGINATION = {
  range: (first: string, last: string, total: string) => `${first}–${last} of ${total}`,
  page: (page: number, count: number) => `Page ${page} of ${count}`,
} as const

/** Relative times in format.ts (the gateway's words). */
export const RELATIVE = {
  justNow: 'Just now',
  minutesAgo: (n: number) => `${n} min ago`,
  hoursAgo: (n: number) => `${n} h ago`,
  yesterday: 'Yesterday',
  /** `Today, 01:17` (admin design §5.7, the knowledge bases' Last fetch). */
  today: (time: string) => `Today, ${time}`,
  daysAgo: (n: number) => `${n} days ago`,
} as const

export const THEME_LABEL = {
  light: 'Light',
  dark: 'Dark',
  lumen: 'Lumen',
} as const

export const SHELL = {
  skipToMain: 'Skip to main content',
  mainNav: 'Main menu',
  quickAccess: 'Quick access',
  /** The breadcrumb above a detail page's title (admin design §5.12). */
  breadcrumb: 'Breadcrumb',
  needAttention: ' need attention',
  theme: 'Theme',
  signOut: 'Sign out',
  /** The user menu from the side menu's user card (B-112, as Fors #129): its name, and what the card adds for a screen reader. */
  accountMenu: 'Your account',
  accountMenuHint: ', account menu',
  /** Under the name on the user card, for a user without a Källa role. */
  noRole: 'No role',
  /** The user menu's Your access dialog: the same facts as Home's. */
  accessDescription: 'What your sign-in gives you in Källa.',
  search: 'Search pages and settings',
  searchShortcut: 'Ctrl K',
  development: 'Development',
  production: 'Production',
  menu: 'Menu',
  menuDescription: 'All pages and your account.',
  closeMenu: 'Close the menu',
  session: 'Session',
  sessionLeft: (minutes: number) => (minutes >= 60 ? `${Math.floor(minutes / 60)} h ${minutes % 60} min left` : `${minutes} min left`),
} as const

export const PALETTE = {
  title: 'Search pages and settings',
  help: 'Type to filter, choose with the arrow keys and open with Enter.',
  list: 'Pages and settings',
  escape: 'Esc',
  noMatch: (query: string) => `Nothing matches “${query}”.`,
} as const

export const SIGN_IN = {
  title: 'Sign in to Källa',
  /** `organisation` is the gateway's organisation name; without one, the texts name no organisation. */
  lead: (organisation: string | null) =>
    `Administration of ${organisation ? `${organisation}’s` : 'the'} knowledge bases and assistants. Sign in with your organisation account.`,
  failed: 'Your sign-in could not be checked. Try again.',
  expired: 'Your session has expired. Sign in again.',
  button: 'Sign in',
  /** Identity design §1.7: why a sign-in was refused (`/?signin=refused&reason=…`). */
  refused: {
    wrong_tenant: (organisation: string | null) =>
      `Your account does not belong to ${organisation ?? 'this organisation'}. Sign in with your organisation account.`,
    guest_refused: (organisation: string | null) =>
      `Guest accounts cannot sign in here. Sign in with your own ${organisation ? `${organisation} ` : 'organisation '}account.`,
  } as Record<string, (organisation: string | null) => string>,
  refusedFallback: 'The sign-in was refused. Contact the platform team if you need access.',
  /** Identity design §19: setup mode is open (`/bff/user` `setup.open`). */
  setupOpen: 'Sign-in can be set up now. You need the setup code from the deployment.',
  setUp: 'Set up sign-in',
  /** Sign-in is not set up and setup is closed: only the deployer can open it again. */
  notConfigured: 'Sign-in is not set up, and the setup window has ended. Restart kalla-admin to get a new setup code.',
} as const

/** The setup wizard at /setup (admin design §5.11, identity design §19). */
export const SETUP_WIZARD = {
  title: 'Set up sign-in',
  lead: 'Connect Källa to your identity provider. Finishing needs a test sign-in by a platform admin.',
  reopened: 'Setup was re-opened. The current sign-in keeps working until you finish.',
  stepsLabel: 'Setup steps',
  stepOf: (n: number, total: number) => `Step ${n} of ${total}`,
  stepDone: '(done)',
  steps: { code: 'Setup code', addresses: 'Addresses', signIn: 'Sign-in', openWebUi: 'Open WebUI', summary: 'Summary and finish' },
  next: 'Next',
  back: 'Back',
  /** The setup window and the setup session, in local time and as minutes left. */
  windowEnds: (time: string, minutes: number) => `The setup window ends at ${time} (in ${minutes} min).`,
  sessionEnded: 'Your setup session has ended. Enter the setup code again. The values you typed are kept, but not the client secret.',
  windowEnded: 'The setup window has ended. Restart kalla-admin (first run), or set a new KALLA_SETUP_REOPEN value, to get a new setup code.',
  closed: {
    title: 'Setup is closed',
    body: 'Sign-in is set up already, or the setup window has ended.',
    closedMeanwhile: 'Setup has closed',
    closedMeanwhileBody: 'Setup was finished elsewhere, or its hour ran out. Nothing was saved from this page.',
    signIn: 'Go to sign-in',
  },
  code: {
    label: 'Setup code',
    hint: 'Upper or lower case, with or without dashes.',
    where: 'kalla-admin writes the code to its output when setup opens. The code works for one hour. Find it here:',
    places: [
      { form: 'Portainer', how: 'the log of the kalla-admin container' },
      { form: 'Docker Compose', how: 'docker compose logs kalla-admin', command: true },
      { form: 'Kubernetes', how: 'kubectl logs deploy/kalla-admin', command: true },
    ],
    submit: 'Continue',
    required: 'Enter the setup code.',
    wait: (seconds: number) => `Too many attempts. Try again in ${seconds} seconds.`,
  },
  addresses: {
    redirectLead:
      'Register these addresses for the client at the identity provider: the first as a redirect URI, the second as a post-logout redirect URI.',
    signIn: 'Redirect URI',
    signOut: 'Post-logout redirect URI',
    copySignIn: 'Copy the redirect URI',
    copySignOut: 'Copy the post-logout redirect URI',
    deploymentTitle: 'Set by the deployment',
    deploymentLead: 'These come from the deployment and cannot be changed here.',
    gateway: 'AI gateway address',
    apiPublicUrl: 'Public API address',
    platformAdminGroups: 'Platform admin groups',
    notSet: 'Not set',
  },
  signIn: {
    authority: 'Provider address',
    authorityHint: 'The issuer address of the provider, for example https://login.example.org/realms/fors or https://login.microsoftonline.com/<tenant ID>/v2.0.',
    authorityRequired: 'Enter the provider address.',
    /** The provider address was filled in from the AI gateway's sign-in (identity design §19). */
    authorityFromGateway: 'From the AI gateway, which signs in at the same provider. You can change it.',
    gatewayWithoutAuthority: 'The AI gateway’s sign-in is not set up yet, so it suggests no provider address. Set it up there first to type the address once for both, or type it here.',
    gatewaySetupLink: 'Open the AI gateway’s setup',
    clientId: 'Client ID',
    defaultHint: (value: string) => `Leave empty for the default: ${value}.`,
    clientSecret: 'Client secret',
    secretStored: 'A secret is stored. Leave the field empty to keep it.',
    secretUnreadable: 'A secret is stored, but it can no longer be read. Type it again.',
    secretNone: 'Leave empty for a public client.',
    secretRemoved: 'The test runs without a secret, and finishing removes the stored one.',
    removeSecret: 'Remove the secret (public client)',
    expiresOn: 'Secret expires on (optional)',
    expiresOnHint: 'Home reminds platform admins 30 days before.',
    locked: 'Set by the deployment',
    advanced: 'Advanced',
    advancedHint: 'Claim names and checks. The defaults suit Keycloak.',
    preset: 'Provider type',
    presets: { keycloak: 'Keycloak', entra: 'Entra ID' },
    keycloakHint: 'Keycloak uses the defaults.',
    entraHint: 'Entra ID sends roles in “roles” and groups in “groups”, the defaults. Enter your tenant ID.',
    roleClaim: 'Role claim',
    departmentClaim: 'Department claim',
    teamClaim: 'Team claim',
    groupClaim: 'Group claim',
    extraScopes: 'Extra scopes',
    extraScopesHint: 'Separate scopes with spaces.',
    tenantId: 'Tenant ID',
    tenantIdHint: 'Entra ID only: sign-ins from other tenants are refused. Leave empty for Keycloak.',
    tenantRequired: 'Enter the tenant ID. Entra ID needs it.',
    refuseGuests: 'Refuse guests',
    refuseGuestsHint: 'Entra ID guest accounts cannot sign in. It has no effect with Keycloak.',
    test: 'Test sign-in',
    testHint: 'Opens the provider in a new window. Sign in there as yourself.',
    waiting: 'Waiting for the sign-in window …',
    cancel: 'Cancel / start over',
    popupBlocked: 'The browser blocked the sign-in window.',
    openWindow: 'Open the sign-in window',
  },
  result: {
    title: 'Test result',
    passed: 'The test sign-in worked',
    failed: 'The test sign-in failed',
    incomplete: 'The test sign-in did not finish: the window was closed or the test expired. Test again.',
    stale: 'You changed values after this test. Test again before finishing.',
    name: 'Name',
    subject: 'Subject',
    roles: 'Roles',
    groups: 'Groups',
    groupsCapped: (shown: number, total: number) => `${shown} of ${total} shown`,
    departments: 'Departments',
    none: 'None',
    isAdmin: 'This person is a platform admin',
    claimRead: (role: string, group: string) => `Read from the role claim “${role}” and the group claim “${group}”.`,
    notAdminHelp: (role: string) => `Give this person the role rag-platform-admin at the provider (in the claim “${role}”), then test again.`,
    notAdminGroups: (groups: string) => `Or add them to a group the deployment names for platform admins: ${groups}.`,
  },
  openWebUi: {
    lead: 'Open WebUI, the chat, signs people in with a client of its own, at the same identity provider as the admin UI or at another one.',
    redirectLead: 'Register this redirect URI on Open WebUI’s client at the provider:',
    redirectUri: 'Open WebUI’s redirect URI',
    copyRedirectUri: 'Copy Open WebUI’s redirect URI',
    noRedirectUri:
      'kalla-admin does not know the chat’s public address (OpenWebUi:PublicUrl), so it cannot name the redirect URI. It is the chat’s public address followed by /oauth/oidc/login/callback.',
    providerUrl: 'Provider address (discovery document)',
    providerUrlHint: 'The address of the provider’s discovery document, for example https://login.example.org/realms/fors/.well-known/openid-configuration.',
    followsSignIn: (value: string) => `Follows the sign-in provider: leave empty for ${value}.`,
    providerUrlRequired:
      'Enter the provider address, or pass the test sign-in in the Sign-in step first: left empty, the address then follows that provider.',
    providerName: 'Provider name',
    providerNameHint: 'The label on Open WebUI’s sign-in button.',
    secretRemoved: 'The check runs without a secret, and saving removes the stored one.',
    check: 'Check',
    checkHint: 'kalla-admin fetches the provider’s discovery document and asks its token address whether it accepts this client. Nobody signs in.',
    toSignIn: 'Go to Sign-in',
    save: 'Save',
    saveNeeds: 'Save needs a check that found the discovery document and was not refused, with the values as they are now.',
    saved: 'Saved',
    savedVerified: 'Open WebUI’s sign-in values are saved, and the provider accepted the client.',
    savedUnverified: 'Open WebUI’s sign-in values are saved. The client could not be verified: a wrong secret shows when the first user signs in to the chat.',
    allDeployment: 'The deployment sets all of Open WebUI’s sign-in values, so there is nothing to save here. You can still check them.',
    skip: 'Skip for now',
    skipHint: 'This step is optional. You can set up Open WebUI’s sign-in later by opening setup again.',
    continue: 'Continue',
  },
  openWebUiResult: {
    failed: 'The check failed',
    stale: 'You changed values after this check. Check again before saving.',
    discovery: 'Discovery document',
    discoveryOk: 'Found and valid',
    client: 'Client',
    accepted: 'Accepted',
    refused: 'Refused',
    unverified: 'Could not be verified',
    unverifiedHelp: 'A wrong client ID or secret will then show only when the first user signs in to the chat. Saving is still allowed.',
  },
  summary: {
    lead: 'These values are saved when you finish.',
    valuesTitle: 'Values to save',
    value: 'Value',
    source: 'Source',
    sources: { deployment: 'Set by the deployment', wizard: 'Set here', default: 'Default' },
    secret: {
      typed: 'The secret you typed for the test',
      stored: 'The stored secret, unchanged',
      removed: 'None (public client). The stored secret is removed.',
      none: 'None (public client)',
      deployment: 'Set by the deployment',
    },
    openWebUi: {
      title: 'Open WebUI',
      lead: 'Open WebUI’s sign-in values as they apply now. Finish does not depend on them.',
      outcomeLabel: 'In this session',
      outcome: {
        saved: 'Saved in this session',
        skipped: 'Skipped. You can set it up later by opening setup again.',
        deployment: 'Set by the deployment',
        none: 'Not saved in this session',
      },
      secretStored: 'A secret is stored',
      secretUnreadable: 'A secret is stored, but it can no longer be read',
      secretNone: 'None (public client)',
    },
    testedAs: 'Tested as',
    notTested: 'Not tested yet',
    finish: 'Finish',
    finishNeeds: 'Finish needs a passed test sign-in by a platform admin, with the values as they are now.',
    done: 'Sign-in is set up',
    doneBody: 'The values are saved and setup is closed. Sign in with the account you tested.',
    signIn: 'Sign in',
  },
  testDone: {
    title: 'Sign-in finished',
    close: 'You can close this window.',
  },
} as const

export const SESSION = {
  expiringTitle: 'Your session expires soon',
  expiringBody: 'Stay signed in to keep what you have not saved.',
  atLimitBody: 'A session can only last so long. Save your work and then sign in again.',
  stay: 'Stay signed in',
} as const

/** The side menu's groups (admin design §5.2): Home alone at the top, then Build, Follow-up and Administration. */
export const NAV_GROUP = {
  home: 'Home',
  build: 'Build',
  followUp: 'Follow-up',
  administration: 'Administration',
} as const

/** Extra words people search with that are not in a page's label (router/nav.ts). */
export const NAV_KEYWORDS = {
  overview: ['start', 'overview', 'access', 'permissions', 'roles', 'department'],
  map: ['map', 'responsible', 'contact', 'who uses', 'shared', 'channel', 'department'],
  collections: ['knowledge base', 'source', 'website', 'files', 'documents', 'personal data'],
  assistants: ['assistant', 'draft', 'test', 'publish', 'audience', 'open webui', 'model'],
  skills: ['skill', 'know-how', 'instructions', 'serve', 'roll back', 'test questions', 'tools'],
  organisation: ['department', 'team', 'cost centre', 'sync', 'gateway', 'member groups', 'groups', 'sharing', 'shared', 'municipality'],
  audit: ['log', 'changes', 'events', 'who', 'history', 'traceability'],
  feedback: ['feedback', 'thumbs', 'rating', 'reason', 'open webui', 'import'],
  costs: ['cost', 'money', 'usd', 'tokens', 'budget', 'csv', 'charging', 'estimate'],
  models: ['gateway models', 'embedding profiles', 'canary', 'context window', 'model limits'],
  settings: ['configuration', 'site profiles', 'data protection', 'retention', 'prompts'],
} as const

export const PAGE = {
  overview: { title: 'Home', description: 'Your access and what needs doing' },
  map: { title: 'Map', description: 'Which knowledge bases feed which assistants and channels, and who is responsible' },
  organisation: { title: 'Organisation', description: 'Departments and teams from the AI gateway' },
  collections: { title: 'Knowledge bases', description: 'The content the assistants search' },
  appsAndKeys: { title: 'Apps and keys', description: 'The apps that use the platform, their keys and the assistants they offer' },
  models: { title: 'Models', description: 'The AI gateway’s models, their limits and the embedding profiles' },
  settings: { title: 'Settings', description: 'How the platform answers, fetches and keeps content' },
  assistants: { title: 'Assistants', description: 'The assistants that answer in the apps that use the platform' },
  skills: { title: 'Skills', description: 'Know-how and tools that assistants use, versioned and served' },
  source: { title: 'Source' },
  run: { title: 'Run' },
  publication: { title: 'Publication' },
  audit: { title: 'Audit log', description: 'Who changed what, and when' },
  feedback: { title: 'Feedback', description: 'Thumbs up and down on the answers of your assistants' },
  costs: { title: 'Costs', description: 'What assistants and knowledge bases cost, per department and step' },
  forbidden: { title: 'No access' },
  notFound: { title: 'Page not found' },
  setup: { title: 'Set up sign-in' },
  help: { title: 'Help', description: 'The handbook: what each page is for, what is on it and what to do when something looks wrong' },
} as const

export const FORBIDDEN = {
  /** Admin design §5.6, "No role". */
  body: 'Your role does not give access to this page. Contact the platform team if you need it.',
  home: 'Go to the overview',
} as const

export const NOT_FOUND = {
  body: 'The page you are looking for does not exist. Check the address or go to the overview.',
  home: 'Go to the overview',
} as const

/** Home's Needs attention (admin design §5.5.1, B-59): one line per item, by kind, with the figures it names. */
export const ATTENTION = {
  title: (count: number) => `Needs attention (${count})`,
  open: 'Show',
  review: 'Review',
  kinds: {
    deletion_waiting: (d: Record<string, string>, name: string) => `Removal waiting for a decision: ${name} in ${d.collectionName ?? ''}, ${d.proposed ?? '?'} documents`,
    evaluation_worse: (d: Record<string, string>, name: string) =>
      `The evaluation got worse ${d.runKind === 'publish-report' ? 'after publishing' : 'last night'}: ${name} (−${d.points ?? '?'} points)`,
    recall_below_median: (d: Record<string, string>, name: string) => `Search quality last night is ${d.points ?? '?'} points below the usual: ${name}`,
    personal_data_public: (d: Record<string, string>, name: string) =>
      `${d.documents === '1' ? '1 document' : `${d.documents ?? '?'} documents`} with personal data cannot be shown in the public knowledge base ${name}`,
    run_degraded: (d: Record<string, string>, name: string) => `The last fetch finished with remarks: ${name} in ${d.collectionName ?? ''}`,
    source_failing: (d: Record<string, string>, name: string) => `The last ${d.failed ?? '3'} fetches failed: ${name} in ${d.collectionName ?? ''}`,
    source_incomplete: (d: Record<string, string>, name: string) =>
      `The last ${d.runs ?? '3'} crawls did not reach the whole site, so nothing is removed: ${name} in ${d.collectionName ?? ''}`,
    feedback_import_failing: (d: Record<string, string>, name: string) => `Feedback import has failed ${d.failed ?? '4'} times in a row: ${name}`,
    sync_failing: (d: Record<string, string>, name: string) =>
      `The ${name === 'models' ? 'model' : 'organisation'} sync with the AI gateway has failed ${d.failures ?? '3'} times in a row`,
    gateway_key: (d: Record<string, string>, name: string) => `${name}: ${ATTENTION_KEY_REASONS[d.reason ?? ''] ?? 'its gateway key cannot be used'}`,
    platform_model: (d: Record<string, string>, name: string) =>
      `The model ${d.model ?? ''} in ${ATTENTION_SETTINGS[name] ?? name} is no longer available at ${d.ceiling ?? 'Eu'} or below`,
    template_unsupported: (d: Record<string, string>, name: string) =>
      `No worker runs version ${d.templateVersion ?? '?'} of the ${d.template ?? ''} template, which ${name} publishes. Update the worker.`,
    assistant_tests_worse: (d: Record<string, string>, name: string) =>
      `Version ${d.version ?? '?'} of ${name} answers ${d.asExpected ?? '?'} test questions as expected, ${d.before ?? '?'} before`,
    answers_below_median: (d: Record<string, string>, name: string) =>
      `${d.metric === 'citationPrecision' ? 'Citation precision' : 'Faithfulness'} last night is ${d.points ?? '?'} points below the usual: ${name}`,
    document_downvoted: (d: Record<string, string>, name: string) =>
      `Cited in ${d.downvotes ?? '?'} downvoted answers in the last ${d.days ?? '7'} days: ${d.documentTitle ?? ''} in ${name}`,
    /** `lastUsed` arrives formatted for reading (NeedsAttention). */
    assistant_unused: (d: Record<string, string>, name: string) =>
      `No questions in ${d.days ?? '90'} days: ${name}${d.lastUsed ? `, last asked ${d.lastUsed}` : ', never asked'}`,
    /** The backup items (§5.5.1, #1134), platform admins only; `statusAt` and `newestAt` arrive formatted for reading (NeedsAttention). */
    backup_status_stale: (d: Record<string, string>) =>
      d.statusAt
        ? `The backup status hasn’t been updated since ${d.statusAt}. Check that rag-backup-status.timer runs on the host.`
        : 'The backup status can’t be read. Check that rag-backup-status.timer runs on the host.',
    backup_stanza: (d: Record<string, string>) =>
      d.status === '99'
        ? 'Backups: there is no pgBackRest stanza, or the backup target can’t be reached'
        : `Backups: pgBackRest reports status ${d.status ?? 'unknown'} for the stanza`,
    backup_wal_behind: (d: Record<string, string>) =>
      d.minutes
        ? `Backups: the WAL archive is ${d.minutes} minutes behind (at most 5 allowed)${d.readySegments ? `, ${d.readySegments} segments waiting` : ''}`
        : `Backups: ${d.readySegments ?? '?'} WAL segments are waiting to be archived`,
    backup_old: (d: Record<string, string>) =>
      d.noFull === 'true'
        ? 'Backups: there is no full backup of the database'
        : `Backups: no backup in the last ${d.hours ?? '26'} hours, the newest is from ${d.newestAt ?? '?'}`,
  } as Record<string, (details: Record<string, string>, name: string) => string>,
  unknown: (name: string) => `${name} needs attention`,
  /** The unused-assistant item's actions (§5.5.1, B-68). */
  archive: 'Archive',
  keep: 'Keep',
  archiveFor: (name: string) => `Archive ${name}`,
  keepFor: (name: string) => `Keep ${name}`,
  kept: (name: string) => `${name} is kept. Home won’t raise it as unused for 90 days.`,
  archived: (name: string) => `${name} has been archived.`,
} as const

/** V32's platform model settings by the names the Settings page shows them under. */
export const ATTENTION_SETTINGS: Record<string, string> = {
  'Settings.EvaluationModel': 'Evaluation › Model for test questions',
  'Settings.EvaluationJudgeModel': 'Evaluation › Judge model',
  'Settings.Chat.CondenseModel': 'Chat › Condense model',
  'Settings.Retrieval.rerankModel': 'Search › Rerank model (chat)',
  'Settings.Retrieval.gatewayRerankModel': 'Search › Rerank model (gateway)',
}

/** Why a gateway key item is raised (`details.reason`, admin design §5.5.1). */
export const ATTENTION_KEY_REASONS: Record<string, string> = {
  unknown: 'its gateway key is not known to the AI gateway',
  not_active: 'its gateway key is disabled, revoked or expired',
  owner_inactive: 'the team or department of its gateway key is inactive',
  not_usable: 'its gateway key has no residency in common with Källa’s',
  other_department: 'its gateway key belongs to another department',
  model_lost: 'its gateway key no longer allows the model it uses',
  residency_lost: 'its gateway key no longer allows a residency at its information class',
}

/** Service actors shown as words rather than ids (admin design §5.7): the demo seed's changes read *Demo data*. */
export const ACTOR_LABEL: Record<string, string> = { 'system:seed': 'Demo data' }

/** The greeting line's separators: between names, and between the departments, the roles and Your access. */
const OVERVIEW_LIST = ', '
const OVERVIEW_PARTS = ' · '

export const OVERVIEW = {
  /** Home's greeting by the time of day, with the first name when there is one (admin design §5.7). */
  greeting: (part: 'morning' | 'afternoon' | 'evening', firstName: string | null) =>
    `Good ${part}${firstName ? `, ${firstName}` : ''}`,
  /** Under the greeting: the departments, then the roles (admin design §5.7). */
  identity: (departments: string[], roles: string[]) => [departments.join(OVERVIEW_LIST), roles.join(OVERVIEW_LIST)].filter(Boolean).join(OVERVIEW_PARTS),
  /** The greeting line's separators, for the page that marks the department names up (#1049). */
  listSeparator: OVERVIEW_LIST,
  partSeparator: OVERVIEW_PARTS,
  access: 'Your access',
  roles: 'Roles',
  departments: 'Departments',
  source: 'From',
  noRoles: 'You have no role in Källa yet. Contact the platform team if you need access.',
  noDepartments: 'No departments are linked to your account.',
  unknownDepartment: (code: string) => `Unknown department (code ${code})`,
  allDepartments: 'As a platform administrator you see all departments.',
  profileTitle: 'Set up the platform',
  profileText: 'Create the embedding profile first: it is the model that indexes the content, and no knowledge base can be created without it.',
  profileAction: 'Create the embedding profile',
  live: 'Assistants in use',
  liveMeta: 'Last 7 days',
  liveEmpty: 'No questions in the last 7 days',
  questions: 'Questions',
  notFound: 'Not found',
  thumbsUp: 'Thumbs up',
  thumbsDown: 'Thumbs down',
  cost: 'Cost',
  health: 'Health',
  /** Health's one line (admin design §5.5.1 item 6). */
  fetches24h: 'Fetches, 24 h',
  noRunsShort: 'none',
  byDepartment: 'By department',
  assistant: 'Assistant',
  liveCaption: 'Assistants in use in the last 7 days, the most asked first',
  runsSucceeded: (n: number) => `${n} done`,
  runsDegraded: (n: number) => `${n} with remarks`,
  runsFailed: (n: number) => `${n} failed`,
  runsRunning: (n: number) => `${n} running`,
  queue: 'Queue',
  queueWaiting: (n: number) => (n === 1 ? '1 job waiting' : `${n} jobs waiting`),
  queueOldest: (age: string) => `oldest queued: ${age}`,
  organisationSync: 'Organisation sync',
  modelSync: 'Model sync',
  lastSuccess: (when: string) => `Last success: ${when}`,
  noSuccess: 'No successful sync yet',
  failures: (n: number) => (n === 1 ? '1 failure in a row' : `${n} failures in a row`),
  hide: 'Hide',
  hideFor: (name: string) => `Hide Get started: ${name}`,
  showHidden: (n: number) => `Show ${n} hidden`,
  /** The reminder before a client secret stored by the setup wizard expires (admin design §5.11), for platform admins. */
  secretExpiry: {
    clients: { 'rag-admin': 'the admin UI', 'open-webui': 'Open WebUI' },
    expires: (client: string, date: string, days: number) =>
      `The sign-in client secret of ${client} expires on ${date} (${days === 0 ? 'today' : days === 1 ? 'in 1 day' : `in ${days} days`}).`,
    expired: (client: string, date: string, days: number) =>
      `The sign-in client secret of ${client} expired on ${date} (${days === 1 ? '1 day ago' : `${days} days ago`}).`,
    steps:
      'Create a new secret for the client at the identity provider. Then ask the person who runs the deployment to open setup again: they set a new KALLA_SETUP_REOPEN value and read the setup code from kalla-admin’s output. Enter the new secret in the setup wizard.',
    hide: 'Hide',
    hideFor: (client: string) => `Hide the reminder for ${client}`,
  },
  // Home's deployment notices (admin design §5.5.1), per code of `DeploymentNotice`.
  deployment: {
    retired_variables: {
      title: (n: number) =>
        n === 1 ? 'The deployment sets a variable that this version no longer reads' : `The deployment sets ${n} variables that this version no longer reads`,
      text:
        'They have no effect, so nothing is wrong. Ask the person who runs the deployment to remove them from its variables: the kalla-bootstrap log and the upgrade guide say what replaced each.',
      hideFor: 'Hide the notice about variables that are no longer read',
    },
    hide: 'Hide',
  },
} as const

export const ORGANISATION = {
  lead: 'Departments and teams are fetched from the AI gateway. Change them in the gateway’s administration.',
  departments: 'Departments',
  name: 'Name',
  code: 'Code',
  teams: 'Teams',
  status: 'Status',
  syncedAt: 'Fetched',
  noTeams: 'No teams',
  empty: 'No departments have been fetched yet. The sync runs every five minutes.',
  syncNow: 'Fetch now',
  synced: (departments: number, teams: number) =>
    departments + teams === 0 ? 'Everything was already up to date.' : `Updated ${departments} ${departments === 1 ? 'department' : 'departments'} and ${teams} ${teams === 1 ? 'team' : 'teams'}.`,
  lastRun: (when: string) => `Last fetched ${when}`,
  /** Admin design §4.10: shown to platform admins after three failed runs. */
  failing: (since: string) => `The sync with the AI gateway has not worked since ${since}.`,
} as const

/** Information class (admin design §5.7 glossary). */
export const LEVEL_LABEL: Record<Level, string> = { public: 'Public', internal: 'Internal', sensitive: 'Sensitive' }

/** "Who may read the content?" (admin design §5.4 step 2): the three levels explained, none preselected. */
export const LEVEL_HELP: Record<Level, string> = {
  public: 'Anyone may read it, also people outside the organisation. For example pages on a public website.',
  internal: 'Only people in the organisation may read it.',
  sensitive: 'Only those who need it for their work may read it. Needs extra protection.',
}

export const SOURCE_TYPE_LABEL: Record<SourceType, string> = { 'url-list': 'Address list', crawl: 'Website', upload: 'Files', sharepoint: 'SharePoint' }

export const COLLECTIONS = {
  lead: 'A knowledge base gathers sources, for example a website or files, that the assistants can search.',
  empty: 'Here you build knowledge bases and assistants for your department.',
  create: 'Create knowledge base',
  /** Contains the placeholder's words, so the visible text is in the accessible name (WCAG 2.5.3; #1036). */
  search: 'Search by name in knowledge bases',
  /** The search field's placeholder; it has no label above it, the aria-label is `search` (admin design §5.7). */
  searchPlaceholder: 'Search by name',
  name: 'Name',
  level: 'Information class',
  /** The list's column (admin design §5.7): *Information class* wraps there. */
  levelColumn: 'Class',
  levelQuestion: 'Who may read the content?',
  levelRequired: 'Choose who may read the content.',
  nameRequired: 'Enter a name.',
  department: 'Department',
  departmentRequired: 'Choose a department.',
  contactName: 'Contact person',
  contactEmail: 'Contact email',
  /** The pre-filled contact folded into one line (admin design §5.12, Drawers). */
  contactLine: 'Contact',
  change: 'Change',
  changeContact: 'Change the contact',
  contactHint: 'Shown to the departments that may use the knowledge base. A person or a functional mailbox.',
  state: 'State',
  published: 'Published',
  notPublished: 'Not published',
  notPublishedHint: 'Not published: only visible in Test.',
  created: (name: string) => `The knowledge base ${name} has been created.`,
  createdNoFiles: (name: string, problem: string) =>
    `The knowledge base ${name} has been created, but not its files source: ${problem} Use Add files on the Content tab.`,
  contentQuestion: 'What goes in?',
  contentRequired: 'Choose what goes in.',
  content: { files: 'Files I upload', web: 'A website or a list of addresses' },
  contentHelp: {
    files: 'Documents and whole folders you upload. You add them on the next page.',
    web: 'Pages the platform fetches from the web. You add the source on the next page.',
  },
  list: 'Knowledge bases',
  views: { mine: 'Ours', shared: 'Shared with us', all: 'All' },
  viewsLabel: 'Which knowledge bases',
  emptyShared: 'No other department shares a knowledge base with yours yet.',
  emptyAll: 'There are no knowledge bases yet.',
  sharing: 'Sharing',
  shared: 'Shared',
  documents: 'Documents',
  topics: 'Topics',
  lastFetch: 'Last fetch',
  neverFetched: 'Never',
  quality: 'Quality',
  /** No quality yet; on a shared row, its Last fetch (another department's sources are not shown). */
  noValue: '–',
  /** The built-in handbook (admin design §19.1): its badge, its owner in the Department column and its state. */
  builtIn: 'Built in',
  platform: 'Platform',
  readOnly: 'Read-only',
} as const

/** Sharing levels in plain words (admin design §3.2, §5.5.2). */
export const SHARING_LABEL: Record<SharingLevel, string> = {
  department: 'Only our department',
  selected: 'Selected departments',
  municipality: 'Whole organisation',
}

export const COLLECTION = {
  /** The built-in handbook's Overview line (admin design §19.1): why nothing on it can be changed. */
  builtInNote: 'The handbook comes with the platform. Each release brings its pages, so nobody edits, shares or links this knowledge base.',
  /** The header's primary action once the knowledge base is published (admin design §5.5.2). */
  addContent: 'Add content',
  /** The six tabs (admin design §5.5.2, UX pass UX2 C), each named in `?tab=`. */
  tabs: { overview: 'Overview', content: 'Content', documents: 'Documents', topics: 'Topics', quality: 'Quality', sharing: 'Sharing' },
  /** A tab's dot, for assistive technology (§5.5.2): a failed fetch on Content, a worse or missing evaluation on Quality. */
  needsAttention: (tab: string) => `${tab}, needs attention`,
  /** The Overview's four tiles (§5.5.2). */
  tiles: {
    documents: 'Documents',
    searchable: 'searchable',
    noneSearchable: 'none searchable yet',
    lastFetch: 'Last fetch',
    never: 'Never',
    openRun: 'Open the run',
    fetchFailed: 'Needs attention: the last fetch failed.',
    quality: (k: number) => `Quality (recall@${k})`,
    notMeasured: 'Not measured',
    createQuestions: 'Create test questions',
    runEvaluation: 'Run the evaluation',
    unread: 'Could not be read.',
    qualityWorse: 'Needs attention: worse than the run before.',
    usedBy: 'Used by',
    assistants: (n: number) => `${n} ${n === 1 ? 'assistant' : 'assistants'}`,
    departments: (n: number) => `${n} ${n === 1 ? 'department' : 'departments'}`,
  },
  /** Content when an upload is the only source: the source folded to one line above the file list (§5.5.2). */
  uploadOnly: (name: string, documents: number, shown: string) => `${name} · Files · ${shown} ${documents === 1 ? 'document' : 'documents'}`,
  /** The Overview's sources table, named apart from its heading. */
  sourcesCaption: 'The sources with their last run and documents',
  openSource: 'Open the source',
  filesSource: 'Upload source',
  addFiles: 'Add files',
  noFilesSource: 'This knowledge base has no files source yet. Add files creates it.',
  tabsLabel: 'Parts of the knowledge base',
  owner: 'Owner',
  contact: 'Contact',
  noContact: 'No contact yet',
  addContact: 'Add contact',
  level: 'Information class',
  sharedWithYou: (owner: string) =>
    `${owner} shares this knowledge base with your department. Your assistants can use it; its sources and settings belong to ${owner}.`,
  notUsed: 'No assistant uses the knowledge base yet.',
  draftOnly: 'draft',
  archived: 'archived',
  publish: 'Publish',
  published: (name: string) => `${name} is published.`,
  sources: 'Sources',
  noSources: 'Add a source, for example a website or files.',
  sourceName: 'Name',
  sourceType: 'Type',
  sourceState: 'State',
  sourceLastRun: 'Last run',
  sourceDocuments: 'Documents',
  sourceNoRun: 'Not run yet',
  sourceStates: { active: 'Active', paused: 'Paused' } as Record<string, string>,
  documents: 'Documents',
  noDocuments: 'No documents yet. They arrive when a source has been fetched.',
  documentTitle: 'Document',
  documentFetched: 'Fetched',
  documentState: 'State',
  onlyPii: 'Only documents with personal data',
  pii: 'Personal data',
  piiCleared: 'Cleared for public',
  held: 'Kept',
  live: 'Searchable',
  notLive: 'Not searchable',
  more: 'Show more',
} as const

/** The Sharing tab (admin design §5.5.2, §3.2, V35). */
export const SHARING = {
  question: 'Who may use this knowledge base in their assistants?',
  only: (department: string) => `Only ${department}`,
  selected: 'Selected departments',
  municipality: 'Whole organisation',
  departments: 'Departments',
  departmentsRequired: 'Choose at least one department.',
  readOnly: 'Shared use is read-only: other departments use the content in their assistants, not the sources.',
  usedBy: (assistants: number, departments: number) =>
    `Used by ${assistants} ${assistants === 1 ? 'assistant' : 'assistants'} in ${departments} ${departments === 1 ? 'department' : 'departments'}`,
  notUsed: 'No assistant uses the knowledge base yet.',
  assistant: 'Assistant',
  department: 'Department',
  topics: 'Topics',
  allTopics: 'all',
  status: 'Status',
  published: 'Published',
  draft: 'Draft',
  archived: 'Archived',
  saved: 'The sharing has been saved.',
  manageOnly: 'Only a department administrator can change the sharing.',
} as const

/** The Topics tab (admin design §5.5.2): tags set by the sources' path rules. */
export const TOPICS = {
  lead: 'A topic is a part of the knowledge base: the documents under an address or a folder, with a title, or of a file type. Assistants can limit a link to some topics.',
  topic: 'Topic',
  rule: 'Rule',
  documents: 'Documents',
  none: 'No topics yet. They appear once a source with path rules has been fetched.',
  noRule: 'No rule any more',
  /** A published rule's tag before its source has been processed again (§5.5.2). */
  pending: 'pending',
  /** A removed topic until its documents are processed again (§5.5.2, #1082). */
  pendingRemoval: 'Pending removal',
  source: 'Source',
  /** For `Edit` and `Read` of the owning department (§5.5.2). */
  readOnly: 'Topics are changed by whoever may edit processing.',
  /** A rule in words in the list (§5.5.2). */
  words: {
    under: (path: string) => `under ${path}`,
    /** A `path` rule without a trailing `/` or a wildcard: that one address (processing §7). */
    at: (path: string) => `at ${path}`,
    pathPattern: (glob: string) => `whose path matches ${glob}`,
    titleContains: (text: string) => `whose title contains “${text}”`,
    titleMatches: (pattern: string) => `whose title matches ${pattern}`,
    mediaType: (type: string) => `${type} files`,
    host: (host: string) => `on ${host}`,
    pathRegex: (pattern: string) => `whose path matches the expression ${pattern}`,
  },
  /** The suggestions (§5.5.2): one block per source. */
  suggested: (source: string) => `Suggested from ${source}`,
  suggestedLead: 'Sections of the source with 5 documents or more. Tick the ones that should be a topic.',
  section: 'Section',
  tag: 'Topic',
  pick: (section: string) => `Add ${section} as a topic`,
  pickUnder: (section: string, parent: string) => `Add ${section}, under ${parent}, as a topic`,
  loadingUnder: (section: string) => `Loading the sections under ${section}…`,
  tagFor: (section: string) => `Topic for ${section}`,
  covered: (tags: string) => `Already a topic: ${tags}`,
  showUnder: 'show the sections under it',
  hideUnder: 'hide the sections under it',
  noneUnder: 'No section under it has 5 documents or more.',
  noSuggestions: 'No section of this source has 5 documents or more yet.',
  tagRequired: 'Write a topic.',
  tagInvalid: 'Use lower-case letters, digits and hyphens, at most 50.',
  tagsRequired: 'Give the rule at least one topic in "tags".',
  /** A plan writes the processing's draft (§6.6): an unpublished change made on a source page is replaced (#1075). */
  replacesDraft: 'An unpublished change to this processing’s settings is replaced by this one.',
  /** "Add topics" until a section is ticked. */
  add: (n: number) => (n === 0 ? 'Add topics' : `Add ${n} ${n === 1 ? 'topic' : 'topics'}`),
  /** Saving: one publication plan per processing, confirmed as one (§6.6). */
  planning: 'Working out what needs processing again…',
  saveTitle: (n: number) => `Add ${n} ${n === 1 ? 'topic' : 'topics'}?`,
  saveLead: 'The processing is published with the new rules, and these documents are processed again. The topics show as pending until then.',
  savePlan: (processing: string, documents: string) => `${processing}: saving processes ${documents} documents again`,
  saveSources: (names: string) => `Sources: ${names}`,
  otherSources: (n: number) => `${n} other ${n === 1 ? 'source' : 'sources'}`,
  saveConfirm: 'Confirm',
  planFailed: (processing: string) => `The plan for ${processing} could not be made. Nothing was saved.`,
  saved: (n: number) => `${n === 1 ? 'The topic is' : `${n} topics are`} saved. The documents are being processed again.`,
  /** The topic form (§5.5.2): Add topic, Edit, Remove. */
  addTopic: 'Add topic',
  editTopic: 'Edit topic',
  edit: 'Edit',
  editRule: (topic: string, rule: string) => `Edit ${topic}: ${rule}`,
  rowMenu: (topic: string) => `Actions for ${topic}`,
  remove: 'Remove topic',
  removeTitle: (topic: string) => `Remove the topic ${topic}?`,
  removeLead: 'The processing is published without the topic\u2019s rules, and these documents are processed again.',
  editTitle: (topic: string) => `Save the topic ${topic}?`,
  removed: (topic: string) => `The topic ${topic} is removed. The documents are being processed again.`,
  changed: (topic: string) => `The topic ${topic} is saved. The documents are being processed again.`,
  documentsField: 'Documents',
  kinds: {
    under: 'under the address',
    title: 'whose title contains',
    type: 'of the file type',
    advanced: 'Advanced',
  } as Record<string, string>,
  address: 'Address or folder',
  addressHint: 'A path such as /bygga-bo-och-miljo/, an address pasted from the browser, or a folder of files such as HR/. One that ends in / covers everything under it.',
  titleText: 'Title contains',
  fileType: 'File type',
  sourceField: 'Source',
  advancedLead: 'Every rule kind of the processing. A rule the form cannot show in words is edited as its JSON.',
  on: 'Match on',
  onOptions: {
    path: 'Path (a pattern with * and **)',
    'path-regex': 'Path (a regular expression)',
    host: 'Host',
    'title-regex': 'Title (a regular expression)',
    mediaType: 'File type (media type)',
  } as Record<string, string>,
  match: 'Pattern',
  documentType: 'Document type (optional)',
  date: 'Date from the path (optional)',
  dateHint: 'yyyy-MM-dd, with ${name} for a named group of the expression, such as ${y}-01-01.',
  json: 'The rule as JSON',
  jsonHint: 'This rule has more than the form shows. "tags" are its topics.',
  jsonInvalid: 'Write one rule as a JSON object with "match", "on" and "tags".',
  matchRequired: 'Write what the rule matches.',
  matches: (n: string, total: string) => `Matches ${n} of ${total} documents`,
  matchesPartial: (n: string, checked: string, total: string) => `Matches ${n} of the first ${checked} of ${total} documents (the rest would take too long to check)`,
  previewing: 'Counting the documents…',
  noMatch: (source: string) => `No document of ${source} matches this rule yet.`,
  firstTen: 'The first ten',
  save: 'Save topic',
  zeroTitle: 'Save a rule that matches nothing?',
  zeroConsequence: 'No document matches it now. It is allowed: it tags pages that are fetched later.',
  zeroConfirm: 'Save anyway',
} as const

/** The Map (admin design §5.5.6): its table and its drawing (B-67). */
export const MAP = {
  lead: 'Which sources feed which knowledge bases, the assistants that use them and the channels that offer them, with who is responsible.',
  department: 'Department',
  allDepartments: 'All',
  show: 'Show',
  showOptions: { all: 'Everything', shared: 'Shared knowledge bases', unlinked: 'Knowledge bases without an assistant' } as Record<string, string>,
  knowledgeBase: 'Knowledge base',
  source: 'Source',
  shared: 'Shared',
  sharedIn: (owner: string) => `shared by ${owner}`,
  assistant: 'Assistant',
  channel: 'Channel',
  responsible: 'Responsible',
  draftOnly: 'draft',
  version: (n: number) => `version ${n}`,
  notPublished: 'not published',
  topics: (t: string) => `topics: ${t}`,
  none: '–',
  empty: 'Nothing to show for this choice.',
  caption: 'Map of knowledge bases, assistants and channels',
  filters: 'Filter the map',
  /** The filter row's count (admin design §5.12 *Filters*). */
  shown: (n: number) => `${n} ${n === 1 ? 'row' : 'rows'}`,
  /** The drawing (admin design §5.5.6, B-67). */
  view: 'Show as',
  views: { table: 'Table', drawing: 'Drawing' },
  drawing: {
    /** Before the department's name, which is Swedish. */
    title: 'Map ·',
    columns: { source: 'Sources', collection: 'Knowledge bases', assistant: 'Assistants', audience: 'Channels' },
    /** The relations as text, beside the lines (§5.5.6: nothing depends on the drawing). */
    relations: {
      source: (names: string) => `Feeds: ${names}`,
      collection: (names: string) => `Used by: ${names}`,
      assistant: (names: string) => `Offered in: ${names}`,
    },
    draftLink: (name: string) => `${name} (draft)`,
    noneInColumn: 'None',
    hint: 'Point at or focus an item to highlight what it feeds and what feeds it.',
    shown: (n: number) => `${n} ${n === 1 ? 'department' : 'departments'}`,
  },
} as const

export const SOURCE = {
  /** The built-in handbook's source (admin design §19.1). */
  builtInNote: 'The handbook’s files come with each release. Nobody uploads, replaces or deletes them here.',
  add: 'Add source',
  chooseType: 'What do you want to fetch?',
  typeHelp: {
    'url-list': 'Specific pages. Only the addresses in the list are fetched; no links are followed.',
    crawl: 'A whole website or a part of it. Links are followed from the start addresses.',
    upload: 'Files that you upload, for example PDF or Word.',
    sharepoint: 'Documents in SharePoint.',
  } as Record<SourceType, string>,
  uploadLater: 'You upload files on the source’s page once it has been created.',
  saveUpload: 'Save',
  name: 'Name of the source',
  nameRequired: 'Enter a name for the source.',
  level: 'Information class',
  levelHint: 'At most the same as the knowledge base.',
  urls: 'Addresses',
  urlsHint: 'One address per line, starting with https://.',
  urlsRequired: 'Enter at least one address that starts with http:// or https://.',
  startUrls: 'Start addresses',
  startUrlsHint: 'One per line. The website is fetched from them, following links within the same website.',
  sitemaps: 'Sitemaps',
  sitemapsHint: 'Optional, one address per line, for example https://www.example.org/sitemap.xml or a compressed …/sitemap.xml.gz. Use it when the check finds no sitemap: the website’s robots.txt and /sitemap.xml are always tried.',
  sitemapsInvalid: 'Each sitemap address must start with http:// or https://. At most 20.',
  /** The Add source drawer's fold: the sitemaps and the advanced crawl fields (admin design §5.12, Drawers). */
  advanced: 'More options',
  include: 'Only include',
  includeHint: 'Patterns, one per line, for example www.example.org/building* for that page (also when its address goes on, as in building.4.1a2b.html) and www.example.org/building/** for every page under it. * stays within one part of the path, ** crosses parts. A leading https:// is ignored. Empty means the whole website.',
  exclude: 'Skip',
  excludeHint: 'Patterns, one per line, written like Only include. Skip wins over Only include.',
  maxPages: 'Maximum number of pages',
  maxDepth: 'Maximum number of link steps from a start address',
  numberInvalid: 'Enter a whole number.',
  fetchMode: 'Fetch pages with',
  fetchModes: { http: 'HTTP', browser: 'A browser (JavaScript)' } as Record<'http' | 'browser', string>,
  fetchModeHint: 'HTTP is faster and right for most websites. Choose a browser for a website that builds its pages with JavaScript.',
  readySelector: 'Content is ready when this element has text',
  readySelectorHint:
    'Optional. A CSS selector naming the element that holds the loaded content, for example #content article; not a container that shows “Loading…”. Empty: the page is ready when it has stopped loading.',
  readySelectorInvalid: 'Enter at most 500 characters.',
  scrollToLoad: 'Scroll to load more content',
  scrollToLoadHint: 'For pages that load more content as you scroll. Slower.',
  schedule: 'Fetch again',
  scheduleHint:
    'When the source is fetched again to pick up changes, in Swedish time. Each source starts a fixed while after the time (up to 90 minutes by default) so they do not all start at once. Fetch now works at any time.',
  schedulePresets: {
    default: 'The platform default for this type',
    nightly: 'Every night at 02:00',
    weekly: 'Every Saturday night at 01:00',
    custom: 'At a time of my own (cron)',
  } as Record<'default' | 'nightly' | 'weekly' | 'custom', string>,
  scheduleDefaultIs: (schedule: string) => `The platform default (${schedule})`,
  scheduleCustom: 'Cron expression',
  scheduleCustomHint:
    'Five fields: minute, hour, day of the month, month, day of the week. For example 30 3 * * * for every night at 03:30, or 0 6 * * 1-5 for weekdays at 06:00.',
  scheduleInvalid: 'Enter five fields separated by spaces, for example 30 3 * * *.',
  piiMode: 'If a document may contain personal data',
  piiModes: {
    hold: 'Keep it out of the search until someone has looked at it',
    report: 'Make it searchable and show it in the report (personal identity numbers are always kept out)',
  } as Record<'hold' | 'report', string>,
  check: 'Check',
  checking: 'Checking the website',
  checkResult: 'Result of the check',
  checkStates: { pass: 'OK', warn: 'Note', fail: 'Blocks' } as Record<'pass' | 'warn' | 'fail', string>,
  checkInfo: 'Info',
  renderWords: (raw: string, rendered: string) => `${raw} words without JavaScript, ${rendered} with JavaScript`,
  needsJavaScript: 'This site seems to need JavaScript.',
  useBrowser: 'Fetch pages with a browser',
  checkFailed: 'The check found something you must fix before you save.',
  estimatedPages: (n: string) => `About ${n} pages`,
  save: 'Save and fetch',
  preview: 'Preview',
  previewHint: 'Fetches up to 5 of the addresses and shows what is left of the pages. Nothing is saved.',
  previewFirst: 'Only the first 5 addresses are previewed.',
  previewing: 'Previewing the pages',
  previewResult: 'Result of the preview',
  noPipeline: 'There is no processing for this source type yet. Contact the platform team.',
  saved: (name: string) => `The source ${name} has been saved and fetching has started.`,
  savedNoSync: (name: string) => `The source ${name} has been saved.`,
} as const

/** The preview result (admin design §6.4): documents as tabs, the stage strip, Before / After and each stage's output. */
export const PREVIEW = {
  documents: 'Previewed pages',
  document: (n: number) => `Page ${n}`,
  stages: 'Steps',
  view: 'Show',
  beforeAfter: 'Before / After',
  before: 'Before: without a site profile',
  after: 'After: with the site profile',
  profileManual: (host: string) => `Site profile for ${host}: own profile`,
  profilePreset: (host: string, preset: string) => `Site profile for ${host}: the preset ${preset}`,
  profileGeneric: (host: string) => `Site profile for ${host}: none, general rules`,
  stageLabel: {
    fetch: 'Fetch', scan: 'Virus scan', detect: 'File type', parse: 'Read', clean: 'Clean', chunk: 'Passages',
    'personal-data': 'Personal data', embed: 'Vectors', index: 'Index',
  } as Record<string, string>,
  stageState: { succeeded: 'Done', failed: 'Failed', skipped: 'Skipped' } as Record<string, string>,
  reused: 'reused',
  breadcrumb: 'Breadcrumbs',
  visibleDate: 'Date on the page',
  documentDate: 'Document date',
  title: 'Title',
  fetchModes: { http: 'over HTTP', browser: 'in a browser' } as Record<string, string>,
  noText: 'No text was left.',
  chunks: (n: number, tokens: number) => `${formatNumber(n)} ${n === 1 ? 'passage' : 'passages'}, ${formatNumber(tokens)} tokens`,
  tokens: (n: number) => `${formatNumber(n)} tokens`,
  page: (n: number) => `page ${n}`,
  piiState: 'State in the knowledge base',
  piiStates: { live: 'Searchable', held: 'Kept out of the search' } as Record<string, string>,
  piiCounts: 'Personal data found',
  piiTypes: {
    personnummer: 'Personal identity numbers', samordningsnummer: 'Coordination numbers', email: 'Email addresses', emailExternal: 'External email addresses',
    phone: 'Phone numbers', name: 'Names',
  } as Record<string, string>,
  piiFired: 'Makes the document flagged',
  piiNone: 'No personal data was found.',
  truncated: 'The output is larger than 2 MB and is shown cut short.',
  noOutput: 'The step has no output to show.',
  expired: 'The preview no longer exists (it is kept for 24 hours). Run it again.',
  expires: (time: string) => `Kept until ${time}.`,
} as const

/** A flagged document's personal-data actions (admin design §4.5, §5.5.2, §5.5.3, V26; B-63). */
export const PII_ACTIONS = {
  showHighlights: 'Show highlights',
  highlightsTitle: (title: string) => `Personal data in ${title}`,
  highlightsLead: 'The document’s text with what the check found marked. Opening this is recorded in the audit log.',
  running: 'Finding the personal data…',
  failed: 'The highlights could not be made. Try again.',
  none: 'Nothing was found in the current text.',
  passage: (n: number) => `Passage ${n}`,
  match: (type: string) => `Found: ${type}`,
  clear: 'Clear',
  clearTitle: (title: string) => `Clear ${title}?`,
  clearConsequence:
    'Clearing says the personal data may be shown. A version held back is released to the search at once, and later versions are covered too as long as no count rises. The reason is recorded in the audit log.',
  reason: 'Why may it be shown?',
  reasonHint: 'At least 10 characters, for example: "The phone numbers are the contact centre’s."',
  reasonTooShort: 'Write at least 10 characters.',
  clearing: 'Clearing the document…',
  cleared: 'The document has been cleared.',
  clearFailed: 'The document could not be cleared. Try again.',
  clearUnknown: 'Källa could not check whether the document was cleared. Reload the page to see its state.',
  clearedBadge: 'Cleared',
} as const

/** Edit source (admin design §5.5.3, V25). */
export const SOURCE_EDIT = {
  title: 'Edit source',
  edit: 'Edit',
  save: 'Save',
  saved: 'The source has been saved. The change applies from the next fetch.',
  demote: 'Demote',
  demoteHint: 'One pattern per line, for example www.example.org/building/**/archive/**, and after a space a factor between 0 and 1 (without a factor: 0,5). Results from those pages rank lower.',
  demoteInvalid: 'Enter one pattern per line, optionally followed by a factor between 0 and 1, for example 0,5.',
  impactTitle: 'The change affects what is fetched',
  scope: (n: number) => `The scope changes. Of the source’s ${formatNumber(n)} searchable documents, those that end up outside are removed at the next fetch.`,
  identity: 'Addresses are recognised in a new way. Documents may be fetched again and old ones removed.',
  refetch: 'Pages are fetched in a new way: every page of the source is fetched again now. A browser is slower than HTTP, so this fetch takes longer.',
  usedBy: (names: string) => `Affects the assistants: ${names}.`,
  draft: 'draft',
  archived: 'archived',
  saveAnyway: 'Save anyway',
  demoted: 'Demoted',
} as const

/** `1 question`, `2 questions`. */
const questionCount = (n: number) => `${n} ${n === 1 ? 'question' : 'questions'}`

const ratio = (v: number | null) => (v == null ? '–' : formatDecimal(v, 2, 2))

/** Publication (admin design §6.6, §6.7): plan, re-processing, report, Keep / Restore. */
export const PUBLICATION = {
  title: 'Publication',
  lead: (pipeline: string, draft: number) => `Processing ${pipeline}, version ${draft}`,
  published: 'Published',
  rolledBack: 'Restored',
  superseded: 'Replaced by a newer plan',
  supersededHint: 'There is a newer plan for the same processing. Open that one instead.',
  plan: 'Plan',
  planning: 'Working out what needs processing again',
  planSummary: (documents: string, sources: number) => `${documents} documents in ${sources} ${sources === 1 ? 'source' : 'sources'} are processed again.`,
  planNote: 'The search uses the old passages until each document is done. Steps that have not changed are reused at no cost.',
  estimatedTime: 'Estimated time',
  minutes: (n: number) => (n < 60 ? `about ${n} min` : `about ${formatDecimal(Math.round(n / 6) / 10, 1)} h`),
  estimatedCost: 'Estimated cost',
  parserPages: 'Pages to read',
  affected: 'Affected sources',
  documents: (n: string) => `${n} documents`,
  waiting: 'Waiting',
  openRun: 'Show run',
  confirm: 'Confirm',
  confirmTitle: 'Publish the change?',
  confirmConsequence: 'The sources are processed again with the new settings. Afterwards the test questions run and the result is shown here.',
  publishedDone: 'The change is published. The sources are being processed again.',
  report: 'Result',
  reprocessing: (since: string) => `The sources have been processing again since ${since}. The result is shown when they are done.`,
  evaluating: 'The test questions are running.',
  accuracy: (recall: number | null, questions: number) => `Accuracy ${ratio(recall)} · ${questionCount(questions)}`,
  compared: (before: number | null, wins: number, losses: number) => `Before: ${ratio(before)} · ${wins} better, ${losses} worse`,
  keep: 'Keep',
  keptHint: 'The change is kept.',
  rollback: 'Restore',
  rollbackTitle: (n: number) => `Restore version ${n}?`,
  rollbackConsequence: (n: number) =>
    `Version ${n} is published again and the sources are processed again. Within 14 days the earlier passages are taken back without reading the documents again.`,
  rolledBackDone: (n: number) => `Version ${n} is published again.`,
  rolledBackHint: 'The change has been restored. A newer version now applies.',
} as const

/** The source page's Processing card and the parameter drawer (admin design §6.3, §6.6). */
export const PIPELINE = {
  title: 'Processing',
  name: 'Processing',
  version: 'Published version',
  draft: (n: number) => `Draft: version ${n}`,
  edit: 'Edit processing',
  editLead: 'The change applies to every source that uses the processing. You see the plan before anything is processed again.',
  publish: 'Publish…',
  platformShared: 'The processing is shared by the whole platform. When you publish, the knowledge base gets its own copy.',
  params: {
    chunkTokens: 'Passage length (tokens)',
    overlapPercent: 'Overlap between passages (percent)',
    ocr: 'Text recognition in scanned documents',
    tables: 'Tables',
    pathRules: 'Topics',
  } as Record<string, string>,
  options: {
    auto: 'Automatic', force: 'Always', off: 'Off', fast: 'Fast', accurate: 'Accurate',
  } as Record<string, string>,
  range: (min: number, max: number) => `From ${min} to ${max}.`,
  json: 'JSON. Leave it as it is if you are unsure.',
  /** The source page's Topics field, read-only (§5.8): the rules are edited on the knowledge base's Topics tab. */
  /** The read-only Topics row (`pathRules`, §5.8). */
  topics: 'Topics',
  pathRulesNone: 'No topics',
  pathRulesEdit: 'Edit on the Topics tab',
  pathRulesKept: 'Topics are edited on the knowledge base\u2019s Topics tab; publishing here keeps them as they are.',
  invalidNumber: 'Enter a whole number.',
  invalidJson: 'This is not valid JSON.',
} as const

/** Files and Quarantine on the source page (admin design §4.5, connectors §9, §11). */
export const FILES = {
  title: 'Files',
  /** The name of the upload source made for a knowledge base of files (admin design §5.5.7). */
  sourceName: 'Files',
  lead: (mb: number) => `PDF, Word, PowerPoint and Excel (also the older .doc, .xls and .ppt), RTF, OpenDocument, images, text and HTML. At most ${mb} MB per file. Large folders are sent in batches of 100 files.`,
  choose: 'Choose files',
  chooseFolder: 'Choose folder',
  dropHere: 'Drag files or folders here',
  dropRelease: 'Release to add the files',
  reading: 'Reading the folder…',
  ready: (n: number) => `${n} ${n === 1 ? 'file' : 'files'} ready`,
  skippedCount: (n: number) => `${n} skipped`,
  sentCount: (sent: number, total: number) => `${formatNumber(sent)} of ${formatNumber(total)} sent`,
  /** Under the pending list, for the files it does not show (failed, sending and skipped files come first). */
  moreFiles: (n: number) => `and ${formatNumber(n)} more`,
  clearSkipped: 'Clear skipped',
  skipReasons: {
    type: 'This file type cannot be uploaded.',
    deferred: 'E-mail files are not supported yet. Save the message as PDF.',
    'too-large': 'The file is larger than the limit.',
    empty: 'The file is empty.',
    path: 'The folder path is too long: at most 10 folder levels and 300 characters.',
  } as Record<string, string>,
  folderHint: 'Folders are kept: each file is saved with its folder path. A topic rule on the path, for example HR/**, tags the documents of a folder.',
  topicsLink: 'Set topic rules',
  summary: (total: number, processing: number, indexed: number, failed: number) =>
    `${formatNumber(total)} ${total === 1 ? 'file' : 'files'} · ${formatNumber(processing)} processing · ${formatNumber(indexed)} indexed · ${formatNumber(failed)} failed`,
  progress: 'Processed',
  search: 'Search by name or folder',
  filterLabel: 'Which files',
  filters: { all: 'All', processing: 'Processing', indexed: 'Indexed', failed: 'Failed' } as Record<string, string>,
  filterCount: (label: string, n: number) => `${label} (${formatNumber(n)})`,
  sort: 'Sort by',
  sorts: { name: 'Name', uploaded: 'Newest' } as Record<string, string>,
  selectAll: 'Select all',
  retryFailed: 'Retry failed',
  retryStarted: 'The failed files are being processed again.',
  noMatches: 'No files match.',
  openDetails: (name: string) => `Details of ${name}`,
  details: {
    folder: 'Folder',
    noFolder: 'No folder',
    size: 'Size',
    type: 'Type',
    uploaded: 'Uploaded',
    replaced: 'Replaced',
    state: 'State',
    chunks: 'Passages',
    chunkCount: (n: number) => `${formatNumber(n)} ${n === 1 ? 'passage' : 'passages'}`,
    firstChunks: (n: number) => `The first ${n}`,
    loadingChunks: 'Loading the passages …',
    noChunks: 'No passages yet.',
    usedBy: 'Used by',
    notUsed: 'No assistant uses the knowledge base yet.',
    delete: 'Remove',
  },
  chosen: (n: number) => `${n} ${n === 1 ? 'file chosen' : 'files chosen'}`,
  upload: (n: number) => `Upload ${n} ${n === 1 ? 'file' : 'files'}`,
  uploading: 'Uploading',
  retry: 'Try again',
  remove: 'Remove from the list',
  fileStates: { waiting: 'Waiting', sending: 'Sending', sent: 'Sent', failed: 'Failed', skipped: 'Skipped' } as Record<string, string>,
  committed: (n: number) => `${n} ${n === 1 ? 'file' : 'files'} saved. Fetching has started.`,
  deletedDone: (n: number) => `${n} ${n === 1 ? 'file is' : 'files are'} removed by the fetch that has started.`,
  replacedDone: (name: string) => `${name} is being replaced. Fetching has started.`,
  committedReplacing: (n: number, replaced: number) =>
    `${formatNumber(n)} files saved, ${formatNumber(replaced)} of them ${replaced === 1 ? 'replacing an existing file' : 'replacing existing files'}. Fetching has started.`,
  /** Added files whose name and folder match files already in the source (admin design §5.5.7 point 6). */
  knownTitle: (n: number) => (n === 1 ? 'This file is already uploaded' : `${formatNumber(n)} of these files are already uploaded`),
  knownLead: (n: number) => (n === 1
    ? 'A file with the same name and folder is already among the uploaded files. Replacing it keeps its document and takes the old version out of the search. Keeping both adds a new document, and the assistant may cite either version.'
    : 'Files with the same names and folders are already among the uploaded files. Replacing them keeps each document and takes the old versions out of the search. Keeping both adds new documents, and the assistant may cite either version.'),
  knownList: 'Files already uploaded',
  replaceKnown: (n: number) => (n === 1 ? 'Replace the existing file' : 'Replace the existing files'),
  keepBoth: 'Keep both',
  list: 'Uploaded files',
  empty: 'No files yet.',
  name: 'File',
  size: 'Size',
  state: 'State',
  uploaded: 'Uploaded',
  states: {
    received: 'Received', clean: 'Checked', unscanned: 'Not scanned', malware: 'Malware', refused: 'Refused', indexed: 'Searchable', deleted: 'Removed',
  } as Record<string, string>,
  /** A file the malware scan did not check (admin design §5.5.7; the deployment runs with the scan off, #535). */
  notScanned: 'Not scanned for malware',
  /** Said once in the summary instead of on each row (admin design §5.5.7 point 4, §5.12 rule 5). */
  notScannedSummary: (n: number) => `${formatNumber(n)} ${n === 1 ? 'file was' : 'files were'} not scanned for malware: the scan was off when they were stored`,
  replace: 'Replace',
  /** A file row's ⋯ menu (admin design §5.5.7 point 4). */
  rowMenu: (name: string) => `Actions for ${name}`,
  removeOne: 'Remove…',
  select: (name: string) => `Select ${name}`,
  deleteSelected: (n: number) => `Remove ${n} ${n === 1 ? 'file' : 'files'}`,
  deleteTitle: (n: number) => `Remove ${n} ${n === 1 ? 'file' : 'files'}?`,
  deleteConsequence: 'The documents disappear from the search at the next fetch. Within 14 days the platform team can bring them back.',
  showDeleted: 'Show removed',
  deletedAt: 'Removed',
  restore: 'Restore',
  restoreLabel: (name: string) => `Restore ${name}`,
  restoreTitle: (name: string) => `Restore ${name}?`,
  restoreConsequence: 'The file comes back as it was when it was removed, and its document returns to the search after the fetch that starts now.',
  restored: (name: string) => `${name} is being restored. Fetching has started.`,
  restoreExpired: 'Removed more than 14 days ago: it can no longer be restored.',
  more: 'Show more',
  quarantine: 'Quarantine',
  quarantineLead: 'Files in which the virus scan found malware. They are kept for 30 days and cannot be downloaded.',
  quarantineEmpty: 'No files in quarantine.',
  signature: 'Finding',
  detected: 'Detected',
  purge: 'Deleted on',
} as const

/** The generic forms for platform objects (admin design §5.8). Field labels come from the API's schemas. */
export const PLATFORM = {
  lead: 'What the platform team sets up for the whole platform. The fields come from the API’s schemas.',
  /** Field labels of the generic forms; a field missing here is named from its property name. */
  fields: {
    // Settings.Identity.RoleGroups (M-17 C10): one list per role.
    platformAdmin: 'Platform administrators',
    departmentAdmin: 'Department administrators',
    pipelineEditor: 'Pipeline editors',
    reviewer: 'Reviewers',
    editor: 'Editors',
    viewer: 'Read access',
    skillEditor: 'Skill editors',
    // Assistant templates (admin design §4.5, B-54).
    name: 'Name',
    description: 'Description',
    systemPrompt: 'Instructions',
    notFound: 'When nothing is found',
    querySteps: 'Query steps',
    isActive: 'Offered when an assistant is created',
    oAuthClientId: 'OAuth client ID',
    classificationCeiling: 'Highest information class',
    storesHistory: 'Stores chat history',
    clientRetentionDays: 'Feedback kept (days)',
    allowedOrigins: 'Allowed origins',
    toolPolicy: 'Tool policy',
    portalUrl: 'Portal URL',
    isEnabled: 'Enabled',
    evaluationModel: 'Model for test questions',
    evaluationJudgeModel: 'Judge model',
    evaluationAnswerQuestions: 'Nightly answer evaluation',
    condenseModel: 'Condense model',
    rerankModel: 'Rerank model (chat)',
    gatewayRerankModel: 'Rerank model (gateway)',
    gatewayModel: 'Gateway model',
    dimensions: 'Dimensions',
    requestDimensions: 'Send dimensions',
    maxInputTokens: 'Max input tokens',
    maxResidency: 'Residency ceiling',
    contextWindow: 'Context window, in tokens',
    maxOutputTokens: 'Longest output, in tokens',
    maxAnswerTokens: 'Longest answer, all assistants',
    // Members of the Settings page's JSON sections, edited as fields of their own (admin design §5.10 step 2).
    messagesPerMinutePerUser: 'Messages per minute per user',
    allowedLinkHosts: 'Hosts answers may link to',
    condenseReasoningEffort: 'Reasoning effort when condensing',
    candidates: 'Results per search list',
    maxChunksPerDocument: 'Most passages per document',
    vectorWeight: 'Weight of the meaning search',
    keywordWeight: 'Weight of the keyword search',
    coverageMaxDistance: 'Coverage: largest distance',
    coverageMinKeywordScore: 'Coverage: lowest keyword score',
    coverageMinRerankScore: 'Coverage: lowest rerank score',
    expandMaxTokens: 'Context around a passage, in tokens',
    expandTotalMaxTokens: 'Context in an answer, in tokens',
    rerankCandidates: 'Results to rerank',
    exactScanMaxChunks: 'Exact search up to, in passages',
    minHnswSelectivity: 'Exact search below this share of the index',
    'url-list': 'Schedule for URL lists',
    crawl: 'Schedule for website crawls',
  } as Record<string, string>,
  /** Hints under generic form fields, before the API schema's own description. */
  fieldHints: {
    evaluationAnswerQuestions:
      'Each night every published assistant whose knowledge bases have test questions answers up to this many, and the judge model checks each answer: as many answers and judge calls, charged to the assistant’s gateway key. Switched off, no assistant gets a run.',
    notFound: 'The texts and links shown when the search finds nothing: sv, en and links [{ title, url }]. Empty: the platform’s texts.',
    querySteps: 'As an assistant’s query steps. Empty: the platform’s defaults.',
    platformAdmin:
      'Sign-in groups whose members get this role, one per line: a rag- name or an Entra object id. A role in the sign-in token counts too, and the deployment’s break-glass group for platform administrators always applies.',
    departmentAdmin: 'Sign-in groups whose members get this role, one per line: a rag- name or an Entra object id.',
    pipelineEditor: 'Sign-in groups whose members get this role, one per line: a rag- name or an Entra object id.',
    reviewer: 'Sign-in groups whose members get this role, one per line: a rag- name or an Entra object id.',
    editor: 'Sign-in groups whose members get this role, one per line: a rag- name or an Entra object id.',
    viewer: 'Sign-in groups whose members get this role, one per line: a rag- name or an Entra object id.',
    skillEditor: 'Sign-in groups whose members get this role, one per line: a rag- name or an Entra object id.',
    requestsPerMinute:
      'Chat messages per minute for apps that use this key as one shared user (integration and internal clients). Empty: the platform’s per-user limit. An app that says who each user is gets the per-user limit for each of them.',
    dimensions: 'The size of each vector. It must match what the model returns.',
    requestDimensions:
      'Sends the size on every call, for a model that can shorten its vectors (text-embedding-3-large at 1024). Leave it off for a model that cannot (BGE-M3).',
    maxResidency: 'The highest residency the profile’s embedding calls may reach, at most Eu.',
    contextWindow:
      'The most tokens the model reads in one call, from the model’s documentation. Empty: unknown, so assistants budget 16,384. Set here only while the AI gateway’s catalogue does not send it.',
    maxOutputTokens:
      'The longest answer the model can write, from its documentation. Assistants that use the model’s limit ask for this much (less the prompt). Empty: unknown, so the provider’s default applies.',
    maxAnswerTokens: 'Caps every assistant’s answer length, overrides included; leave empty to use each model’s limit.',
    messagesPerMinutePerUser: 'How many chat messages one person may send a minute. Empty: the deployment’s value (20 unless changed).',
    allowedLinkHosts:
      'The only hosts an answer may link to, such as umea.se or *.umea.se; other links are removed. Empty: the deployment’s list (umea.se and *.umea.se unless changed).',
    condenseReasoningEffort: 'Sent as reasoning_effort when a follow-up question is rewritten, such as none for a reasoning model. Empty: not sent.',
    candidates: 'How many results the meaning search and the keyword search each return before they are merged, 20–200. Empty: 100.',
    maxChunksPerDocument: 'How many passages of one document a search result may hold, 1–10. Empty: 3.',
    vectorWeight: 'How much the meaning search counts when the two lists are merged. Empty: 1.',
    keywordWeight: 'How much the keyword search counts when the two lists are merged. Empty: 1.',
    coverageMaxDistance: 'How far the closest passage may be for a knowledge base to count as covering the question, 0–2. Empty: 0.5.',
    coverageMinKeywordScore: 'The keyword score a knowledge base needs to count as covering the question. Empty: not used until it is calibrated.',
    coverageMinRerankScore: 'When a search reranks, the rerank score that replaces the distance above. Empty: off.',
    expandMaxTokens: 'How much surrounding text one passage may grow to. Empty: 1,500.',
    expandTotalMaxTokens: 'How much surrounding text all passages of one answer may add. Empty: 8,000.',
    rerankCandidates: 'How many merged results the reranker scores, 1–50. Empty: 20.',
    exactScanMaxChunks: 'A search over at most this many passages is exact instead of using the index. Empty: 10,000.',
    minHnswSelectivity: 'A larger search is still exact when it covers less than this share of the index. Empty: 0.002 (0.2 %).',
    'url-list': 'When a URL-list source without its own schedule is fetched, as a cron expression. Empty: 0 2 * * * (every night at 02:00).',
    crawl: 'When a website source without its own schedule is crawled, as a cron expression. Empty: 0 1 * * 6 (Saturdays at 01:00).',
  } as Record<string, string>,
  resources: {
    clients: {
      label: 'Apps and keys',
      description: 'The apps that use the platform (integrations, internal tools and more), their keys and the assistants they offer',
      keywords: ['keys', 'api keys', 'clients', 'integrations', 'rotate', 'revoke', 'connect'],
    },
    settings: { label: 'Settings', description: 'The platform’s settings per section' },
    dataProtection: { label: 'Data protection', description: 'History, retention and encryption per information class' },
    siteProfiles: { label: 'Site profiles', description: 'How a website’s pages are read: content, noise and identity' },
    gatewayModels: { label: 'Models', description: 'The models from the AI gateway’s catalogue, the gateway’s status and the embedding profiles' },
    assistantTemplates: {
      label: 'Assistant templates',
      description: 'Starting points offered when an assistant is created: instructions, not-found texts and query steps',
      keywords: ['templates', 'presets', 'instructions'],
      deleteNote: 'Assistants created from it keep their copy.',
    },
  },
  settingsSections: {
    network: 'Network',
    retention: 'Retention',
    'deletion-guard': 'Deletion guard',
    crawl: 'Website fetching',
    evaluation: 'Evaluation',
    retrieval: 'Search',
    chat: 'Chat',
    pii: 'Personal data',
    worker: 'Processing',
    identity: 'Role groups',
    'admin-assistant': 'Admin assistant',
  },
  columns: {
    name: 'Name',
    kind: 'Type',
    ceiling: 'Highest class',
    enabled: 'Active',
    prefix: 'Prefix',
    status: 'Status',
    expiresAt: 'Expires',
    section: 'Section',
    level: 'Information class',
    historyMode: 'History',
    retentionDays: 'Retention (days)',
    encryption: 'Encryption',
    host: 'Host',
    preset: 'Preset',
    version: 'Version',
    appliedAt: 'Applies since',
    residencies: 'Where it runs',
    source: 'Source',
    costCenter: 'Cost centre',
    memberGroups: 'Member groups',
    sharing: 'Knowledge bases',
    client: 'Client',
  },
  actions: {
    rotate: 'Rotate',
    reveal: 'Show key',
    revoke: 'Revoke',
    revokeConfirm: 'The key stops working at once. Calls with it are refused.',
    rollback: 'Restore to version',
    delete: 'Delete',
    deleteConfirm: (name: string) => `Delete ${name}?`,
  },
  canary: {
    title: 'Embedding canary',
    lead: 'Checks that the AI gateway still serves the same embedding model for each profile. It runs only when you start it; run it after every change to the gateway’s models.',
    check: 'Check embedding canary',
    checking: 'Checking…',
    profile: 'Profile',
    similarity: 'Similarity',
    result: 'Result',
    checkedAt: 'Checked',
    passed: 'Passed',
    failed: 'Failed: embedding with this profile is stopped',
    neverChecked: 'Not checked yet',
    notRecorded: 'No canary recorded',
    none: 'No active embedding profile has a recorded canary.',
    done: 'Canary check done',
    errors: {
      gateway_not_configured: 'No AI gateway is set up.',
      gateway_key_missing: 'No AI gateway key is set up for the profile’s ceiling.',
      gateway_refused: 'The AI gateway refused the call.',
      gateway_unavailable: 'The AI gateway could not be reached. Try again.',
      residency_refused: 'The AI gateway answered from above the profile’s ceiling; the answer was discarded.',
      bad_vector: 'The answer had the wrong number of dimensions.',
      error: 'The check failed.',
    } as Record<string, string>,
    notStored: 'Nothing was stored.',
  },
  politeness: {
    title: 'Host politeness',
    lead:
      'How hard the crawler may fetch from one website. A host without a row gets the defaults: 1 request a second and 1 connection (the organisation’s own websites 10 and 4), robots.txt respected, only in the source’s night window. Every change is in the audit log.',
    add: 'Add host',
    empty: 'No host has its own politeness. Every host gets the defaults.',
    columns: { host: 'Host', preset: 'Preset', differs: 'Differs from the preset', robots: 'robots.txt ignored because' },
    presets: {
      '': 'Default for the host',
      polite: 'Polite (1 request a second)',
      municipal: 'Own website (10 requests a second)',
      fast: 'Fast (10 a second, any time)',
      custom: 'Custom',
    } as Record<string, string>,
    newTitle: 'New host',
    editTitle: (host: string) => `Politeness: ${host}`,
    fields: {
      host: 'Host',
      preset: 'Preset',
      requestsPerSecond: 'Requests per second',
      maxConnections: 'Connections at once',
      crawlDelay: 'Crawl-delay in robots.txt',
      adaptToLatency: 'Slow down when the website is slow',
      crawlWindow: 'When',
      maxRetryAfterSeconds: 'Longest wait after “too many requests” (seconds)',
      maxFactor: 'Highest slow-down factor',
      breaker: 'Circuit breaker',
      threshold: 'Share of failing answers that pauses (0.2–1)',
      pauseMinutes: 'Pause (minutes)',
      robots: 'robots.txt',
      reason: 'Why robots.txt is ignored',
      userAgent: 'User-Agent',
      renderPerHost: 'Pages rendered at once',
    },
    hints: {
      host: 'The host name only, in lower case, such as www.example.org: no https://, port or path.',
      preset: 'A preset fills every setting below; a setting you fill in overrides it. Empty settings follow the preset.',
      requestsPerSecond: 'Up to the deployment’s ceiling (50 by default).',
      maxConnections: 'Up to the deployment’s ceiling (16 by default).',
      maxRetryAfterSeconds: 'Up to 3,600. The website’s own wait is always kept up to this.',
      reason: 'Required. For example: own site, web team consent 2026-11-10.',
      userAgent: 'Empty: UmeaKommunBot/1.0. Any text, also a browser’s. The robots.txt rules for UmeaKommunBot still apply.',
      renderPerHost: 'For websites fetched with a browser.',
    },
    options: {
      fromPreset: 'As the preset',
      honour: 'Follow it',
      ignore: 'Ignore it',
      yes: 'Yes',
      no: 'No',
      source: 'Only in the source’s night window',
      any: 'Any time',
      breakerDefault: 'Default (pause 30 minutes when half of the last 100 answers fail)',
      breakerOff: 'Off',
      breakerCustom: 'Custom',
      respect: 'Respect',
      ignoreRobots: 'Ignore, with a reason',
    },
    apply: 'Apply',
    remove: 'Remove host',
    hostInvalid: 'Enter a host name such as www.example.org.',
    hostTaken: 'This host already has a row.',
    reasonRequired: 'Say why robots.txt is ignored.',
    unsaved: 'Changes in the table are saved with the section.',
    otherSettings: 'Other settings (JSON)',
    otherHint: 'Every setting of the section except the host politeness, which the table below edits.',
    differ: {
      rate: (n: number) => `${n} requests a second`,
      connections: (n: number) => `${n} connections`,
      crawlDelayIgnored: 'Crawl-delay ignored',
      crawlDelayHonoured: 'Crawl-delay followed',
      latencyOn: 'slows down when slow',
      latencyOff: 'does not slow down when slow',
      anyTime: 'any time',
      sourceWindow: 'night window only',
      maxRetryAfter: (n: number) => `waits at most ${n} s when asked to`,
      maxFactor: (n: number) => `slows down at most ×${n}`,
      breakerOff: 'circuit breaker off',
      breaker: (threshold?: number, minutes?: number) =>
        `circuit breaker ${threshold ?? 0.5} of answers, pause ${minutes ?? 30} min`,
      userAgent: (ua: string) => `User-Agent “${ua}”`,
      renderPerHost: (n: number) => `${n} pages rendered at once`,
    },
  },
  organisation: {
    memberGroups: 'Member groups',
    noMemberGroups: 'No member groups',
    gatewayLink: 'Edit member groups in the AI gateway',
    sharing: 'How its knowledge bases are shared',
    department: 'Only our department',
    selected: 'Selected departments',
    municipality: 'Whole organisation',
    sharedWith: 'Departments shared with',
    /** The Knowledge bases column (admin design §5.7): kept to the department, and shared with others or everyone. */
    summary: (own: number, shared: number) => `${own} own · ${shared} shared`,
  },
  gatewayModels: {
    limitsSource: 'Limits from',
    limitsSources: { catalog: 'AI gateway', manual: 'Manual' } as Record<string, string>,
    tabs: { label: 'Models and embedding', models: 'Models', embedding: 'Embedding' },
    showTest: 'Show test models',
    showTestHint: (count: number) => `${count} of the AI gateway’s models are the test gateway’s (fake-…).`,
    limits: 'Limits',
    limitsFromGateway: 'The AI gateway sends this model’s limits, so they cannot be changed here.',
    gateway: 'AI gateway',
    version: 'Version',
    unknownVersion: 'Unknown',
    features: 'Features',
    noFeatures: 'None',
    /** The Integration API read-back (#654, admin design §4.5, §8.6): cost and budgets from the AI gateway. */
    readback: 'Cost and budgets from the AI gateway',
    readbackOff: 'Off: the gateway names no Integration API address (its FORS_INTEGRATION_API_URL), so cost cards show the platform’s own figures only.',
    readbackOn: 'On: no refusal since the admin service started.',
    readbackFailed: (reason: string, status: number | null, at: string) => `Not read at ${at}: ${reason}${status ? ` (HTTP ${status})` : ''}.`,
    readbackReasons: {
      unauthorized: 'the AI gateway refused the admin service’s credential key',
      scope_missing: 'the admin service’s credential key lacks the scope usage.read',
      rate_limited: 'too many reads for the key; it passes by itself',
      not_found: 'the key is not one of the integration’s keys',
      unavailable: 'no answer from the AI gateway (address, network or certificate)',
      failed: 'the AI gateway answered with an error',
    } as Record<string, string>,
    readbackHelp: 'What each reason means and how to fix it: the runbook, “The read-back’s reasons”.',
  },
  form: {
    create: 'Create',
    save: 'Save',
    createTitle: (what: string) => `New: ${what.toLowerCase()}`,
    saved: 'Saved',
    none: '(none)',
    // Swedish until stream A's GenericForm.spec.ts asserts the label instead of the text (#319).
    required: 'Fyll i fältet.',
    invalidJson: 'Det här är inte giltig JSON.',
    invalidNumber: 'Enter a number.',
    invalidDate: 'Enter a date and time.',
    listHint: 'One value per line.',
    jsonHint: 'JSON; the server checks the content.',
    membersAbove: 'The settings above are not repeated here.',
    advancedJson: 'Advanced: edit as JSON',
    advancedJsonHint: 'The settings that have no field of their own yet.',
    secretOnce: 'The key is shown only now. Copy it and store it safely.',
    copy: 'Copy',
    copied: 'Copied',
    id: 'ID',
    deleted: 'Deleted',
  },
} as const

/** The Apps and keys page (admin design §5.9, §5.9.1); the API and the code say client. */
export const PLATFORM_CLIENTS = {
  lead: 'The apps that use the platform, each with its own keys and the assistants it offers.',
  add: 'Add app',
  empty: 'No app yet. Use Add app to connect one.',
  columns: { name: 'Name', kind: 'Type', ceiling: 'Information class', activeKeys: 'Active keys', lastUsed: 'Last used' },
  neverUsed: 'Never used',
  /** The badge of an app that is switched off; an enabled app shows none. */
  off: 'Off',
  /** One card per client kind in the Add app drawer's first step. */
  kinds: {
    'open-webui': { title: 'Open WebUI', description: 'The chat for staff: Open WebUI calls the platform with one key and forwards who the user is.' },
    integration: { title: 'Integration', description: 'Another system that calls the API with its own key, for example a website’s search.' },
    internal: { title: 'Internal', description: 'The platform’s own tools, which may see every information class.' },
    widget: { title: 'Website widget', description: 'A chat box on a public website, with a key that may be seen.' },
    'own-client': { title: 'Own client', description: 'A chat app the organisation builds itself, signed in as the user.' },
    teams: { title: 'Microsoft Teams', description: 'The assistants as a bot in Teams.' },
    'mcp-client': { title: 'MCP client', description: 'AI tools that search the knowledge bases over MCP.' },
    'entra-app': { title: 'Entra app', description: 'An app that signs in with Microsoft Entra ID instead of a key.' },
  } as Record<string, { title: string; description: string }>,
  later: 'Later',
  /** A kind the deployment sets up itself (identity design §5.2, M-17 C4): not added here. */
  byDeployment: 'Set up by the deployment',
  managed: 'Managed by the deployment',
  managedNote: 'The deployment made this app and keeps its keys. Its settings and the assistants it offers are edited here; its keys change only with a new deployment.',
  steps: { kind: 'Type', fields: 'Settings', assistants: 'What it may use', firstKey: 'First key' },
  step: (n: number, total: number, title: string) => `Step ${n} of ${total}: ${title}`,
  next: 'Next',
  back: 'Back',
  create: 'Create app',
  kindRequired: 'Choose a type.',
  nameRequired: 'Enter a name.',
  fields: {
    name: 'Name',
    classificationCeiling: 'Information class',
    storesHistory: 'Stores chat history',
    clientRetentionDays: 'Feedback kept (days)',
    oAuthClientId: 'OAuth client ID',
    portalUrl: 'Portal URL',
    isEnabled: 'Enabled',
  },
  hints: {
    classificationCeiling: 'The highest information class the app may receive.',
    managedName: 'The deployment finds this app by its name, so it cannot be changed.',
    clientRetentionDays: 'How long the feedback copied from Open WebUI is kept.',
    oAuthClientId: 'The azp of the app’s tokens.',
    portalUrl: 'Where users open the app; the assistant page links to it.',
  },
  historySensitive: 'An app that keeps chat history cannot be sensitive.',
  firstKey: {
    create: 'Create a key now',
    hint: 'Made with the app. More keys can be added when you open the app.',
    name: 'Key name',
    defaultName: (client: string) => `${client} key`,
  },
  created: (name: string) => `${name} has been added`,
  /** Step 3 and the drawer's list: the assistants the app offers (admin design §5.9.1). */
  assistants: {
    title: 'Assistants this app offers',
    hint: 'People and systems that use this app see the assistants you tick.',
    search: 'Search assistants',
    none: 'There are no assistants yet. You can add them to this app later.',
    noMatch: 'No assistant matches the search.',
    nothingPicked: 'This app can’t use any assistant yet.',
    published: 'Published',
    draft: 'Not published',
    aboveCeiling: 'Above this app’s information class',
    save: 'Save assistants',
    saved: 'The assistants have been saved.',
  },
  /** "How to connect" (admin design §5.9.1): what the app's owner needs, each with a copy button. */
  connect: {
    title: 'How to connect',
    address: 'API address',
    noAddress: 'Ask the platform team for kalla-api’s address.',
    key: 'Key',
    keyHeader: 'Sent as the header Authorization: Bearer <key>.',
    noKey: 'No key was made. Add one under Keys when you open the app.',
    showKey: 'Use Show key under Keys to see a key again.',
    models: 'Model names',
    modelsHint: 'Each assistant is a model; the app sends its name as model.',
    noModels: 'No assistant yet, so there is no model to call. Tick one under Assistants this app offers.',
    notPublished: 'not published yet',
    example: 'Try it',
    copyExample: 'Copy the command',
    copyAddress: 'Copy the address',
    copyModel: 'Copy the name',
    openWebUi: 'The deployment connects Open WebUI by itself: its key is generated and registered when the stack starts. Choose the assistants it offers above.',
    details: 'Details',
    clientId: 'App ID',
  },
  facts: { title: 'Facts', kind: 'Type', updated: 'Updated' },
  settings: 'Settings',
  save: 'Save',
  saved: 'Saved',
  keys: {
    title: 'Keys',
    newKey: 'New key',
    newTitle: 'New key',
    editTitle: (name: string) => `Key: ${name}`,
    empty: 'No key yet.',
    columns: { name: 'Name', status: 'Status', expiresAt: 'Expires', lastUsed: 'Last used', actions: 'Actions' },
    never: 'Never',
  },
  /** The page's tabs (admin design §5.9.1): the apps, and every key with its app. */
  tabs: { label: 'Apps and keys', apps: 'Apps', keys: 'All keys' },
  allKeys: {
    columns: { name: 'Key', app: 'App', status: 'Status', expiresAt: 'Expires', lastUsed: 'Last used' },
    status: 'Status',
    anyStatus: 'Any status',
    empty: 'No key yet. Keys are made with an app, or under Keys when you open one.',
    noMatch: 'No key has this status.',
  },
  keyStatus: {
    active: 'Active',
    'in-grace-period': 'In grace period',
    expired: 'Expired',
    revoked: 'Revoked',
    disabled: 'Disabled',
  } as Record<string, string>,
  rotate: {
    title: 'Rotate key',
    consequence: 'A new secret replaces this key. Choose what happens to the old one.',
    mode: 'The old key',
    immediately: 'Stops working at once',
    grace: 'Keeps working for 24 hours',
  },
} as const

/** The key form (admin design §5.9), in a client's drawer and on the Keys page. */
export const KEY_FORM = {
  name: 'Name',
  nameRequired: 'Enter a name.',
  restrictions: 'Restrictions',
  restrictionsHint: 'Optional: a description, a team for the costs, limits, an expiry, addresses and a rate limit.',
  description: 'Description',
  team: 'Team',
  noTeam: '(no team)',
  teamFixed: 'The team is set when the key is made.',
  assistants: 'Limit to assistants',
  collections: 'Limit to knowledge bases',
  scopeHint: 'Empty: every assistant this app offers.',
  collectionsHint: 'Empty: every knowledge base the app may search.',
  noAssistants: 'This app offers no assistant yet.',
  noCollections: 'There are no knowledge bases.',
  notOffered: 'no longer offered by this app',
  expiresAt: 'Expires',
  expiresHint: 'Empty: never expires. The key stops working at the end of the day.',
  allowedIpRanges: 'Allowed IP ranges',
  ipHint: 'One per line, such as 10.0.0.0/8. Empty: any address.',
  requestsPerMinute: 'Requests per minute',
  isEnabled: 'Enabled',
  create: 'Create key',
  save: 'Save',
} as const

export const SOURCE_PAGE = {
  settings: 'Settings',
  addresses: 'Addresses',
  startAddresses: 'Start addresses',
  sitemaps: 'Sitemaps',
  maxPages: 'Maximum number of pages',
  schedule: 'Fetched again',
  scheduleDefault: (schedule: string) => `${schedule} (the platform default)`,
  nextRun: 'Next scheduled fetch',
  nextRunDue: 'Due now',
  nextRunPaused: 'None: the source is paused',
  pause: 'Pause',
  resume: 'Resume',
  pausedBadge: 'Paused',
  paused: 'The source is paused: it is not fetched on schedule until you resume it. A fetch that is already running finishes.',
  pausedNotice: 'The source is paused.',
  resumed: 'The source runs on schedule again.',
  pauseConflict: 'Someone else changed the source. It has been reloaded; try again.',
  syncNow: 'Fetch now',
  /** An upload source's primary action (admin design §5.5.3). */
  uploadFiles: 'Upload files',
  syncStarted: 'Fetching has started.',
  alreadyRunning: 'A fetch is already running.',
  runs: 'Runs',
  noRuns: 'No run yet. Choose Fetch now.',
  started: 'Started',
  run: 'Run',
  state: 'State',
  counts: 'Result',
  runCounts: (added: string, updated: string, deleted: string) => `${added} added, ${updated} changed, ${deleted} removed`,
  runFailed: (failed: string) => `${failed} failed`,
  more: 'Show more',
  pii: 'Personal data',
  /** The card of kept documents and quarantined files (admin design §5.7). */
  heldAndQuarantined: 'Held and quarantined',
  piiNone: 'No documents with personal data.',
  piiHeld: 'Kept out of the search',
  piiLive: 'Searchable',
  piiNotApplies: 'Applies only to public knowledge bases.',
  piiTypes: PREVIEW.piiTypes,
  piiFlaggedFor: 'Flagged for',
  piiCounts: 'Personal data found',
  piiCount: (type: string, count: string) => `${type}: ${count}`,
  /** The folded report's summary (admin design §5.5.3), e.g. "Personal data (50 documents, 4 flagged)". */
  piiSummary: (documents: number, flagged: number) =>
    `Personal data (${formatNumber(documents)} ${documents === 1 ? 'document' : 'documents'}, ${formatNumber(flagged)} flagged)`,
  piiDocument: 'Document',
} as const

export const RUN_STATE_LABEL: Record<string, string> = {
  running: 'Running',
  succeeded: 'Done',
  degraded: 'Done with remarks',
  failed: 'Failed',
  'awaiting-deletion-confirmation': 'Waiting for a deletion decision',
  cancelled: 'Cancelled',
}

export const RUN_PAGE = {
  title: 'Run',
  /** A run whose report says `malwareScan: "off"` (admin design §5.5.7, #535). */
  notScanned: 'Files in this run were not scanned for malware',
  added: 'New',
  updated: 'Changed',
  unchanged: 'Unchanged',
  deleted: 'Removed',
  failed: 'Failed',
  complete: 'The whole website was gone through.',
  incomplete: 'The website was not gone through completely:',
  seeds: (resolved: number, all: number) => `${resolved} of ${all} start addresses answered`,
  items: 'Documents in the run',
  onlyFailed: 'Only failed',
  noItems: 'No documents to show.',
  document: 'Document',
  outcome: 'Outcome',
  reason: 'Reason',
  more: 'Show more',
  politeness: 'Websites fetched with their own politeness',
  render: 'Pages fetched with a browser',
  rendered: 'Rendered',
  renderedEmpty: 'Rendered with no main text',
  renderFailures: 'Render failures',
  keptFromLastGood: 'Kept from their last good content',
  robotsIgnored: (reason: string) => `robots.txt ignored: ${reason}`,
} as const

/** A running run's progress on the run and source pages (#803; admin design §5.4 step 6). */
export const RUN_PROGRESS = {
  title: 'Progress',
  phase: {
    list: 'Finding pages',
    fetch: 'Fetching and processing pages',
    reconcile: 'Finishing up',
  } as Record<string, string>,
  handled: (n: string) => `${n} handled`,
  waiting: (n: string) => `${n} waiting`,
  found: (n: string) => `${n} found`,
  foundOfLimit: (n: string, limit: string) => `${n} found (limit ${limit})`,
  limitHit: 'The page limit was reached; no more pages are added.',
  seedsFailed: (failed: number, all: number) => `${failed} of ${all} start addresses did not answer`,
  refreshing: 'Updates while the run is going.',
} as const

/** Cancel run on the run and source pages (#488 part 3; engine design §10.1). */
export const CANCEL_RUN = {
  action: 'Cancel run',
  cancelling: 'Cancelling the run…',
  keep: 'Keep running',
  title: 'Cancel this run?',
  consequence:
    'The run stops: its queued and running jobs are cancelled, and a document in progress is not saved. What the run has already saved stays. ' +
    'The next scheduled run or Fetch now starts a new run.',
  done: 'The run was cancelled.',
  failed: (reason: string) => `The run could not be cancelled: ${reason}`,
} as const

/** The structured diff of two assistant versions (admin design §4.5, §5.5.4; B-56). */
export const VERSION_DIFF = {
  nothing: 'Nothing differs.',
  settings: 'Settings',
  setting: 'Setting',
  before: 'Before',
  after: 'After',
  none: '(none)',
  /** Setting names in plain words; any other is shown by its path. */
  names: {
    model: 'Model',
    'notFound.links': 'Not-found links',
  } as Record<string, string>,
  knowledge: 'Knowledge bases',
  added: (name: string) => `Added: ${name}`,
  removed: (name: string) => `Removed: ${name}`,
  topics: (name: string, from: string, to: string) => `${name}: topics ${from} → ${to}`,
  allTopics: 'all topics',
  unknownCollection: 'A deleted knowledge base',
  skills: 'Skills',
  unknownSkill: 'A skill you cannot see',
  excludedTools: (name: string, from: number, to: number) => `${name}: excluded tools ${from} → ${to}`,
  instructions: 'Instructions',
  notFoundSv: 'Not found text (sv)',
  notFoundEn: 'Not found text (en)',
  tooLong: 'Changed. The text is too long to show line by line (over 20,000 characters).',
  inserted: 'Added line',
  deleted: 'Removed line',
} as const

/** An assistant's test questions and their report (admin design §7.2, §7.4; B-57). */
/** The Quality tab's latest answer evaluation (admin design §5.5.4, processing §14.8; B-58). */
export const ANSWER_EVALUATION = {
  title: 'Answer evaluation',
  lead: 'Each night the published version answers test questions of its knowledge bases, and a judge checks the answers against the sources they cite.',
  off: 'The nightly answer evaluation is switched off on the Settings page. The figures below are from the last run.',
  offNoRun: 'The nightly answer evaluation is switched off on the Settings page.',
  noRun: 'No answer evaluation yet. It runs each night once the published version’s knowledge bases have test questions.',
  ranOn: (date: string, version: number) => `Last run ${date}, version ${version}`,
  faithfulness: 'Faithfulness',
  faithfulnessHint: 'Claims in the answers that the cited sources support',
  citationPrecision: 'Citation precision',
  citationPrecisionHint: 'Cited sources that support a claim',
  questions: 'Questions',
  found: 'Expected source cited',
  comparedTo: (value: string, date: string) => `${value} on ${date}`,
  changes: (better: number, worse: number) => `${better} better, ${worse} worse than the run before`,
  uncited: 'Answers without a citation in chat',
  uncitedValue: (rate: string, uncited: number, answered: number, days: number) => `${rate} (${uncited} of ${answered} answers, last ${days} days)`,
  uncitedNone: (days: number) => `No answers in chat in the last ${days} days`,
} as const

/** Publish draft's dialog (admin design §5.5.4, B-82). */
export const PUBLISH_DIALOG = {
  title: (n: number) => `Publish the draft over version ${n}?`,
  titleFirst: 'Publish the assistant?',
  first: 'Nothing is published yet: the draft becomes version 1 and the apps that offer the assistant start using it.',
  changes: (n: number) => `What changes against version ${n}`,
  refusals: 'Fix these before you publish',
  notes: 'Worth knowing',
  confirmGeneralKnowledge: 'Publish with general knowledge on this public assistant',
  confirmGeneralKnowledgeHint: 'The public may get general answers that are wrong for your organisation.',
  testRun: (cost: string) => `Publishing runs the test questions. ${cost}`,
  publish: 'Publish',
} as const

export const ASSISTANT_TESTS = {
  lead: 'Questions the assistant should answer in a certain way. They run after every publish, and when you run them. The result is advice: nothing is blocked.',
  empty: 'No test questions yet. Add a few questions people really ask, and say what a good answer does.',
  add: 'Add test question',
  edit: 'Edit test question',
  saveFromTest: 'Save as test question',
  question: 'Question',
  expectedBehaviour: 'What a good answer does',
  expectedBehaviourHint: 'In your own words, for example: "Refers to the contact centre and gives no fee." An AI judge compares the answer with this.',
  expectedDocument: 'A document the answer should cite (optional)',
  expectedDocumentHint: 'Pick a knowledge base, then search the document by its title.',
  knowledgeBase: 'Knowledge base',
  searchDocument: 'Search by title',
  noDocument: 'No document',
  removeDocument: 'Remove the document',
  pick: (title: string) => `Pick ${title}`,
  choose: 'Choose',
  save: 'Save',
  expectedPhrase: 'A phrase the answer should contain (optional)',
  expectedPhraseHint: 'Upper and lower case do not matter.',
  questionRequired: 'Enter the question.',
  behaviourRequired: 'Say what a good answer does.',
  saved: 'The test question has been saved.',
  deleted: 'The test question has been removed.',
  remove: 'Remove',
  deleteTitle: 'Remove the test question?',
  deleteConsequence: 'Earlier runs keep it as it was asked.',
  documentDeleted: 'The expected document has been deleted.',
  documentUnlinked: 'The expected document is not in a knowledge base the assistant uses.',
  count: (n: number) => `${n} of 30 test questions`,
  run: 'Run test questions',
  runOn: 'Run on',
  runTargets: { Draft: 'The draft', Published: 'The published version' } as Record<'Draft' | 'Published', string>,
  cost: (questions: number) => `${questions} questions: about ${questions * 2} model calls (one answer and one judgement each).`,
  started: 'The test questions are running. The report shows here when they are done.',
  running: (done: number, total: number) => `Running… ${done} of ${total} questions`,
  report: 'Latest report',
  noReport: 'No run yet.',
  summary: (questions: number, asExpected: number) => `${questions} test questions · ${asExpected} as expected`,
  previous: (version: number, asExpected: number) => `(version ${version}: ${asExpected})`,
  changes: (worse: number, better: number) => `${worse} worse, ${better} better`,
  ranOn: (version: number, when: string) => `Version ${version}, ${when}`,
  changed: 'Questions that changed',
  all: 'All questions',
  asExpected: 'As expected',
  notAsExpected: 'Not as expected',
  better: 'Better than before',
  worse: 'Worse than before',
  answer: 'Answer',
  checks: { true: 'The document and phrase were found.', false: 'The document or phrase was missing.' } as Record<string, string>,
  verdicts: { pass: 'The judge: as expected', fail: 'The judge: not as expected', unsure: 'The judge: unsure' } as Record<string, string>,
  notAnswered: 'Not answered',
  keep: 'Keep',
  restorePrevious: (version: number) => `Restore version ${version}`,
  restoreConsequence: (version: number) => `Version ${version} is published again as a new version. Your draft is kept.`,
  about: 'About the test questions',
  aboutText: 'Each question is answered once, as the test panel answers it. An AI judge compares the answer with what a good answer does; it can be wrong, so read the answer when the result surprises you. The checks for a document and a phrase are exact. Nothing is blocked by the result.',
} as const

/** Run item outcomes as the worker writes them; an unknown one is shown as written. */
export const RUN_OUTCOME_LABEL: Record<string, string> = {
  added: 'New',
  updated: 'Changed',
  unchanged: 'Unchanged',
  deleted: 'Removed',
  failed: 'Failed',
  skipped: 'Skipped',
}

export const ASSISTANTS = {
  lead: 'An assistant answers questions from one or more knowledge bases.',
  empty: 'No assistant yet. Create one when you have a knowledge base.',
  create: 'Create assistant',
  list: 'Assistants',
  name: 'Name',
  nameRequired: 'Enter a name.',
  department: 'Department',
  level: 'Information class',
  levelRequired: 'Choose an information class.',
  description: 'Description',
  descriptionHint: 'What the assistant helps with. Shown to the users.',
  contactName: 'Contact person',
  contactEmail: 'Contact person’s email',
  template: 'Start from',
  templateNone: 'No template: the platform’s default instructions',
  chooseDepartment: 'Choose a department',
  templateHint: 'The template’s instructions and not-found texts are copied into the first draft, where you can change them. A later change to the template does not change this assistant.',
  published: 'Published',
  draftOnly: 'Draft only',
  archived: 'Archived',
  generalKnowledge: 'General knowledge',
  created: (name: string) => `The assistant ${name} has been created.`,
  collections: 'Knowledge bases',
  noCollections: 'None',
  model: 'Model',
  noModel: 'Not chosen',
  questions7d: 'Questions, 7 days',
  publishedVersion: (version: number) => `Version ${version}`,
  /** After the published version's date when the draft differs (admin design §5.7). */
  draftHasChanges: 'draft has changes',
} as const

export const ASSISTANT = {
  /** The five tabs (admin design §5.5.4, UX pass UX3 C), each named in `?tab=`. */
  tabs: { build: 'Build', quality: 'Quality', versions: 'Versions', access: 'Access', usage: 'Usage' },
  /** The test panel beside the draft; folded under it below 1,280 px and a sheet on a phone (§5.5.4 *Build*). */
  testPanelTitle: 'Test',
  testsSavedDraft: 'Tests the saved draft. Save to try your changes.',
  answerReady: (outcome: string) => `The answer is ready: ${outcome}.`,
  tryDraft: 'Try the draft',
  storageTitle: 'Storage of conversations',
  /** *Check access*, folded at the end of *Access* as a tool for when something is wrong (§5.5.4). */
  checkAccessFold: 'Check access: why someone can or cannot use it',
  tabsLabel: 'Parts of the assistant',
  /** On *Access*, with a copy button, not in the page's subtitle (admin design §5.7). */
  modelNameLabel: 'Model name',
  modelNameHint: 'Apps choose the assistant by this name, for example in Open WebUI’s list of models.',
  copyModelName: 'Copy the model name',
  publishedVersion: (n: number) => `Published: version ${n}`,
  advanced: 'Advanced: model, follow-up questions, history, length',
  advancedHint: 'Leave a field empty to use the platform default.',
  model: 'Language model',
  modelHint: 'The models the AI gateway offers.',
  topK: 'Number of passages the search gives the model',
  rerank: 'Rerank the search results',
  rerankOptions: { '': 'Off', chat: 'With a language model', gateway: "With the AI gateway's rerank model" } as Record<string, string>,
  rerankHint: 'Off by default. Turn it on when the evaluation shows better answers; each question then takes longer and costs one more model call.',
  rerankNone: 'The platform has no rerank model, so the search results keep their plain ranking. This is the normal setup; nothing is missing.',
  rerankMissing: 'The platform has no model for this choice at the moment, so the search results keep their plain ranking until it has one.',
  condense: 'Rewrite follow-up questions so that they can be searched on their own',
  historyMessages: 'Earlier messages the model sees',
  maxOutputTokens: 'Longest answer, in tokens',
  contextTokens: 'Context size, in tokens',
  /** Answer length (Decisions "Answer length from the model", admin design §5.5.4). */
  useModelLimit: 'Use the model’s limit',
  modelLimit: (tokens: string) => `Model limit: ${tokens} tokens`,
  modelLimitUnknown: 'Model limit unknown: the provider’s default applies. A platform administrator can enter it under Gateway models.',
  lengthStopped: 'The answer stopped at the length limit.',
  /** The test turn's cost over all its model calls (admin design §4.9), e.g. "Cost: 0,0012 USD (estimated)". */
  testCost: (cost: string, estimated: boolean) => (estimated ? `Cost: ${cost} USD (estimated)` : `Cost: ${cost} USD`),
  /** A cost that rounds to 0,0000 but is not nothing (#625 review): a cheap turn must not look free. */
  costBelow: (smallest: string) => `< ${smallest}`,
  maxTokensSent: (tokens: string | null, source: string) =>
    tokens === null ? 'Answer length: the provider’s default (no limit sent)' : `Answer length: at most ${tokens} tokens (${source})`,
  maxTokensSources: {
    override: 'the assistant’s setting', model: 'the model’s limit', provider: 'the provider’s default', ceiling: 'the platform’s ceiling',
  } as Record<string, string>,
  answerCeiling: (tokens: string) => `Platform ceiling: ${tokens} tokens. Every assistant’s answers stop there, this one’s included.`,
  temperature: 'Temperature (0 to 1; lower gives more predictable answers)',
  language: 'Answer language',
  languages: { '': 'Platform default', auto: 'The language of the question', sv: 'Always Swedish' } as Record<string, string>,
  rangeInvalid: (min: number, max: number) => `Enter a number from ${min} to ${max}, or leave it empty.`,
  noModel: 'Choose a model',
  prompt: 'Instructions',
  promptHint: 'How the assistant should answer, for example tone and what it should not answer.',
  collections: 'Knowledge bases',
  collectionsHint: 'Knowledge bases that are not published only work in Test.',
  noCollections: 'No knowledge base is linked yet.',
  addCollection: 'Add knowledge base',
  pickerTitle: 'Add a knowledge base',
  pickerViews: { mine: 'Ours', shared: 'Shared with us', all: 'All' },
  pickerEmpty: 'No knowledge base to add here.',
  pickerDocuments: (n: string) => `${n} documents`,
  pickerAdd: (name: string) => `Add ${name}`,
  sharedFrom: (owner: string) => `${owner}, shared`,
  limitTopics: 'Limit to topics (empty: all topics)',
  limitTopicsAction: 'Limit to topics',
  allTopicsShort: 'all topics',
  topicCount: (n: number) => `${n} ${n === 1 ? 'topic' : 'topics'}`,
  linkMenu: (name: string) => `Actions for ${name}`,
  removeLink: 'Remove',
  addTopic: 'Add topic',
  noTopicChoice: 'Choose a topic',
  removeTopic: (topic: string) => `Remove the topic ${topic}`,
  /** The draft form's lead on Build (admin design §5.5.4 Wording, UI4 B): what saving does. */
  draftLead: {
    unpublished: 'Saving keeps a draft; publish it to make the assistant available.',
    published: (n: number) => `Saving starts a draft from version ${n}; version ${n} stays live until you publish.`,
    changed: (n: number) => `Draft changed since version ${n}.`,
  },
  draftSaved: 'The draft has been saved.',
  warnings: 'Fix this before you publish',
  /** The header's one primary action (admin design §5.7). */
  publish: 'Publish draft',
  /** Beside it: the draft against the published version (§5.5.4). */
  compareWithPublished: 'Compare with published',
  published: (n: number) => `Version ${n} is published.`,
  baseChangedTitle: 'Publish a draft based on an older version?',
  baseChangedLead: 'A version was restored after this draft was started. Publishing replaces the published version with these changes:',
  publishAnyway: 'Publish anyway',
  compare: 'Compare',
  /** A version row's ⋯ menu (admin design §5.5.4). */
  versionMenu: (n: number) => `More actions for version ${n}`,
  compareTitle: (from: number, to: string) => `Version ${from} compared with ${to}`,
  compareDraft: 'the draft',
  compareVersion: (n: number) => `version ${n}`,
  question: 'Question',
  ask: 'Test',
  askHint: 'The test uses the draft and is not saved.',
  answer: 'Answer',
  raw: 'Answer from the model before filtering',
  sources: 'Sources in the search',
  cited: 'Cited',
  notPublished: 'not published',
  gateway: (model: string, residency: string, ms: string) => `${model} · ${RESIDENCY_LABEL[residency] ?? residency} · ${ms} ms`,
  outcome: {
    answered: 'Answered', answeredgeneral: 'Answered from general knowledge', notfound: 'Found nothing', unavailable: 'The search was not available',
  } as Record<string, string>,
  generalKnowledge: 'General knowledge',
  generalKnowledgeLevels: {
    off: { label: 'Off: only the knowledge bases', help: 'Answers only from the knowledge bases; when they have nothing, it says so and shows the contact links.' },
    supplement: {
      label: 'Supplement: knowledge bases first, general knowledge for explanations',
      help: 'May use general knowledge to explain terms in an answer from the knowledge bases; when they have nothing, it says so and shows the contact links.',
    },
    fallback: {
      label: 'Fallback: as Supplement, and answer from general knowledge when nothing is found',
      help: 'As Supplement, and when the knowledge bases have nothing it answers from general knowledge, marked as such, with the contact links.',
    },
    open: {
      label: 'Open: knowledge bases and general knowledge',
      help: 'Uses the knowledge bases and general knowledge freely; answers from general knowledge are marked, with the contact links.',
    },
  } as Record<string, { label: string; help: string }>,
  generalKnowledgePublicWarning: 'Not recommended for a public assistant: the public may get general answers that are wrong for your organisation.',
  generalKnowledgeConfirm: 'This public assistant uses general knowledge. The public may get general answers that are wrong for your organisation. Go ahead anyway?',
  generalKnowledgeBadge: 'General knowledge',
  generalKnowledgeNames: { off: 'Off', supplement: 'Supplement', fallback: 'Fallback', open: 'Open' } as Record<string, string>,
  testGeneralKnowledge: 'General knowledge in this test',
  testGeneralKnowledgeHint: 'An app may ask for a stricter level per chat, never a looser one. Choose one to test it.',
  testGeneralKnowledgeOwn: (level: string) => `The assistant’s level (${level})`,
  testGeneralKnowledgeRan: (level: string) => `General knowledge: ${level}`,
  audience: 'Apps that offer the assistant',
  audienceHint: 'Users see the assistant in the apps you choose.',
  openIn: (client: string) => `Open in ${client}`,
  whoCanUse: 'Who can use it',
  whoCanUseNone: 'Nobody yet: choose an app below and save.',
  /** "Who can use it" in plain words per client kind (admin design §5.5.4). */
  whoByKind: {
    'open-webui': (name: string) => `${name}: everyone who can sign in to it.`,
    integration: (name: string) => `${name}: the system that uses the app’s key, and the people it serves.`,
    'mcp-client': (name: string) => `${name}: the tools that connect with the app’s key.`,
  } as Record<string, (name: string) => string>,
  whoFallback: (name: string) => `${name}: everyone the app lets in.`,
  audienceSaved: 'The audience has been saved.',
  noClients: 'There are no apps yet. A platform administrator adds them under Apps and keys.',
  connectApp: 'Connect a new app',
  archived: 'Archived',
  copy: 'Copy',
  copyTitle: 'Copy the assistant',
  copyLead: 'A new assistant whose draft is this one’s published version (its draft when never published). Who may use it, its key and its history are not copied.',
  copyName: (name: string) => `${name} (copy)`,
  copyDepartment: 'Department of the copy',
  copied: (name: string) => `The copy ${name} has been created. Check its draft before publishing.`,
  /** what the copy left out, said after the copied notice. */
  copyLeftOut: (links: number, documents: number) =>
    [
      links ? `${links === 1 ? '1 knowledge base' : `${links} knowledge bases`} not shared with its department ${links === 1 ? 'was' : 'were'} left out.` : '',
      documents ? `${documents === 1 ? '1 test question' : `${documents} test questions`} lost ${documents === 1 ? 'its' : 'their'} expected document.` : '',
    ].filter(Boolean).join(' '),
  archive: 'Archive',
  archiveTitle: 'Archive the assistant?',
  archiveConsequence: 'The assistant disappears from all clients. Versions, audience and statistics are kept, and you can bring it back.',
  archivedDone: 'The assistant has been archived.',
  unarchive: 'Bring back',
  unarchivedDone: 'The assistant is offered again with the same published version.',
  versionsLead: 'Every publication becomes a new version. Restore publishes an earlier version again as a new version.',
  noVersions: 'No versions yet.',
  version: 'Version',
  versionState: 'State',
  versionStates: { draft: 'Draft', published: 'Published', superseded: 'Earlier' } as Record<string, string>,
  versionBy: 'Published by',
  versionWhen: 'When',
  restoredFrom: (n: number) => `restored from version ${n}`,
  restore: 'Restore',
  restoreTitle: (n: number) => `Restore version ${n}?`,
  restoreConsequence: (n: number) => `Version ${n} is published again as a new version. Your draft is kept.`,
  restored: (n: number) => `Version ${n} is published.`,
  storageLead: 'How conversations with the assistant are saved. The information class decides what is allowed.',
  historyMode: 'History',
  historyModes: { none: 'Questions and answers are not saved' } as Record<string, string>,
  retentionDays: 'Number of days that details about the conversations are kept',
  retentionHint: (max: number) => `At most ${max} days for the information class.`,
  retentionInvalid: (max: number) => `Enter a whole number from 1 to ${max}.`,
  storageSaved: 'The storage has been saved.',
} as const

/** The deletion decision on the run page and Kept documents on the source page (admin design §5.5.3, connectors §13). */
export const DELETIONS = {
  title: 'Removal waiting for a decision',
  summary: (n: string) => `${n} documents were not found in the run and have not been removed.`,
  why: (g: { percent: number; minCount: number; maxCount: number }) =>
    `The deletion guard waits for a decision before removing more than ${g.percent} % of the source’s documents (from ${g.minCount} documents) or more than ${g.maxCount} documents. Check whether the pages really are gone.`,
  examples: 'Examples',
  lastSeen: 'Last seen',
  reason: 'Reason',
  exempt: 'removed anyway',
  csv: 'Download all (CSV)',
  keep: 'Keep the documents',
  keepTitle: 'Keep the documents?',
  keepConsequence: 'The documents stay in the search and are shown under Kept documents on the source’s page. You can release them there later.',
  kept: 'The documents are kept.',
  remove: (n: string) => `Remove ${n} documents`,
  removeTitle: (n: string) => `Remove ${n} documents?`,
  removeConsequence: 'The documents are removed from the search. A page that comes back within 14 days returns with the next fetch.',
  removed: 'The documents are being removed.',
  more: 'Show more',
  held: 'Kept documents',
  heldLead: 'Documents that were kept when a removal was stopped. They are not removed even if they are not found.',
  heldEmpty: 'No kept documents.',
  heldAt: (when: string, by: string | null) => (by ? `Kept ${when} by ${by}` : `Kept ${when}`),
  release: 'Release all',
  releaseTitle: 'Release the kept documents?',
  releaseConsequence: 'Documents that are not found are proposed for removal again at the next run.',
  released: 'The documents have been released and are checked again at the next run.',
} as const

/** Test questions and the evaluation on the knowledge base's Quality tab (admin design §7.1, §7.2). */
export const EVALUATION = {
  set: 'Test questions',
  noSet: 'Test questions are created automatically when the first fetch is done (about 10–20 minutes).',
  layers: { human: 'From your organisation', generated: 'Generated' } as Record<string, string>,
  states: { active: 'Active', stale: 'Out of date', retired: 'Removed' } as Record<string, string>,
  layerCount: (active: number, stale: number, retired: number) =>
    `${active} active${stale ? ` · ${stale} out of date` : ''}${retired ? ` · ${retired} removed` : ''}`,
  generate: 'Create more',
  generateTitle: 'Create more test questions?',
  generateFirst: 'Create test questions',
  forecast: (needed: number, target: number, calls: number) =>
    `${needed} new ${needed === 1 ? 'question is' : 'questions are'} needed to reach ${target}. That is about ${calls} calls to the language model.`,
  forecastEnough: (target: number) => `The knowledge base already has ${target} active generated questions. Nothing needs to be created.`,
  forecastCost: (tokens: string, cost: string) => `Estimated ${tokens} tokens, ${cost}.`,
  forecastTokens: (tokens: string) => `Estimated ${tokens} tokens. The model’s price is unknown.`,
  forecastModel: (model: string) => `Model: ${model}`,
  forecastTopUp: 'Out-of-date questions that are found are replaced too, so there may be more.',
  generating: 'The test questions are being created. It may take a while.',
  run: 'Run evaluation',
  running: 'The evaluation is running …',
  runQueued: 'An evaluation is already running. The result is shown here when it is done.',
  runDone: 'The evaluation is done.',
  runFailed: 'The evaluation failed. Try again or contact the platform team.',
  report: 'Latest evaluation',
  noReport: 'No evaluation has been run yet.',
  kinds: { 'publish-report': 'publication', nightly: 'nightly run', 'on-demand': 'run on request' } as Record<string, string>,
  reportTitle: (kind: string, when: string) => `Evaluation · ${kind} ${when}`,
  comparedWith: (when: string) => `compared with ${when}`,
  humanLayer: (n: number) => `Test questions from your organisation · ${questionCount(n)}`,
  generatedLayer: 'Generated questions (regression)',
  recall: 'Accuracy (recall@10)',
  mrr: 'MRR',
  falseNotFound: 'Wrongly “found nothing”',
  unanswerableNotFound: 'Unrelated questions answered “found nothing”',
  change: (before: string, after: string) => `${before} → ${after}`,
  summary: (n: number, worse: number, better: number) => `${questionCount(n)} · ${worse} worse, ${better} better`,
  tooFew: 'Too few questions to compare.',
  documentGone: (n: number) =>
    n === 1 ? '1 question left out: its document was deleted' : `${n} questions left out: their documents were deleted`,
  worse: (n: number) => `Questions that got worse (${n})`,
  better: (n: number) => `Questions that got better (${n})`,
  rankChange: (before: string, after: string) => `place ${before} → ${after}`,
  notFoundRank: 'not in the top 10',
  about: 'About the evaluation',
  aboutText:
    'The evaluation gives advice and blocks nothing. The questions are put to the search, and we check whether the expected documents come among the first 10 results. Differences of a few percentage points may be chance.',
  proposal: 'Proposed limits for “found nothing”',
  proposalLead: 'The values that best separate your organisation’s questions that have an answer from those that do not.',
  proposalDistance: (value: string, wrong: number) => `Largest distance: ${value} (${wrong} ${wrong === 1 ? 'question ends' : 'questions end'} up wrong)`,
  proposalKeyword: (value: string, wrong: number) => `Lowest keyword score: ${value} (${wrong} ${wrong === 1 ? 'question ends' : 'questions end'} up wrong)`,
  useProposal: 'Use in Tune the search',
  history: 'Earlier evaluations',
  historyCaption: 'Earlier evaluations with accuracy and MRR',
  /** The trend (§7.1, B-69): the latest 30 finished runs. */
  trend: 'Accuracy over time',
  trendLead: 'The latest 30 evaluations, test questions from your organisation first. The table under the chart has the same figures.',
  trendLabel: 'Accuracy and MRR per evaluation',
  trendSeries: (layer: string, metric: string) => `${layer} · ${metric}`,
  started: 'Started',
  kind: 'Type',
  questionsCount: 'Questions',
  candidate: 'trial settings',
  unfinished: 'running',
  questions: 'Questions',
  questionsCaption: 'Test questions with layer, state and expected documents',
  question: 'Question',
  layer: 'Layer',
  state: 'State',
  expected: 'Expected documents',
  expectedNone: 'no answer expected',
  documentDeleted: 'Its expected document was deleted',
  deletedNotice: (n: number) =>
    n === 1
      ? '1 question expects a document that was deleted. It is left out of the evaluation until you choose another document or remove it.'
      : `${n} questions expect a document that was deleted. They are left out of the evaluation until you choose another document or remove them.`,
  showDeleted: 'Show them',
  deletedDocument: 'Deleted document',
  removeDeleted: 'Remove the deleted document and choose another one.',
  expectedCount: (n: number) => (n === 1 ? '1 document' : `${n} documents`),
  allLayers: 'All layers',
  allStates: 'All states',
  search: 'Search questions',
  more: 'Show more',
  add: 'Add question',
  edit: 'Edit',
  retire: 'Remove',
  retireTitle: 'Remove the question?',
  retireConsequence: 'The question is not used in coming evaluations. Earlier results are kept.',
  addTitle: 'New test question',
  editTitle: 'Edit test question',
  editGenerated: 'A generated question that you edit becomes a question from your organisation.',
  questionLabel: 'Question',
  questionRequired: 'Enter a question.',
  expectedAnswer: 'Expected answer (optional)',
  expectedDocuments: 'Expected documents',
  expectedHint: 'Documents the search should find. Choose none if the knowledge base has no answer to the question.',
  documentSearch: 'Search documents by title',
  noDocumentsFound: 'No documents were found.',
  addShort: 'Add',
  addDocument: (title: string) => `Add ${title}`,
  removeDocument: (title: string) => `Remove ${title}`,
  maxDocuments: 'At most 10 documents.',
  save: 'Save',
  saved: 'The question is being saved. It shows in the list in a moment.',
  retired: 'The question is removed from coming evaluations.',
  results: 'Questions in the evaluation',
  resultsCaption: 'Place of the expected document per question, now and last time',
  rank: 'Place now',
  previousRank: 'Place last time',
  coverage: 'Coverage',
  coverageStates: { ok: 'Answer exists', low: 'Found nothing' } as Record<string, string>,
  showResults: 'Show all questions',
  hideResults: 'Hide the questions',
} as const

/** Search settings on the collection page (admin design §7.1, V16). */
export const RETRIEVAL = {
  /** The card's title: the section of the Quality tab (admin design §5.5.2), the title inside the card (§5.12). */
  title: 'Tune the search',
  lead: 'Changes apply at once. An evaluation runs afterwards and shows the effect above, with the test questions.',
  defaultHint: (value: string) => `Empty field: the platform’s default (${value}).`,
  weights: 'Weighting',
  vectorWeight: 'Weight of meaning search',
  keywordWeight: 'Weight of keyword search',
  candidates: 'Candidates per result list',
  maxChunksPerDocument: 'Maximum number of passages per document',
  expandMaxTokens: 'Maximum number of tokens when a passage is expanded',
  coverage: 'Coverage threshold for “found nothing”',
  coverageLead: 'If the best result is further away than the limit, the assistant answers that it found nothing.',
  coverageMaxDistance: 'Largest distance',
  coverageMinKeywordScore: 'Lowest keyword score',
  coverageMinKeywordScoreHint: 'Empty field: only the distance decides.',
  recency: 'Age decay',
  recencyLead: 'Older documents of the chosen types rank lower.',
  recencyOn: 'Use age decay',
  halfLifeDays: 'Half-life in days',
  weight: 'Weight',
  kinds: 'Document types',
  kindsHint: 'Separate the types with commas, for example pdf, page.',
  invalidRange: (min: string, max: string) => `Enter a number from ${min} to ${max}.`,
  invalidInteger: (min: string, max: string) => `Enter a whole number from ${min} to ${max}.`,
  invalidPositive: 'Enter a number greater than 0, or leave the field empty.',
  invalidKinds: 'Enter at least one document type in lower-case letters, digits or hyphens.',
  proposalFilled: 'The proposal from the evaluation has been filled in. Save to use it.',
  saved: 'The search settings have been saved. An evaluation is running.',
  savedNoSet: 'The search settings have been saved.',
  tryWithout: 'Try without saving',
  tryStarted: 'A comparing evaluation is running with the new values. The result shows above, with the test questions.',
} as const

/** The setup checklist "Get started" (admin design §5.4, §5.5.2), on the start page and the collection's Overview. */
export const SETUP = {
  title: 'Get started',
  titleFor: (name: string) => `Get started: ${name}`,
  listLabel: 'Steps to get started',
  done: 'done',
  inProgress: 'in progress',
  todo: 'not done',
  steps: {
    source: 'Add source',
    sourceDone: (n: number) => (n === 1 ? 'Source added' : `${n} sources added`),
    sync: 'First fetch',
    syncRunning: 'Fetching',
    syncDone: 'First fetch done',
    questions: 'Test questions',
    questionsDone: (n: number) => `Test questions created (${n})`,
    evaluation: 'Evaluation',
    evaluating: 'Evaluation running',
    evaluated: 'Evaluation done',
    publish: 'Publish the knowledge base',
    published: 'Knowledge base published',
    assistant: 'Create assistant',
    assistantDone: 'Assistant created',
    assistantPublish: 'Publish the assistant',
    assistantPublished: 'Assistant published',
    available: 'Make available in Open WebUI',
    /** The last step without Open WebUI (`/bff/user` `openWebUi.enabled` false): an app with a key offers the assistant. */
    availableApp: 'Connect an app with a key under Apps and keys',
  },
  empty: 'You have no knowledge bases yet. Start by creating one.',
  create: 'Create knowledge base',
  allDone: 'All knowledge bases are done and available.',
  summary: (name: string, done: number, total: number) => `${name}: ${done} of ${total} steps done`,
  fold: 'Fold',
} as const

/** The audit log (admin design §9.1). */
export const AUDIT = {
  lead: 'Who changed what, and when. You see the events of your departments.',
  filters: 'Filter the audit log',
  from: 'From',
  to: 'To',
  actor: 'Who',
  actorHint: 'Name or user id',
  action: 'Event',
  entityType: 'Type of object',
  entityId: 'Object id',
  service: 'Service',
  serviceHint: 'For example system:retention',
  clear: 'Clear filters',
  caption: 'The audit log, newest first',
  time: 'Time',
  entity: 'Object',
  reason: 'Reason',
  empty: 'No events match the filters.',
  more: 'Show more',
  detail: 'Event',
  roles: 'Roles',
  classification: 'Classification',
  requestId: 'Request id',
  snapshot: 'Before and after',
  noSnapshot: 'The event has no stored before and after.',
  any: 'Any',
  onlyThis: 'Only this object',
  onlyThisLabel: (name: string) => `Only this object: ${name}`,
  moreFilters: 'More filters',
  /** The filter row's count (admin design §5.12 *Filters*). */
  shown: (n: number, more: boolean) => `${n} ${n === 1 ? 'event' : 'events'}${more ? ' shown, more below' : ''}`,
  /** The origin filter (admin design §18.14): every entry, those made on the pages (no origin), or the admin assistant's. */
  origin: 'Origin',
  originAll: 'All',
  originOptions: { pages: 'The pages', 'admin-assistant': 'The assistant' } as Record<string, string>,
  /** Beside the actor, and in the detail, for an entry with an origin; an unknown origin shows its code. */
  originMarks: { 'admin-assistant': 'via the assistant' } as Record<string, string>,
} as const

/**
 * The audit log's events in plain words (admin design §9.1, §9.2), by `entityType.action` as the code writes them; an event
 * missing here shows its code.
 */
export const AUDIT_EVENTS = {
  'assistant.create': 'Assistant created',
  'assistant.update': 'Assistant changed',
  'assistant.draft': 'Assistant draft saved',
  'assistant.draft-discard': 'Assistant draft discarded',
  'assistant.publish': 'Assistant published',
  'assistant.audiences': 'Assistant’s apps changed',
  'assistant.restore': 'Earlier assistant version restored',
  'assistant.retention': 'Assistant’s chat history changed',
  'assistant.archive': 'Assistant archived',
  'assistant.keep': 'Unused assistant kept',
  'assistanttemplate.create': 'Assistant template created',
  'assistanttemplate.update': 'Assistant template changed',
  'assistanttemplate.delete': 'Assistant template deleted',
  'assistanttest.create': 'Assistant test question added',
  'assistanttest.update': 'Assistant test question changed',
  'assistanttest.delete': 'Assistant test question deleted',
  'assistanttest.run': 'Assistant test questions run',
  'assistant.unarchive': 'Assistant taken out of the archive',
  'client.create': 'App created',
  'client.update': 'App changed',
  'client.assistants': 'App’s assistants changed',
  'key.create': 'Key created',
  'key.update': 'Key changed',
  'key.rotate': 'Key rotated',
  'key.reveal': 'Key shown',
  'key.copy': 'Key copied',
  'key.revoke': 'Key revoked',
  'collection.create': 'Knowledge base created',
  'collection.update': 'Knowledge base changed',
  'collection.delete': 'Knowledge base deleted',
  'collection.publish': 'Knowledge base published',
  'collection.share': 'Knowledge base sharing changed',
  'collection.retrieval-settings': 'Search settings changed',
  'collection.preflight': 'Source checked before adding',
  'collection.evaluation-run': 'Evaluation started',
  'collection.evaluation-generate': 'Test question generation started',
  'evaluationquestion.evaluation-question.create': 'Test question added',
  'evaluationquestion.evaluation-question.update': 'Test question changed',
  'evaluationquestion.evaluation-question.retire': 'Test question retired',
  'source.create': 'Source added',
  'source.update': 'Source changed',
  'source.delete': 'Source deleted',
  'source.pause': 'Source paused',
  'source.resume': 'Source resumed',
  'source.sync': 'Fetch started',
  'source.retry-failed': 'Failed pages fetched again',
  'source.release-hold': 'Held documents released',
  'source.upload-commit': 'Files uploaded',
  'source.upload-restore': 'Uploaded files restored',
  'document.reprocess': 'Document processed again',
  'document.pii.view': 'Personal data in a document viewed',
  'document.pii-clear': 'Personal-data flag cleared',
  'run.cancel': 'Run cancelled',
  'run.continue': 'Run continued',
  'run.confirm-deletion': 'Deletions confirmed',
  'run.reject-deletion': 'Deletions rejected',
  'pipeline.plan': 'Processing change prepared',
  'pipeline.preview': 'Processing change previewed',
  'pipeline.publish': 'Processing change published',
  'pipeline.rollback': 'Processing rolled back',
  'parserule.create': 'Parse rule created',
  'parserule.update': 'Parse rule changed',
  'parserule.disable': 'Parse rule turned off',
  'siteprofile.site-profile.create': 'Site profile created',
  'siteprofile.site-profile.edit': 'Site profile changed',
  'siteprofile.site-profile.rollback': 'Site profile rolled back',
  'feedback.review_state': 'Feedback review changed',
  'settings.update': 'Settings changed',
  'dataprotection.update': 'Data protection changed',
  'gateway-model.update': 'Model limits changed',
  'gateway-models.sync': 'Models synced from the gateway',
  'embedding-profile.create': 'Embedding profile created',
  'embedding-profile.update': 'Embedding profile changed',
  'embedding-profile.record-canary': 'Embedding canary recorded',
  'embedding-profile.check-canary': 'Embedding canary checked',
  'embeddingprofile.hnsw-reindex': 'Search index rebuilt',
  'organisation.sync': 'Organisation synced',
  'conversation.conversation.delete': 'Conversation deleted',
  'content.retention': 'Old content removed',
} as Record<string, string>

/** The audit log's types of object (admin design §9.2), by the `entityType` the code writes. */
export const AUDIT_OBJECT_TYPES = {
  assistant: 'Assistant',
  assistanttemplate: 'Assistant template',
  assistanttest: 'Assistant test question',
  client: 'App',
  key: 'Key',
  collection: 'Knowledge base',
  evaluationquestion: 'Test question',
  source: 'Source',
  document: 'Document',
  run: 'Run',
  pipeline: 'Processing',
  parserule: 'Parse rule',
  siteprofile: 'Site profile',
  feedback: 'Feedback',
  settings: 'Settings',
  dataprotection: 'Data protection',
  'gateway-model': 'Model',
  'gateway-models': 'Model catalogue',
  'embedding-profile': 'Embedding profile',
  embeddingprofile: 'Search index',
  organisation: 'Organisation',
  conversation: 'Conversation',
  content: 'Content retention',
} as Record<string, string>

/** Feedback (admin design §8.1, chat design §14.4): ratings without content. */
export const FEEDBACK = {
  lead: 'Thumbs up and down from the people using your assistants.',
  noContent: 'Questions, answers and comments are not stored, so only the rating, the reason and the cited documents show here.',
  filters: 'Filter feedback',
  assistant: 'Assistant',
  allAssistants: 'All assistants',
  rating: 'Rating',
  allRatings: 'All ratings',
  up: 'Thumbs up',
  down: 'Thumbs down',
  outcome: 'Answer',
  allOutcomes: 'All answers',
  outcomes: {
    answered: 'Answered',
    'not-found': 'Found nothing',
    unavailable: 'Unavailable',
    refused: 'Refused',
    error: 'Error',
    cancelled: 'Cancelled',
  } as Record<string, string>,
  coverage: { ok: 'Covered', low: 'Low coverage', unknown: 'Coverage unknown', skipped: 'No search' } as Record<string, string>,
  /** §8.1's has-comment filter: whether a comment is stored, never what it says. */
  comment: 'Comment',
  anyComment: 'With or without',
  withComment: 'Has a comment',
  withoutComment: 'No comment',
  state: 'State',
  allStates: 'All states',
  states: { open: 'Open', reviewed: 'Handled', dismissed: 'Dismissed' } as Record<string, string>,
  /** The filter row's count (admin design §5.12 *Filters*). */
  shown: (n: number, more: boolean) => `${n} ${n === 1 ? 'rating' : 'ratings'}${more ? ' shown, more below' : ''}`,
  /** Open WebUI's fixed reason keys and the API's own reasons (chat design §3.5, §14.1); anything else is `other`. */
  reasons: {
    accurate_information: 'Accurate information',
    followed_instructions_perfectly: 'Followed instructions',
    showcased_creativity: 'Creative',
    positive_attitude: 'Positive attitude',
    attention_to_detail: 'Attention to detail',
    thorough_explanation: 'Thorough explanation',
    dont_like_the_style: "Didn't like the style",
    too_verbose: 'Too long',
    not_helpful: 'Not helpful',
    not_factually_correct: 'Not factually correct',
    didnt_fully_follow_instructions: "Didn't follow instructions",
    refused_when_it_shouldnt_have: "Refused when it shouldn't have",
    being_lazy: 'Lazy answer',
    incorrect: 'Incorrect',
    incomplete: 'Incomplete',
    wrong_sources: 'Wrong sources',
    not_relevant: 'Not relevant',
    other: 'Other',
  } as Record<string, string>,
  time: 'Time',
  cited: 'Cited documents',
  /** The cited-document filter (§8.1), set from Feedback on documents (§8.8). */
  citedFilter: (title: string | null) => (title === null ? 'Only ratings of answers that cited the selected document' : `Only ratings of answers that cited ${title}`),
  clearCited: 'Show all documents',
  untitled: 'Untitled document',
  version: (n: number) => `version ${n}`,
  caption: 'Feedback, newest first',
  empty: 'No feedback yet. It arrives when users give a thumbs up or down in Open WebUI.',
  /** Without Open WebUI, ratings arrive only through kalla-api's feedback endpoint (chat design §3.5). */
  emptyApi: 'No feedback yet. It arrives when an app sends a thumbs up or down.',
  /** The technical part, behind Details (admin design §5.7). */
  emptyApiDetails: 'Details',
  emptyApiEndpoint: 'Apps send ratings to kalla-api’s feedback endpoint, POST /v1/feedback, with the id of the answer.',
  mark: 'Mark as handled',
  reopen: 'Open again',
  more: 'Show more',
  answers: 'Answers',
  /** The Answers tile's sub-line, e.g. "12 not found (6 %)"; no share without answers. */
  notFound: (count: string, share: string | null) => (share === null ? `${count} not found` : `${count} not found (${share})`),
  ratings: 'Ratings',
  thumbs: (up: number, down: number) => `${up} up, ${down} down`,
  imports: 'Import from Open WebUI',
  noImports: 'No import has run yet.',
  importOutcome: (outcome: string | null) => (outcome === null ? 'Not run' : outcome === 'ok' ? 'OK' : 'Failed'),
  importLine: (when: string, unmapped: number) => `Last run ${when} · ${unmapped} could not be matched`,
  importAlert: (runs: number) => `The last ${runs} imports failed, so no ratings arrive. Check the Open WebUI address and admin key.`,
} as const

/** Explain access (Check access) on the assistant's Access tab (admin design §4.5, identity design §4.9). */
export const EXPLAIN = {
  title: 'Check access',
  lead: 'Why a person or an application can or cannot use this assistant through a client. Nothing is opened or logged as access.',
  client: 'Client',
  chooseClient: 'Choose a client',
  kind: 'Who',
  kinds: { 'owui-user': 'Open WebUI user', 'entra-user': 'Organisation account (Entra)', key: 'Application with a key' } as Record<string, string>,
  id: 'Id',
  idLabels: { 'owui-user': 'Open WebUI user id', 'entra-user': 'Object id (oid)', key: 'Key id' } as Record<string, string>,
  idRequired: 'Enter the id.',
  departments: 'Department ids',
  groups: 'Groups',
  listHint: 'One per line, or separated by commas. Leave empty for none.',
  run: 'Check access',
  allowed: 'Allowed',
  refused: 'Refused',
  allowedText: (level: string | null, residency: string | null) =>
    `Allowed${level ? `, at the ${level} level` : ''}${residency ? `, with models running at most ${residency}` : ''}.`,
  step: (step: string, reason: string, status: number) => `Step ${step} of the access check · ${reason} · HTTP ${status}`,
  unknownReason: 'Refused for a reason this page does not know yet.',
  reasons: {
    config_unconfirmed: 'The configuration is not confirmed yet. Try again in a minute.',
    client_unknown: 'The client is not registered.',
    client_disabled: 'The client is turned off.',
    client_not_allowed: 'The client may not use this assistant.',
    credential_not_allowed: 'The client may not sign in this way.',
    subject_not_allowed: 'This kind of user may not use the client.',
    permission_missing: 'The token lacks a permission the call needs.',
    not_found: 'The assistant is not published or not offered here.',
    key_scope: 'The key is limited to other assistants or knowledge bases.',
    ceiling_exceeded: "The assistant's information class is above what the client may receive.",
    anonymous_not_allowed: 'Anonymous use is not allowed for this assistant.',
    client_stores_history: 'The client stores conversations, which the information class does not allow.',
    audience_mismatch: "The user is not in the assistant's audience for this client.",
    membership_unavailable: "The user's departments and groups could not be read.",
  } as Record<string, string>,
} as const

/** The save bar and the leave guard (admin design §5.12 rule 7, *Saving*); every form saves with these words. */
export const UNSAVED = {
  region: 'Unsaved changes',
  count: (n: number) => `${n} unsaved ${n === 1 ? 'change' : 'changes'}`,
  save: 'Save changes',
  discard: 'Discard',
  discardTitle: (n: number) => `Discard ${n} unsaved ${n === 1 ? 'change' : 'changes'}?`,
  discardConsequence: 'The form goes back to what is saved.',
  draftConsequence: (n: number) => `Version ${n} stays published until you publish the draft`,
  firstDraftConsequence: 'Saving keeps a draft; publish it to make the assistant available',
  leave: 'You have unsaved changes. Leave without saving them?',
  /** The assistant keeps a tab's changes while another tab shows. */
  switchTabKept: 'You have unsaved changes on this tab. Switch anyway? They stay here until you save or discard them.',
  publishFirst: 'Save or discard the draft\'s changes before you publish.',
} as const

/** The assistant's *Usage* tab (admin design §5.5.4): the last use and a period's questions, not found and ratings. */
export const USAGE = {
  title: 'Use',
  lastUsed: (date: string) => `Last used ${date}.`,
  neverUsed: 'Not used yet.',
  questions: 'Questions',
  notFound: 'Not found',
  ratings: 'Ratings',
  thumbs: (up: string, down: string) => `${up} up · ${down} down`,
} as const

/** The filter rows of Feedback, Costs, the Audit log, the Map and the lists' search (admin design §5.12 *Filters*). */
export const FILTERS = {
  period: 'Period',
  periods: { '7d': 'Last 7 days', '30d': 'Last 30 days', month: 'This month', custom: 'Custom…' } as Record<string, string>,
  from: 'From',
  to: 'To',
  remove: (filter: string) => `Remove the ${filter.toLowerCase()} filter`,
  clear: 'Clear filters',
} as const

/** The ⋯ menu of a header or a row (admin design §5.12 rule 1); its name says whose actions they are. */
export const MENU = {
  more: (name: string) => `More actions for ${name}`,
  /** Every page header's ⋯ menu (admin design §19.4): the route's handbook page. */
  help: 'Help',
  editNameAndContact: 'Edit name and contact',
  delete: 'Delete…',
} as const

/** Help, the handbook in the admin UI (admin design §19.4). */
export const HELP = {
  /** The table of contents of a page: its sections. */
  onThisPage: 'On this page',
  /** Below 1,024 px the table of contents is folded behind these. */
  showSections: (count: number) => `Show ${count} sections`,
  hideSections: 'Hide',
  groups: {
    pages: 'Pages of the admin',
    tasks: 'Tasks',
    concepts: 'Concepts',
    troubleshooting: 'Troubleshooting',
    reference: 'Reference',
    operations: 'Running the platform',
  },
  version: (version: string) => `Handbook version ${version}`,
  allPages: 'All help pages',
  /** The search box (shown while the handbook's search is available). */
  searchLabel: 'Search the handbook',
  search: 'Search',
  searching: 'Searching the handbook',
  results: 'Search results',
  found: (count: number) => `${count} ${count === 1 ? 'section' : 'sections'} found`,
  /** The Ctrl K search's group for Help and the handbook's pages. */
  paletteGroup: 'Help',
  paletteKeywords: ['handbook', 'documentation', 'manual', 'guide'],
  loadingPage: 'Loading the page',
} as const

/** The edit drawers of a knowledge base and an assistant: their own fields, the level included (#446). */
export const EDIT_DRAWER = {
  edit: 'Edit',
  collectionTitle: 'Edit knowledge base',
  assistantTitle: 'Edit assistant',
  save: 'Save',
  saved: 'Saved.',
  levelHint: 'Changing the information class is checked against the sources, the knowledge bases and the assistants it affects. If something stops it, it is listed here.',
  refused: 'Not saved:',
} as const

/** Change department on a knowledge base and an assistant (#811, admin design §3.2; platform admins only). */
export const MOVE_DEPARTMENT = {
  action: 'Change department',
  collectionTitle: 'Move the knowledge base to another department',
  assistantTitle: 'Move the assistant to another department',
  intro:
    'For an object created under the wrong department. Its history stays: costs and the audit log keep the department they were recorded under.',
  department: 'New department',
  choose: 'Choose a department',
  ownerTeam: 'Owner team',
  noTeam: 'No owner team (the department has no teams)',
  chooseTeam: 'Choose an owner team',
  keyHint: 'A key of the new department, or none. A published assistant needs one.',
  check: 'Check what the move does',
  shares: 'To keep every link working, the move shares:',
  share: (collection: string, department: string) => `${collection} with ${department}`,
  noShares: 'No sharing changes: every link keeps working as it is.',
  brokenLinks: 'These links do not work today, and the move does not change that:',
  brokenLink: (assistant: string, department: string, collection: string) => `${assistant} (${department}) → ${collection}`,
  scopedKeys: 'These keys of other departments are limited to it. They keep working, but their department’s admins should check the key’s limits:',
  scopedKey: (key: string, department: string) => `${key} (${department})`,
  blocked: 'These sources use a pipeline of the old department. Give them a platform pipeline or one of the new department first:',
  move: 'Move',
  moved: (department: string) => `Moved to ${department}.`,
  refused: 'Not moved:',
} as const

/** The gateway key picker on an assistant's and a knowledge base's edit drawer (admin design §5.5.2, §5.5.4; B-36, V39). */
export const GATEWAY_KEY = {
  label: 'AI gateway key',
  /** The badge of an object whose key cannot be used now (admin design §5.5.2, §5.5.4). */
  unavailable: 'Unavailable',
  /** The key's budget status (admin design §5.5.4; B-46). */
  budgets: 'Budgets in the AI gateway',
  budgetScopes: { key: 'Key budget', team: 'Team budget', department: 'Department budget' } as Record<string, string>,
  spentOf: (spent: string, limit: string, percent: string) => `${spent} of ${limit} (${percent})`,
  until: (date: string) => `until ${date}`,
  usedUp: 'Used up',
  assistantHint: 'The key in the AI gateway that this assistant’s calls run as, so their cost lands on the key’s team. Its settings are kept in the gateway.',
  collectionHint: 'The key in the AI gateway that indexing and evaluation run as, so their cost lands on the key’s team. Its settings are kept in the gateway.',
  none: 'No key (charged to the platform’s owner team)',
  noneWarning: 'Without a key, the calls are charged to the platform’s owner team.',
  noKeys: 'The department has no AI gateway keys for this platform yet. Ask a gateway administrator to assign one.',
  loadFailed: 'The keys could not be loaded.',
  notSelectable: (reason: string) => `cannot be chosen: ${reason}`,
  gone: 'The saved key is no longer in the AI gateway. Choose another one.',
  systemPrompt: 'This key adds its team’s system prompt to every call, which changes the assistant’s prompts.',
  settings: 'Key settings (read-only)',
  openInGateway: 'Open the keys in the AI gateway',
  team: 'Team',
  status: 'Status',
  expires: 'Expires',
  never: 'Never',
  models: 'Models',
  residencies: 'Residencies',
  all: 'All',
  pii: 'Personal data policy',
  contentGuard: 'Content guard',
  rateLimits: 'Rate limits',
  rate: (rpm: string, tpm: string, concurrent: string) => `${rpm} requests/min · ${tpm} tokens/min · ${concurrent} at a time`,
  unlimited: 'no limit',
  outputCap: 'Longest answer',
  tokens: (n: string) => `${n} tokens`,
} as const

/** The model pickers' availability flag (#447): models the platform's key may use at the ceiling. */
export const MODEL_AVAILABILITY = {
  notAvailable: 'Not available to this platform’s key',
  unknown: 'Availability unknown: the AI gateway could not be asked, so every model can be chosen. Publishing checks it.',
  /** The platform settings' pickers (#466): V32 checks the model when the section is saved, not at a publish. */
  unknownOnSave: 'Availability unknown: the AI gateway could not be asked, so every model can be chosen. Saving checks it.',
  notListed: 'Not among the gateway’s models of this kind',
} as const

/** Embedding profiles on Platform → Gateway models (admin design §4.5, §5.8; Decisions "Editable embedding profiles before use"). */
export const EMBEDDING_PROFILES = {
  title: 'Embedding profiles',
  lead: 'The embedding model that indexes the content and embeds the questions. A profile can be changed until content is indexed with it; after that only its residency ceiling. Every save first tests the new values against the AI gateway.',
  name: 'Profile',
  model: 'Model',
  dimensions: 'Dimensions',
  ceiling: 'Residency ceiling',
  use: 'Use',
  inUse: 'In use by content',
  unused: 'Not used yet',
  isDefault: 'Default',
  edit: 'Edit',
  editTitle: (name: string) => `Embedding profile ${name}`,
  inUseNote: 'Content is indexed with this profile, so only the residency ceiling can change. A new model or size needs a profile migration.',
  test: 'Test',
  testing: 'Testing…',
  testLead: 'Test runs one embedding with the values in the form. Nothing is saved.',
  saved: 'Embedding profile saved',
  none: 'There is no embedding profile yet. Create one from the AI gateway’s embedding model: knowledge bases can be created only after that.',
  create: 'Create profile',
  createTitle: 'New embedding profile',
  createLead:
    'Pick one of the AI gateway’s embedding models. Empty fields come from the model. Creating runs one test embedding, which measures the size of the vectors and is kept as the profile’s canary. The first profile is the default for new knowledge bases.',
  created: 'Embedding profile created',
  /** The create form's hints, where a field left empty means something else than in the edit form. */
  createHints: {
    name: 'Empty: the model’s name.',
    dimensions: 'Only with Send dimensions: the size the model is asked for. Otherwise the test embedding measures it.',
    maxInputTokens: 'Empty: the model’s context window, as the AI gateway lists it.',
    maxResidency: 'Empty: the highest residency the model runs at, at most EU.',
  } as Record<string, string>,
} as const

/** The Settings page's Prompt texts panel (admin design §4.5; chat design §7.3; Decisions "Chat prompt texts configurable"). */
/** The Personal data section's flag rules (processing design §9.4) as a table, on the Settings page (admin design §5.10). */
export const PII_RULES = {
  ownDomains: 'Our own e-mail domains',
  ownDomainsHint: 'One per line, such as umea.se. An address outside them counts as an external e-mail address.',
  nerMinScore: 'Lowest certainty for a name',
  nerMinScoreHint: 'How sure the language model must be that a word is a person’s name, 0–1. Default: 0.8.',
  rules: 'When a document is flagged',
  rulesHint: 'A flagged document waits for a person before it is searchable in a public knowledge base. It is flagged when any rule below fires.',
  type: 'Personal data',
  flag: 'Flag the document',
  min: 'From',
  types: {
    personnummer: 'Personal identity number',
    samordningsnummer: 'Coordination number',
    email: 'E-mail address in our domains',
    emailExternal: 'E-mail address outside our domains',
    phone: 'Phone number',
    name: 'Name',
  } as Record<string, string>,
  modes: { always: 'Always', threshold: 'From a number', never: 'Never' } as Record<string, string>,
  minHint: (type: string) => `How many of ${type.toLowerCase()} before the document is flagged.`,
  listLike: 'Lists of people',
  listLikeHint: 'Flags member lists, attendance lists and case lists: many names together with phone numbers or e-mail addresses.',
  listLikeOn: 'Flag lists of people',
  minNames: 'Names, at least',
  minContacts: 'Phone numbers or e-mail addresses, at least',
  wholeNumber: 'Enter a whole number of at least 1.',
  scoreRange: 'Enter a number from 0 to 1.',
} as const

/** The Settings page (admin design §5.10): every platform setting, a section at a time, grouped by what it affects. */
export const SETTINGS_PAGE = {
  /** The Evaluation section's nightly answer run (admin design §5.10): a switch over the one setting, and its count while on. */
  answerRun: {
    switch: 'Run the nightly answer evaluation',
    count: 'Questions per assistant and night',
    countHint: 'From 1 to 100.',
  },
  title: 'Settings',
  lead: 'How the platform answers, fetches and keeps content. Each section is saved on its own.',
  sections: 'Sections',
  section: 'Section',
  saved: (section: string) => `${section} saved`,
  groups: {
    answers: 'Answers',
    content: 'Content',
    protection: 'Data protection',
    platform: 'Platform',
  },
  /** One line under each section's title. */
  descriptions: {
    chat: 'The model that condenses follow-up questions, the longest answer any assistant may give, and the other chat settings.',
    'prompt-texts': 'The texts sent to the AI model around each assistant’s own instructions.',
    retrieval: 'How knowledge bases are searched and the results ranked, unless an assistant or knowledge base says otherwise.',
    crawl: 'How hard each website may be fetched, and the other fetching settings.',
    'site-profiles': 'How a website’s pages are read: content, noise and identity.',
    'assistant-templates': 'The starting points offered when an assistant is created. An assistant keeps its copy when a template changes.',
    worker: 'How much processing runs at once, schedules and the preview budget.',
    pii: 'What counts as personal data in documents, and how sure the detection must be.',
    'data-protection': 'Chat history, retention and encryption for each information class.',
    retention: 'How long runs, reports and other records are kept.',
    'deletion-guard': 'When a crawl that would remove many documents waits for a person to decide.',
    evaluation: 'The models and limits of test questions and their grading.',
    network: 'The reverse proxies in front of the admin whose forwarded client address is trusted.',
    identity: 'Which sign-in groups give which role. A change applies at each user’s next sign-in.',
    'admin-assistant': 'The chat assistant in the top bar that answers questions about the platform as the signed-in user. It reads what that person may read and changes nothing, unless changes are switched on below: then it can propose them, and each runs only when the person confirms it.',
  } as Record<string, string>,
} as const

export const PROMPT_TEXTS = {
  title: 'Prompt texts',
  lead: 'The texts the platform sends to the AI model around each assistant’s own instructions. Locked lines keep citations, links and the defences against instructions in the sources working, so they cannot be changed.',
  note: 'Saving changes the answers of every assistant at once, from the next question.',
  locked: 'Locked',
  reset: 'Reset to default',
  edited: 'Changed',
  saved: 'Prompt texts saved',
  placeholders: {
    '{assistant}': '{assistant} is replaced by the assistant’s name.',
    '{N}': '{N} is replaced by the number of suggestions asked for.',
  } as Record<string, string>,
  maxLength: (n: string) => `At most ${n} characters.`,
  sections: {
    frame: 'Frame with sources',
    general: 'Without sources (general knowledge: fallback and open)',
    conversational: 'Conversational messages',
    sources: 'Sources block',
    condense: 'Rewriting a follow-up question',
    condenseLong: 'Rewriting a long question',
    followUps: 'Follow-up suggestions',
    escalation: 'Hand-off summary for second-line support',
    caveats: 'Notices above an answer',
  } as Record<string, string>,
  members: {
    identity: 'First line',
    'rules.off': 'Rules, general knowledge off',
    'rules.supplement': 'Rules, supplement and fallback',
    'rules.open': 'Rules, open',
    'rules.fallbackGeneral': 'Rules without sources, fallback',
    'rules.openGeneral': 'Rules without sources, open',
    conversational: 'Conversational line',
    degraded: 'Line when the search is simplified',
    sourcesLabel: 'Label of the sources',
    condense: 'Instructions',
    condenseLong: 'Instructions',
    followUps: 'Instructions',
    escalation: 'Instructions',
    'caveats.degraded.sv': 'Simplified search, Swedish',
    'caveats.degraded.en': 'Simplified search, English',
    'caveats.general.sv': 'General knowledge answer, Swedish',
    'caveats.general.en': 'General knowledge answer, English',
  } as Record<string, string>,
} as const


/** Cost (admin design §8.6): the cards on the assistant and knowledge base pages and the Costs page. */
export const COSTS = {
  card: 'Cost',
  period: 'Period',
  periods: { '30': 'Last 30 days', '90': 'Last 90 days', '365': 'Last 12 months' } as Record<string, string>,
  granularity: 'Per',
  granularities: { day: 'Day', month: 'Month' } as Record<string, string>,
  csvMonthOnly: 'Ranges over 400 days download by month.',
  total: 'Total',
  gateway: 'From the AI gateway',
  estimated: 'Estimated',
  calls: 'Calls',
  tokens: 'Tokens',
  byStep: 'By step',
  byClient: 'By client',
  step: 'Step',
  client: 'Client',
  cost: 'Cost',
  /** The model call steps (`x-fors-step`, chat design §8.3, engine design §10.6); P2 agent steps fall back to their code. */
  steps: {
    'chat-answer': 'Answer',
    condense: 'Condense',
    'condense-long': 'Long-question condense',
    'follow-ups': 'Follow-up suggestions',
    rerank: 'Rerank',
    'query-embed': 'Query embedding',
    embed: 'Indexing',
    'eval-generate': 'Test question generation',
    'eval-judge': 'Answer judging',
    'eval-dedup': 'Test question de-duplication',
    'assistant-test': 'Assistant test',
    'assistant-test-judge': 'Assistant test judging',
    'eval-answer-chat': 'Nightly answer evaluation',
    'eval-answer': 'Nightly answer judging',
  } as Record<string, string>,
  /** The test panel's client row (admin design §4.9). */
  testPanel: 'Test panel',
  /** Decisions "Cost per outcome" (admin design §8.6): the turns and their cost by outcome, real use and the test panel apart. */
  byOutcome: 'By outcome',
  byOutcomeTestPanel: 'By outcome in the test panel',
  outcome: 'Outcome',
  turns: 'Turns',
  costPerTurn: 'Cost per turn',
  /** `Messages.Outcome`'s values, in the order the card lists them. */
  outcomes: {
    answered: 'Answered',
    'answered-general': 'Answered from general knowledge',
    'not-found': 'Not found',
    unavailable: 'Unavailable',
    refused: 'Refused',
    error: 'Error',
    cancelled: 'Cancelled',
  } as Record<string, string>,
  /** B-46: the gateway's figures beside Källa's (admin design §8.6). */
  gatewayCounted: 'Gateway',
  gatewayReport: 'See the key’s usage in the AI gateway',
  indexing: 'Indexing',
  evaluation: 'Evaluation',
  openCosts: 'Open the Costs page',
  department: 'Department',
  allDepartments: 'All departments',
  kind: 'Kind',
  kinds: { '': 'Assistants and knowledge bases', assistant: 'Assistants', collection: 'Knowledge bases' } as Record<string, string>,
  object: 'Assistant or knowledge base',
  kindAssistant: 'Assistant',
  kindCollection: 'Knowledge base',
  deleted: (id: string) => `${id} (deleted)`,
  departmentTotal: (department: string) => `Total for ${department}`,
  /** The group of the platform-owned handbook's costs (no department; admin design §19.1), as *Knowledge bases* names its owner. */
  platform: 'Platform',
  grandTotal: 'Total',
  showSteps: 'Show steps',
  hideSteps: 'Hide steps',
  downloadCsv: 'Download CSV',
  caption: 'Cost per assistant and knowledge base, highest first',
  stepsCaption: (name: string) => `Cost of ${name} by step`,
  filters: 'Cost filters',
  /** Export in the header (admin design §5.12 Filters): the CSV with the page's filters. */
  export: 'Export',
  byDay: 'By day',
  byMonth: 'By month',
  exportBy: (by: string) => `Export the costs as CSV, ${by.toLowerCase()}`,
  shown: (n: number) => `${n} ${n === 1 ? 'assistant or knowledge base' : 'assistants and knowledge bases'}`,
} as const

/** Content gaps (admin design §8.7; Decisions "Content-gap report"): the card on the assistant's Quality tab. */
export const CONTENT_GAPS = {
  card: 'Content gaps',
  caption: 'The documents the unanswered questions came nearest to, most first',
  document: 'Nearest document',
  knowledgeBase: 'Knowledge base',
  notFound: 'Not found',
  /** Short, so the two count columns share the width: the card's sentence says it in full. */
  answeredGeneral: 'General knowledge',
  /** The row of the turns whose search found nothing. */
  noHit: 'No hit',
  deleted: '(deleted)',
  /** A knowledge base of another department that the assistant's department may no longer link: no name, no title. */
  notShared: 'A knowledge base that is no longer shared with this department',
  showAll: (count: number) => `Show all ${count}`,
  showFewer: 'Show fewer',
} as const

/** The Feedback on documents card on the knowledge base's Overview (admin design §8.8, B-66). */
export const DOCUMENT_FEEDBACK = {
  card: 'Feedback on documents',
  caption: 'The documents cited in rated answers, most downvotes first',
  document: 'Document',
  thumbsDown: 'Downvotes',
  thumbsUp: 'Upvotes',
  deleted: '(deleted)',
  /** Under each title: the Feedback page filtered by the document (§8.1). */
  showRatings: 'Show the ratings',
  showAll: (count: number) => `Show all ${count}`,
  showFewer: 'Show fewer',
} as const

/** Continue on a crawl run (#804): goes on from the pages the run left open or failed, instead of starting again. */
export const CONTINUE_RUN = {
  action: 'Continue',
  hint: 'Fetch the pages this run left or failed, and follow their links, without starting again from the start addresses.',
  started: 'The run is being continued.',
  alreadyRunning: 'A run of this source is already running or queued.',
  continuedFrom: 'Continued from',
  earlierRun: 'the earlier run',
  carried: (open: string, failed: string) => `Took over ${open} pages left open and ${failed} failed pages.`,
  dropped: (n: string) => `${n} pages were left out because they are no longer within the scope or the depth limit.`,
  limit: (admitted: string) => `Only ${admitted} of them were fetched before the page limit.`,
} as const

/** Delete a knowledge base or a source (admin design §5.5 *Delete in the UI*; Decisions "Deleting knowledge bases, sources and assistants"). */
export const DELETE = {
  action: 'Delete',
  typeName: (name: string) => `Type “${name}” to confirm`,
  knowledgeBaseTitle: 'Delete the knowledge base?',
  knowledgeBaseConsequence: (documents: string) =>
    `Its ${documents} documents leave the search at once and are then removed for good. This cannot be undone. Its name is free for a new knowledge base.`,
  inUseTitle: 'The knowledge base is still in use',
  inUseAssistants: (names: string) => `Used by: ${names}. Delete or unlink them first.`,
  inUseSources: (count: string) => `It has ${count} ${count === '1' ? 'source' : 'sources'}. Delete its sources first.`,
  knowledgeBaseDeleted: (name: string) => `The knowledge base ${name} has been deleted.`,
  sourceTitle: 'Delete the source?',
  sourceConsequence: (documents: string) =>
    `Its ${documents} documents leave the search at once and are then removed for good. This cannot be undone.`,
  sourceDeleted: (name: string) => `The source ${name} has been deleted.`,
  close: 'Close',
  assistantTitle: 'Delete the assistant?',
  assistantApps: (names: string) => `It is offered to: ${names}. No app can use it any more.`,
  assistantNoApps: 'It is offered to no app.',
  assistantQuestions: (count: string) => `Questions in the last 7 days: ${count}.`,
  assistantConsequence:
    'This cannot be undone. Its name is free for a new assistant at once, and an app that has chats or settings for that name keeps them for the new one. Its conversations and statistics stay for their own time.',
  assistantDeleted: (name: string) => `The assistant ${name} has been deleted.`,
} as const

/** The Skills list (tools design §3.6; admin design §5.3). */
export const SKILLS = {
  lead: 'A skill is reviewed know-how, and optionally tools, that assistants use. Every assistant that links it uses its served version.',
  empty: 'No skill yet.',
  list: 'Skills',
  create: 'Create skill',
  name: 'Name',
  nameRequired: 'Enter a name.',
  slug: 'Skill name for models',
  slugHint: 'Lowercase letters, digits and single hyphens. Made from the name when empty; it cannot change later.',
  department: 'Department',
  platformSkill: 'The platform (every department may use it)',
  chooseDepartment: 'Choose a department',
  level: 'Information class',
  levelRequired: 'Choose an information class.',
  description: 'Description',
  descriptionHint: 'What the skill does and when to use it. You can change it in the draft.',
  served: 'Served',
  notServed: 'Not served',
  owner: 'Owner',
  platform: 'Platform',
  sharedWithUs: 'Shared with us',
  draftChanged: 'draft has changes',
  created: (name: string) => `The skill ${name} has been created.`,
} as const

/** A skill's page (tools design §3.5–§3.7, §3.10; admin design §5.12): the draft, versions and sharing. */
export const SKILL = {
  tabs: { draft: 'Draft', versions: 'Versions', sharing: 'Sharing' },
  tabsLabel: 'Parts of the skill',
  servedVersion: (label: string) => `Served: version ${label}`,
  notServed: 'Not served',
  draftBadge: 'Draft changed',
  platformBadge: 'Platform skill',
  sharedBadge: 'Shared with us',
  readOnly: 'You see this skill through a share: it is read only, and assistants use its served version.',
  publish: 'Publish draft',
  validate: 'Validate',
  /** The draft form's lead (admin design §5.5.4's wording, for a skill). */
  draftLead: {
    none: 'Saving keeps a draft. Publish it as a version, then serve it to the assistants that link the skill.',
    served: (label: string) => `Version ${label} stays served until you publish and serve another version.`,
    fromLatest: (label: string) => `No draft: the form shows version ${label}. Saving starts a draft from it.`,
  },
  consequence: (label: string | null) =>
    label ? `Version ${label} stays served until you publish and serve another one` : 'Saving keeps a draft; publish and serve it to use it',
  draftSaved: 'The draft has been saved.',
  warnings: 'Fix this before you publish',
  advice: 'Worth a look',
  valid: 'The draft passes every check. You can publish it.',
  invalid: 'Publish would refuse the draft:',
  description: 'Description',
  descriptionHint: 'What the skill does and when to use it. Models read it to decide when to use the skill.',
  descriptionCount: (n: string) => `${n} of 1,024 characters`,
  descriptionLong: 'Above 300 characters: an assistant with many skills pays for the description on every question.',
  instructions: 'Instructions',
  instructionsHint: (tokens: string, chars: string) => `About ${tokens} tokens (estimated) · ${chars} of 20,000 characters`,
  instructionsLong: 'Above 12,000 characters the skill no longer fits the budget for including every skill’s instructions, so the assistant loads skills one at a time.',
  level: 'Information class',
  levelHint: 'At least the class of what the instructions say and of what a linked tool returns.',
  license: 'Licence (optional)',
  files: 'Files',
  filesHint: 'Reference texts a model reads on demand: .md, .txt, .csv or .json under references/ or assets/, at most 20.',
  noFiles: 'No files.',
  addFile: 'Add file',
  filePath: 'Path',
  filePathHint: 'For example references/fees.md.',
  fileContent: 'Content',
  fileSize: (chars: string) => `${chars} characters`,
  newFile: 'New file',
  removeFile: (path: string) => `Remove ${path || 'the new file'}`,
  tools: 'Tools',
  toolsNone: 'No tools. The skill is know-how only: assistants that link it keep answering from their knowledge bases.',
  toolsLinked: (n: number) => `${n} ${n === 1 ? 'tool is' : 'tools are'} linked. Assistants that link the skill answer with the tools.`,
  toolsLater: 'Tools are linked once tool servers are registered on the Tool servers page.',
  questions: 'Test questions',
  questionsHint: 'Publishing needs at least 5, one of them a question the skill should not answer. The test report uses them.',
  questionsCount: (total: number, negative: number) => `${total} ${total === 1 ? 'question' : 'questions'}, ${negative} it should not answer`,
  noQuestions: 'No test questions yet.',
  question: (n: number) => `Question ${n}`,
  prompt: 'Question',
  expected: 'Expected answer (optional)',
  negative: 'The skill should not answer this question',
  addQuestion: 'Add test question',
  removeQuestion: (n: number) => `Remove question ${n}`,
  /** The gate's report arrives with the skill gate (tools design §3.7). */
  report: 'Test report',
  reportLater: 'The test report of a published version arrives with the skill gate. Until then, read the test questions before you serve.',
  publishTitle: 'Publish the draft as a version',
  publishLabel: 'Version',
  publishLabelHint: (latest: string | null) =>
    latest ? `MAJOR.MINOR.PATCH, greater than ${latest}.` : 'MAJOR.MINOR.PATCH, for example 1.0.0.',
  publishConsequence: 'The version cannot be changed afterwards. Assistants keep the served version until you serve the new one.',
  publishLabelInvalid: 'Enter the version as three numbers, for example 1.2.0.',
  published: (label: string) => `Version ${label} has been published. Serve it when you have read the test questions.`,
  versionsLead: 'Every assistant that links the skill uses its served version. Serve a newer version, or roll back to an older one.',
  version: 'Version',
  state: 'State',
  publishedBy: 'Published by',
  publishedAt: 'When',
  actions: 'Actions',
  noVersions: 'No version yet. Publish the draft to make one.',
  versionStates: { published: 'Published', retired: 'Retired' } as Record<string, string>,
  servedState: 'Served',
  serve: 'Serve',
  rollBack: 'Roll back',
  retire: 'Retire',
  versionMenu: (label: string) => `Actions for version ${label}`,
  serveTitle: (label: string) => `Serve version ${label}?`,
  serveConsequence: (label: string) => `Every assistant that links the skill uses version ${label} from its next question. Each is checked first.`,
  rollBackTitle: (label: string) => `Roll back to version ${label}?`,
  rollBackConsequence: (label: string) => `Every assistant that links the skill uses version ${label} again from its next question. Each is checked first.`,
  retireTitle: (label: string) => `Retire version ${label}?`,
  retireConsequence: 'A retired version can never be served again.',
  servedDone: (label: string) => `Version ${label} is served.`,
  retiredDone: (label: string) => `Version ${label} has been retired.`,
  refused: 'The change was refused',
  /** The field a format rule names (`skill_format`), for the refusal's line. */
  fieldNames: {
    slug: 'Skill name for models', name: 'Name', description: 'Description', instructions: 'Instructions', license: 'Licence', files: 'Files',
    toolIds: 'Tools', testQuestions: 'Test questions', manifest: 'kalla.json', classification: 'Information class',
  } as Record<string, string>,
  fileField: (n: number) => `File ${n}`,
  fieldLine: (field: string, message: string) => `${field}: ${message}`,
  assistantProblems: (name: string, problems: string) => `${name}: ${problems}`,
  sharingLead: 'Assistants of the departments you choose may link the skill. Sharing never gives them its tools: each department needs its own grant.',
  sharingNone: 'There is no other department to share with.',
  sharingSaved: 'The share list has been saved.',
  sharedBy: (who: string, when: string) => `Shared by ${who} on ${when}`,
} as const

/** Skills on the assistant's Build tab (admin design §5.5.4; tools design §3.9, §5.1 layer 3). */
export const ASSISTANT_SKILLS = {
  title: 'Skills',
  hint: 'Know-how the assistant follows. A skill whose served version carries tools switches the assistant to answering with tools.',
  none: 'No skill is linked.',
  add: 'Add skill',
  pickerTitle: 'Add a skill',
  pickerEmpty: 'No served skill to add.',
  pickerAdd: (name: string) => `Add ${name}`,
  notServed: 'not served',
  served: (label: string) => `version ${label}`,
  usesTools: 'Uses tools',
  usesToolsHint: 'A linked skill’s served version carries tools, so the assistant answers with tools (the agent loop).',
  tools: (used: number, total: number) => `${used} of ${total} ${total === 1 ? 'tool' : 'tools'}`,
  excluded: (n: number) => `${n} excluded`,
  linkMenu: (name: string) => `Actions for ${name}`,
  remove: 'Remove',
  moveUp: 'Move up',
  moveDown: 'Move down',
  /** Static or progressive (tools design §3.9). */
  modeStatic: 'Every skill’s instructions go into each question (static).',
  modeProgressive: (tokens: string) =>
    `The skills’ instructions (about ${tokens} tokens) exceed the 4,000-token budget, so the model loads a skill when a question needs it (progressive).`,
  directTools: (n: number) => `${n} ${n === 1 ? 'tool is' : 'tools are'} linked directly.`,
  unknownSkill: 'A skill you cannot see',
  modeRag: 'Without tools every skill’s instructions go into each question; together they may be at most 6,000 tokens.',
  tokens: (tokens: string) => `about ${tokens} tokens`,
  shared: 'shared',
  platform: 'platform',
} as const

/**
 * The admin assistant's panel (admin design §18.9): the top-bar button, the panel's header, the page context, the starter
 * prompts, the composer and an answer's activity and caption. Its error sentences are in messages.ts.
 */
export const ADMIN_ASSISTANT = {
  button: 'Assistant',
  /** The shell's second skip link: opens the panel and puts focus in its input. */
  skipLink: 'Open assistant',
  title: 'Assistant',
  /** The panel's accessible name, docked and as a drawer. */
  region: 'Admin assistant',
  paletteDescription: 'Ask about your knowledge bases, assistants, runs and costs.',
  paletteKeywords: ['ask', 'chat', 'question', 'help'],
  scope: 'Scope',
  /**
   * *Acting as Anna Andersson (editor, DoIT).* `roles` and `departments` as they read in the sentence; past three
   * departments, the rest are counted (a platform administrator may have many). With `writes` on, the second sentence
   * is §18.13's.
   */
  scopeText: (name: string, roles: string[], departments: string[], writes = false) => {
    const named = departments.length > 3 ? [...departments.slice(0, 3), `${formatNumber(departments.length - 3)} more`] : departments
    const scope = [...roles, ...named].join(', ')
    const can = writes ? 'Can propose changes; each runs only when you confirm it.' : 'Cannot change anything.'
    return `Acting as ${name}${scope ? ` (${scope})` : ''}. Can read what you can read. ${can}`
  },
  newChat: 'New chat',
  close: 'Close the assistant',
  resize: 'Resize the assistant panel',
  transcript: 'Conversation',
  tightened: 'On-prem only for the rest of this chat (sensitive content)',
  empty: 'Ask about your knowledge bases, assistants, runs and costs.',
  startersLabel: 'Suggested questions',
  starters: {
    attention: 'What needs attention today?',
    reviewInstructions: 'Review these instructions for clarity',
    failsToAnswer: 'What does this assistant fail to answer?',
    failedDocuments: 'Why did the last sync have failed documents?',
    pausedSources: 'Which sources are paused or failing?',
    costs: 'Show our department’s costs this month',
    whoCanUse: 'Who can use this assistant, and why might someone be refused?',
  },
  /** The page-context chip: what the next question is sent with. */
  contextPage: (title: string) => `Context: ${title}`,
  contextObject: (name: string, type: string) => `Context: ${name} (${type})`,
  /** The object's name is not loaded (yet). */
  contextUnnamed: (type: string) => `Context: this ${type}`,
  contextThisPage: 'Context: this page',
  contextTypes: { assistant: 'assistant', collection: 'knowledge base', source: 'source', run: 'run' } as Record<AdminAssistantEntityType, string>,
  removeContext: 'Remove the context',
  input: 'Ask the assistant',
  placeholder: 'Ask a question',
  inputHint: 'Enter sends the question; Shift and Enter start a new line.',
  charactersLeft: (n: string) => `${n} characters left`,
  send: 'Send',
  stop: 'Stop',
  yourQuestion: 'Your question',
  answer: 'Answer',
  /** The activity line before the first status arrives. */
  working: 'Working on it…',
  checked: (n: number) => (n === 1 ? 'Checked 1 item' : `Checked ${formatNumber(n)} items`),
  stopped: 'Stopped before the answer was finished.',
  askAgain: 'Ask again',
  answerReady: 'The answer is ready.',
  /** Where an answer ran (§18.9: *EU* or *On-prem*); an unknown one is shown as written. */
  residency: { Eu: 'EU', OnPrem: 'On-prem' } as Record<string, string>,
  /**
   * The caption's first line, as the test panel's (`ASSISTANT.gateway`) with the tokens in place of the time; the cost
   * goes on a second line in the test panel's words (`ASSISTANT.testCost`).
   */
  caption: (model: string, residency: string, tokens: string) => `${model} · ${residency} · ${tokens} tokens`,
} as const

/**
 * The Settings page's *Admin assistant* section (admin design §18.6, §18.9): the model, the ceiling, the gateway key and the
 * limits per question. The off line and the sentence beside the ceiling are §18.9's, word for word. The ceilings' names are
 * `ADMIN_ASSISTANT.residency`.
 */
export const ADMIN_ASSISTANT_SETTINGS = {
  off: 'The assistant is off until a model and a ceiling are chosen.',
  modelGroup: 'Model and ceiling',
  modelGroupHint: 'Both are needed to switch the assistant on.',
  model: 'Model',
  modelHint: 'Models that can use tools. One the gateway key may not use cannot be chosen.',
  /** A model of the mirror without a residency within the chosen ceiling. */
  notAtCeiling: (ceiling: string) => `Not offered at ${ceiling}`,
  ceiling: 'Ceiling',
  ceilingNote: 'The assistant sends names, crawled text and usage figures to this model. Choose EU only when your data protection assessment covers it.',
  ceilingHelp: {
    Eu: 'Models in data centres in the EU.',
    OnPrem: 'Models on the municipality’s own servers. Needs an on-prem model that can use tools.',
  } as Record<string, string>,
  switchOff: 'Switch off',
  switchOffHint: 'Clears the model and the ceiling. Save to switch the assistant off.',
  /** The *Writes* switch (admin design §18.11), shown while the assistant is on; off by default. */
  writesGroup: 'Changes',
  writes: 'Let the assistant propose changes',
  writesNote: 'The assistant can then propose changes; each one is shown first and runs only when the person confirms it, as that person.',
  /** The *Handbook* switch (admin design §19.1), always shown; on by default. */
  handbookGroup: 'Handbook',
  handbook: 'Search the handbook',
  handbookNote: 'The assistant searches the handbook before it explains how the platform works, and Help has a search box. Off, the Help pages stay.',
  keyGroup: 'AI gateway key',
  keyGroupHint: 'Without a key the calls run as the admin service’s own key. A key of its own gives the assistant a budget and a rate limit in the AI gateway.',
  key: 'Key',
  keyNone: 'None (the admin service’s own key)',
  /** A key in the picker, with the department it is assigned to. */
  keyOption: (name: string, department: string) => `${name} (${department})`,
  noKeys: 'No department has an AI gateway key for this platform yet.',
  limitsGroup: 'Limits per question',
  limitsGroupHint: 'When one is reached, the assistant answers with what it has found so far.',
  maxToolCalls: 'Tool calls',
  maxToolCallsUnit: 'calls',
  maxToolCallsHint: 'Default 8, at most 20.',
  maxSeconds: 'Time until the answer starts',
  maxSecondsUnit: 'seconds',
  maxSecondsHint: 'Default 60, at most 120.',
  maxCostUsd: 'Estimated model cost',
  maxCostUsdUnit: 'USD',
  maxCostUsdHint: 'Default 0.05, at most 0.25.',
  /** A limit outside its range (V30), as the server checks it. */
  wholeNumber: (max: number) => `Enter a whole number from 1 to ${max}.`,
  costRange: 'Enter an amount from 0 to 0.25.',
  /** The save bar's consequence (admin §5.12 rule 7). */
  switchesOn: 'The Assistant button appears in the top bar',
  switchesOff: 'The assistant switches off for everyone',
  writesSwitchOn: 'The assistant can propose changes from the next question',
  writesSwitchOff: 'The assistant stops proposing changes',
  handbookSwitchOn: 'The assistant and Help can search the handbook',
  handbookSwitchOff: 'The assistant and Help stop searching the handbook',
} as const

/**
 * The admin assistant's proposal card (admin design §18.13). The title, the change labels and the warnings are the
 * server's fixed texts; these are the card's own words around them.
 */
export const ADMIN_ASSISTANT_CARD = {
  /** Before the target's link. */
  target: 'Applies to',
  /** The changes table's caption (read by screen readers) and its two column headers. */
  changes: 'Proposed changes',
  /** The caption, shown, of a card whose rows all keep their value. */
  noChanges: 'Nothing here would change. The values as they are now:',
  before: 'Before',
  after: 'After',
  /** A value that is empty before or after the change. */
  empty: 'Not set',
  /** A long text's diff: the sign before each line is shown, the word is read. */
  removed: 'Removed:',
  added: 'Added:',
  unchanged: (n: number) => (n === 1 ? '1 unchanged line' : `${formatNumber(n)} unchanged lines`),
  showAll: (n: number) => `Show all ${formatNumber(n)} lines`,
  showFewer: 'Show fewer lines',
  /** Read before each warning, which is never shown by its colour alone. */
  warning: 'Warning:',
  apply: 'Apply',
  reject: 'Reject',
  /** The quiet line while the card waits, from `expiresAt`. */
  expiresIn: (minutes: number) => (minutes <= 1 ? 'Expires within a minute' : `Expires in ${formatNumber(minutes)} minutes`),
  applying: 'Applying…',
  rejecting: 'Rejecting…',
  applied: 'Applied.',
  rejected: 'Rejected. Nothing was changed.',
  expired: 'Expired. Nothing was changed.',
  replaced: 'Replaced by a newer proposal. Nothing was changed.',
  changed: 'Changed by someone else since this was proposed. Nothing was changed.',
  /** Before the refusal's sentence (messages.ts). */
  notApplied: 'Not applied.',
  previewAgain: 'Preview again',
  /** The polite log's one announcement when a turn ends with a card; `title` is the server's (*Pause this source?*). */
  announced: (title: string) => `The assistant proposes a change: ${title} Review it in the conversation, then apply or reject it.`,
} as const

/**
 * A detail page whose object the assistant changed while the page has unsaved edits (admin design §18.13): the page keeps
 * the edits and says so instead of loading over them.
 */
export const CHANGED_ELSEWHERE = {
  title: 'This was changed elsewhere',
  body: 'A change you applied through the assistant changed this page. Your unsaved changes are kept, but saving them will be refused until you reload.',
  reload: 'Discard my changes and reload',
} as const
