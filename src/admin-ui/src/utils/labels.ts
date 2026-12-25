import type { AdminAssistantEntityType, DepartmentSource, Level, Role, SharingLevel, SourceApprovalState, SourceReaders, SourceType } from '@/api/types'
import { formatDecimal, formatNumber } from './format'

/**
 * Every word of the admin UI except error messages (those are in messages.ts). English now; Swedish comes later as a
 * translation with the same structure (Decisions, "Admin UI in English"). Admin design §5.7: one glossary, plain
 * English, "you", sentence case, verbs on buttons. Components never hold their own UI text.
 */

export type Tone = 'ok' | 'warn' | 'danger' | 'neutral' | 'accent'

/** Copied from the gateway. */
export const TONE_CLASSES: Record<Tone, string> = {
  accent: 'bg-accent-soft text-accent-ink',
  danger: 'bg-danger-soft text-danger',
  neutral: 'bg-sunken text-fg-2',
  ok: 'bg-ok-soft text-ok',
  warn: 'bg-warn-soft text-warn',
}

/** The product's name (Decisions "Product names"). */
export const APP = {
  loading: 'Loading …',
  name: 'Källa',
  titleSuffix: 'Källa',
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
  active: 'Active',
  cancel: 'Cancel',
  clearFilters: 'Clear filters',
  close: 'Close',
  empty: 'Nothing to show yet.',
  inactive: 'Inactive',
  loading: 'Loading',
  next: 'Next',
  no: 'No',
  /** Read after a link that opens a new browser tab (WCAG 3.2.5). */
  opensInNewTab: '(opens in a new tab)',
  previous: 'Previous',
  retry: 'Try again',
  yes: 'Yes',
} as const

export const PAGINATION = {
  page: (page: number, count: number) => `Page ${page} of ${count}`,
  range: (first: string, last: string, total: string) => `${first}–${last} of ${total}`,
} as const

/** Relative times in format.ts (the gateway's words). */
export const RELATIVE = {
  daysAgo: (n: number) => `${n} days ago`,
  hoursAgo: (n: number) => `${n} h ago`,
  justNow: 'Just now',
  minutesAgo: (n: number) => `${n} min ago`,
  /** `Today, 01:17` (admin design §5.7, the knowledge bases' Last fetch). */
  today: (time: string) => `Today, ${time}`,
  yesterday: 'Yesterday',
} as const

export const THEME_LABEL = {
  light: 'Light',
  dark: 'Dark',
  lumen: 'Lumen',
} as const

export const SHELL = {
  /** The user menu's Your access dialog: the same facts as Home's. */
  accessDescription: 'What your sign-in gives you in Källa.',
  /** The user menu from the side menu's user card (B-112, as Fors #129): its name, and what the card adds for a screen reader. */
  accountMenu: 'Your account',
  accountMenuHint: ', account menu',
  /** The breadcrumb above a detail page's title (admin design §5.12). */
  breadcrumb: 'Breadcrumb',
  closeMenu: 'Close the menu',
  development: 'Development',
  mainNav: 'Main menu',
  menu: 'Menu',
  menuDescription: 'All pages and your account.',
  needAttention: ' need attention',
  /** Under the name on the user card, for a user without a Källa role. */
  noRole: 'No role',
  production: 'Production',
  quickAccess: 'Quick access',
  search: 'Search pages and settings',
  searchShortcut: 'Ctrl K',
  session: 'Session',
  sessionLeft: (minutes: number) => (minutes >= 60 ? `${Math.floor(minutes / 60)} h ${minutes % 60} min left` : `${minutes} min left`),
  signOut: 'Sign out',
  skipToMain: 'Skip to main content',
  theme: 'Theme',
} as const

export const PALETTE = {
  escape: 'Esc',
  help: 'Type to filter, choose with the arrow keys and open with Enter.',
  list: 'Pages and settings',
  noMatch: (query: string) => `Nothing matches “${query}”.`,
  title: 'Search pages and settings',
} as const

export const SIGN_IN = {
  button: 'Sign in',
  expired: 'Your session has expired. Sign in again.',
  failed: 'Your sign-in could not be checked. Try again.',
  /** `organisation` is the gateway's organisation name; without one, the texts name no organisation. */
  lead: (organisation: string | null) =>
    `Administration of ${organisation ? `${organisation}’s` : 'the'} knowledge bases and assistants. Sign in with your organisation account.`,
  /** Sign-in is not set up and setup is closed: only the deployer can open it again. */
  notConfigured: 'Sign-in is not set up, and the setup window has ended. Restart kalla-admin to get a new setup code.',
  /** Identity design §1.7: why a sign-in was refused (`/?signin=refused&reason=…`). */
  refused: {
    wrong_tenant: (organisation: string | null) =>
      `Your account does not belong to ${organisation ?? 'this organisation'}. Sign in with your organisation account.`,
    guest_refused: (organisation: string | null) =>
      `Guest accounts cannot sign in here. Sign in with your own ${organisation ? `${organisation} ` : 'organisation '}account.`,
  } as Record<string, (organisation: string | null) => string>,
  refusedFallback: 'The sign-in was refused. Contact the platform team if you need access.',
  setUp: 'Set up sign-in',
  /** Identity design §19: setup mode is open (`/bff/user` `setup.open`). */
  setupOpen: 'Sign-in can be set up now. You need the setup code from the deployment.',
  title: 'Sign in to Källa',
} as const

/** The setup wizard at /setup (admin design §5.11, identity design §19). */
export const SETUP_WIZARD = {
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
  back: 'Back',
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
  lead: 'Connect Källa to your identity provider. Finishing needs a test sign-in by a platform admin.',
  next: 'Next',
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
  reopened: 'Setup was re-opened. The current sign-in keeps working until you finish.',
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
  sessionEnded: 'Your setup session has ended. Enter the setup code again. The values you typed are kept, but not the client secret.',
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
  stepDone: '(done)',
  stepOf: (n: number, total: number) => `Step ${n} of ${total}`,
  steps: { code: 'Setup code', addresses: 'Addresses', signIn: 'Sign-in', openWebUi: 'Open WebUI', summary: 'Summary and finish' },
  stepsLabel: 'Setup steps',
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
  title: 'Set up sign-in',
  windowEnded: 'The setup window has ended. Restart kalla-admin (first run), or set a new KALLA_SETUP_REOPEN value, to get a new setup code.',
  /** The setup window and the setup session, in local time and as minutes left. */
  windowEnds: (time: string, minutes: number) => `The setup window ends at ${time} (in ${minutes} min).`,
} as const

export const SESSION = {
  atLimitBody: 'A session can only last so long. Save your work and then sign in again.',
  expiringBody: 'Stay signed in to keep what you have not saved.',
  expiringTitle: 'Your session expires soon',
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
  assistants: ['assistant', 'draft', 'test', 'publish', 'audience', 'open webui', 'model'],
  audit: ['log', 'changes', 'events', 'who', 'history', 'traceability'],
  collections: ['knowledge base', 'source', 'website', 'files', 'documents', 'personal data'],
  costs: ['cost', 'money', 'usd', 'tokens', 'budget', 'csv', 'charging', 'estimate'],
  feedback: ['feedback', 'thumbs', 'rating', 'reason', 'open webui', 'import'],
  health: ['status', 'version', 'heartbeat', 'silent', 'worker', 'parser', 'clamav', 'database', 'gateway', 'operations'],
  map: ['map', 'responsible', 'contact', 'who uses', 'shared', 'channel', 'department'],
  models: ['gateway models', 'embedding profiles', 'canary', 'context window', 'model limits'],
  organisation: ['department', 'team', 'cost centre', 'sync', 'gateway', 'member groups', 'groups', 'sharing', 'shared', 'municipality'],
  overview: ['start', 'overview', 'access', 'permissions', 'roles', 'department'],
  settings: ['configuration', 'site profiles', 'data protection', 'retention', 'prompts'],
  skills: ['skill', 'know-how', 'instructions', 'serve', 'roll back', 'test questions', 'tools'],
  toolServers: ['mcp', 'tool', 'approval', 'grant', 'drift', 'system owner', 'pre-registration'],
} as const

export const PAGE = {
  overview: { title: 'Home', description: 'Your access and what needs doing' },
  map: { title: 'Map', description: 'Which knowledge bases feed which assistants and channels, and who is responsible' },
  organisation: { title: 'Organisation', description: 'Departments and teams from the AI gateway' },
  collections: { title: 'Knowledge bases', description: 'The content the assistants search' },
  appsAndKeys: { title: 'Apps and keys', description: 'The apps that use the platform, their keys and the assistants they offer' },
  models: { title: 'Models', description: 'The AI gateway’s models, their limits and the embedding profiles' },
  health: { title: 'Health', description: 'Each part of the platform, whether it works and which version it runs' },
  settings: { title: 'Settings', description: 'How the platform answers, fetches and keeps content' },
  assistants: { title: 'Assistants', description: 'The assistants that answer in the apps that use the platform' },
  skills: { title: 'Skills', description: 'Know-how and tools that assistants use, versioned and served' },
  toolServers: { title: 'Tool servers', description: 'MCP servers, their tools, approvals and the departments they are granted to' },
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
  /** The unused-assistant item's actions (§5.5.1, B-68). */
  archive: 'Archive',
  archiveFor: (name: string) => `Archive ${name}`,
  archived: (name: string) => `${name} has been archived.`,
  keep: 'Keep',
  keepFor: (name: string) => `Keep ${name}`,
  kept: (name: string) => `${name} is kept. Home won’t raise it as unused for 90 days.`,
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
    /** The approval of a website that isn't open to everyone; `until` and `withheldFrom` arrive formatted for reading (NeedsAttention). */
    closed_waiting: (d: Record<string, string>, name: string) =>
      d.state === 'changed'
        ? `Waits for a new approval, and is not fetched until then: ${name} in ${d.collectionName ?? ''}`
        : d.state === 'withheld'
          ? `Waits for a platform administrator’s approval. Its pages left the answers on ${d.withheldFrom ?? '?'}: ${name} in ${d.collectionName ?? ''}`
          : `Waits for a platform administrator’s approval, and is not fetched until then. The pages it has leave the answers on ${d.withheldFrom ?? '?'}: ${name} in ${d.collectionName ?? ''}`,
    closed_ending: (d: Record<string, string>, name: string) =>
      `The approval ends on ${d.until ?? '?'}, and the fetching with it: ${name} in ${d.collectionName ?? ''}`,
    closed_ended: (d: Record<string, string>, name: string) =>
      d.state === 'withheld'
        ? `The approval ended on ${d.until ?? '?'}, and the pages left the answers on ${d.withheldFrom ?? '?'}: ${name} in ${d.collectionName ?? ''}`
        : `The approval ended on ${d.until ?? '?'}, so nothing is fetched. The pages leave the answers on ${d.withheldFrom ?? '?'}: ${name} in ${d.collectionName ?? ''}`,
    /** A source whose addresses, or some of them, belong to such a website of another source. */
    host_reserved: (d: Record<string, string>, name: string) =>
      d.hosts
        ? `No longer fetches ${d.hosts}, which belongs to a website that isn’t open to everyone: ${name} in ${d.collectionName ?? ''}`
        : `Skipped ${d.pages === '1' ? '1 address' : `${d.pages ?? '?'} addresses`} of a website that isn’t open to everyone: ${name} in ${d.collectionName ?? ''}`,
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
    /** The tool items (§5.5.1, B-98), for platform admins and the server's system owners. */
    /** A re-learned site profile that did not apply itself (connectors design §5.6), platform admins only. */
    site_profile_proposal: (d: Record<string, string>, name: string) =>
      `A newly learned site profile for ${name} waits for your decision (version ${d.version ?? '?'})`,
    tool_drift: (d: Record<string, string>, name: string) =>
      d.state === 'removed'
        ? `The tool ${d.tool ?? ''} is no longer listed by ${name}, so it is turned off`
        : `The tool ${d.tool ?? ''} of ${name} changed its definition unexpectedly and is turned off until two people approve it again`,
    tool_approvals: (d: Record<string, string>, name: string) =>
      `${d.definitions === '1' ? '1 tool definition waits' : `${d.definitions ?? '?'} tool definitions wait`} for your approval on ${name}: ${d.tools ?? ''}`,
    /** Platform → Health's parts that are unhealthy, or silent and not replaced (K-1), platform admins only. */
    platform_health: (d: Record<string, string>, name: string) =>
      d.parts === '1'
        ? `${name} ${d.state === 'silent' ? 'has sent no heartbeat for 2 minutes' : 'is unhealthy'}`
        : `${d.parts ?? '?'} parts of the platform are unhealthy or silent: ${d.names ?? name}`,
  } as Record<string, (details: Record<string, string>, name: string) => string>,
  open: 'Show',
  review: 'Review',
  title: (count: number) => `Needs attention (${count})`,
  unknown: (name: string) => `${name} needs attention`,
} as const

/** Platform → Health (proposal health-page; K-1): every deployed part, its state and its version. */
export const HEALTH = {
  allHealthy: 'All working',
  checkLine: (name: string, state: string, description: string | null) => `${name}: ${state}${description ? `. ${description}` : ''}`,
  checkedAt: (at: string) => `Checked ${at}`,
  database: (d: Record<string, string>) =>
    `Postgres ${d.serverVersion ?? ''}${d.pending && d.pending !== '0' ? `, ${d.pending} migrations not applied` : ''}${d.unknown && d.unknown !== '0' ? `, ${d.unknown} migrations newer than the admin service` : ''}`,
  empty: 'No part has reported in yet.',
  gateway: (d: Record<string, string>) =>
    d.configured === 'false'
      ? 'No AI gateway is configured'
      : d.failures && d.failures !== '0'
        ? `The last ${d.failures} reads of the gateway failed`
        : 'Last seen is the admin service’s last read of the gateway',
  instanceChecks: (lines: string[]) => `Checks: ${lines.join('; ')}`,
  instanceLine: (id: string, slot: string, version: string) => `Instance ${id} · ${slot} · ${version}`,
  instanceTimes: (started: string, heartbeat: string) => `Started ${started} · Last heartbeat ${heartbeat}`,
  instances: 'Instances',
  instancesCount: (live: number, total: number) => (total > live ? `${live} running, ${total - live} gone` : `${live} running`),
  instancesTitle: (count: number) => (count === 1 ? 'Instance' : `Instances (${count})`),
  /** One line under a part's name, by kind. */
  kinds: {
    dependency: 'As the workers report it',
    tool_server: 'The platform’s tool server',
  } as Record<string, string>,
  lastSeen: 'Last seen',
  lead: 'Each service reports in every 30 seconds. A part that has sent nothing for 2 minutes is silent.',
  list: 'Parts of the platform',
  /** The names of the parts that are not a service of their own name. */
  names: { gateway: 'AI gateway', postgres: 'Database' } as Record<string, string>,
  needAttention: (n: number, total: number) => `${n} of ${total} need attention`,
  never: 'Never',
  noVersion: 'Not reported',
  openToolServer: 'Open the tool server',
  outside: 'Open WebUI and the proxy are not on this page. The host’s monitoring watches them.',
  part: 'Part',
  partsCount: (total: number) => `${total} parts`,
  refresh: 'Refresh',
  replaced: 'Replaced by a newer instance',
  reporting: (n: number) => (n === 1 ? 'Reported by 1 running worker' : `Reported by ${n} running workers`),
  schema: (migration: string) => `Database schema ${migration}`,
  stale: (at: string) => `The page could not be read again. It shows the parts as they were at ${at}.`,
  starting: 'Starting',
  state: 'State',
  states: { healthy: 'Healthy', degraded: 'Degraded', unhealthy: 'Unhealthy', silent: 'Silent' } as Record<string, string>,
  tileState: 'State',
  tileVersion: 'Version',
  toolServer: (d: Record<string, string>) =>
    d.checked === 'false'
      ? 'Not checked since the admin service started. It is checked every 15 minutes, or now with Test connection on its page.'
      : d.reason
        ? `The last check failed: ${d.reason}`
        : d.serverState && d.serverState !== 'active'
          ? `The server is ${d.serverState}`
          : 'Last seen is the last check that reached it',
  version: 'Version',
  versionMismatch: 'Version mismatch',
  versionMismatchHint: (versions: string[]) => `The running instances report different versions: ${versions.join(', ')}`,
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
  access: 'Your access',
  allDepartments: 'As a platform administrator you see all departments.',
  assistant: 'Assistant',
  byDepartment: 'By department',
  cost: 'Cost',
  departments: 'Departments',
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
  failures: (n: number) => (n === 1 ? '1 failure in a row' : `${n} failures in a row`),
  /** Health's one line (admin design §5.5.1 item 6). */
  fetches24h: 'Fetches, 24 h',
  gatewayVersion: (version: string) => `AI gateway (Fors) ${version}`,
  gatewayVersionUnknown: 'AI gateway (Fors): not reached yet',
  /** Home's greeting by the time of day, with the first name when there is one (admin design §5.7). */
  greeting: (part: 'morning' | 'afternoon' | 'evening', firstName: string | null) =>
    `Good ${part}${firstName ? `, ${firstName}` : ''}`,
  health: 'Health',
  hide: 'Hide',
  hideFor: (name: string) => `Hide Get started: ${name}`,
  /** Under the greeting: the departments, then the roles (admin design §5.7). */
  identity: (departments: string[], roles: string[]) => [departments.join(OVERVIEW_LIST), roles.join(OVERVIEW_LIST)].filter(Boolean).join(OVERVIEW_PARTS),
  kallaVersion: (version: string) => `Källa ${version}`,
  lastSuccess: (when: string) => `Last success: ${when}`,
  /** The greeting line's separators, for the page that marks the department names up (#1049). */
  listSeparator: OVERVIEW_LIST,
  live: 'Assistants in use',
  liveCaption: 'Assistants in use in the last 7 days, the most asked first',
  liveEmpty: 'No questions in the last 7 days',
  liveMeta: 'Last 7 days',
  modelSync: 'Model sync',
  noDepartments: 'No departments are linked to your account.',
  noRoles: 'You have no role in Källa yet. Contact the platform team if you need access.',
  noRunsShort: 'none',
  noSuccess: 'No successful sync yet',
  notFound: 'Not found',
  organisationSync: 'Organisation sync',
  partSeparator: OVERVIEW_PARTS,
  profileAction: 'Create the embedding profile',
  profileText: 'Create the embedding profile first: it is the model that indexes the content, and no knowledge base can be created without it.',
  profileTitle: 'Set up the platform',
  questions: 'Questions',
  queue: 'Queue',
  queueOldest: (age: string) => `oldest queued: ${age}`,
  queueWaiting: (n: number) => (n === 1 ? '1 job waiting' : `${n} jobs waiting`),
  roles: 'Roles',
  runsDegraded: (n: number) => `${n} with remarks`,
  runsFailed: (n: number) => `${n} failed`,
  runsRunning: (n: number) => `${n} running`,
  runsSucceeded: (n: number) => `${n} done`,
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
  showHidden: (n: number) => `Show ${n} hidden`,
  source: 'From',
  thumbsDown: 'Thumbs down',
  thumbsUp: 'Thumbs up',
  unknownDepartment: (code: string) => `Unknown department (code ${code})`,
  /** Your access: the running releases of Källa and of the AI gateway it is connected to. */
  versions: 'Versions',
} as const

export const ORGANISATION = {
  code: 'Code',
  departments: 'Departments',
  empty: 'No departments have been fetched yet. The sync runs every five minutes.',
  /** Admin design §4.10: shown to platform admins after three failed runs. */
  failing: (since: string) => `The sync with the AI gateway has not worked since ${since}.`,
  lastRun: (when: string) => `Last fetched ${when}`,
  lead: 'Departments and teams are fetched from the AI gateway. Change them in the gateway’s administration.',
  name: 'Name',
  noTeams: 'No teams',
  status: 'Status',
  syncNow: 'Fetch now',
  synced: (departments: number, teams: number) =>
    departments + teams === 0 ? 'Everything was already up to date.' : `Updated ${departments} ${departments === 1 ? 'department' : 'departments'} and ${teams} ${teams === 1 ? 'team' : 'teams'}.`,
  syncedAt: 'Fetched',
  teams: 'Teams',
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
  /** The built-in handbook (admin design §19.1): its badge, its owner in the Department column and its state. */
  builtIn: 'Built in',
  change: 'Change',
  changeContact: 'Change the contact',
  contactEmail: 'Contact email',
  contactHint: 'Shown to the departments that may use the knowledge base. A person or a functional mailbox.',
  /** The pre-filled contact folded into one line (admin design §5.12, Drawers). */
  contactLine: 'Contact',
  contactName: 'Contact person',
  content: { files: 'Files I upload', web: 'A website or a list of addresses' },
  contentHelp: {
    files: 'Documents and whole folders you upload. You add them on the next page.',
    web: 'Pages the platform fetches from the web. You add the source on the next page.',
  },
  contentQuestion: 'What goes in?',
  contentRequired: 'Choose what goes in.',
  create: 'Create knowledge base',
  created: (name: string) => `The knowledge base ${name} has been created.`,
  createdNoFiles: (name: string, problem: string) =>
    `The knowledge base ${name} has been created, but not its files source: ${problem} Use Add files on the Content tab.`,
  department: 'Department',
  departmentRequired: 'Choose a department.',
  documents: 'Documents',
  empty: 'Here you build knowledge bases and assistants for your department.',
  emptyAll: 'There are no knowledge bases yet.',
  emptyShared: 'No other department shares a knowledge base with yours yet.',
  lastFetch: 'Last fetch',
  lead: 'A knowledge base gathers sources, for example a website or files, that the assistants can search.',
  level: 'Information class',
  /** The list's column (admin design §5.7): *Information class* wraps there. */
  levelColumn: 'Class',
  levelQuestion: 'Who may read the content?',
  levelRequired: 'Choose who may read the content.',
  list: 'Knowledge bases',
  name: 'Name',
  nameRequired: 'Enter a name.',
  neverFetched: 'Never',
  /** No quality yet; on a shared row, its Last fetch (another department's sources are not shown). */
  noValue: '–',
  notPublished: 'Not published',
  notPublishedHint: 'Not published: only visible in Test.',
  platform: 'Platform',
  published: 'Published',
  quality: 'Quality',
  readOnly: 'Read-only',
  /** Contains the placeholder's words, so the visible text is in the accessible name (WCAG 2.5.3; #1036). */
  search: 'Search by name in knowledge bases',
  /** The search field's placeholder; it has no label above it, the aria-label is `search` (admin design §5.7). */
  searchPlaceholder: 'Search by name',
  shared: 'Shared',
  sharing: 'Sharing',
  state: 'State',
  topics: 'Topics',
  views: { mine: 'Ours', shared: 'Shared with us', all: 'All' },
  viewsLabel: 'Which knowledge bases',
} as const

/**
 * A website that isn't open to everyone: the question on Add source and the drawer that marks a source, what the pages say about it
 * afterwards, and the MCP switch of its knowledge base.
 */
export const CLOSED = {
  agreedBy: 'Agreed by',
  agreedByHint: 'The person or team that answers for the website.',
  agreedByRequired: 'Enter who agreed.',
  agreedOn: 'Date',
  agreedOnRequired: 'Enter the date, today or earlier.',
  /** On Access and in the app's drawer, beside an app with one key for all its users. */
  appWithoutUsers: (app: string, hosts: string) =>
    `${app} doesn’t tell Källa who is asking. Everyone who can open ${app} can get answers from ${hosts}, which isn’t open to everyone.`,
  /** The badge on the source, its knowledge base and the lists. */
  badge: 'Not open to everyone',
  checkLater: 'The website is not checked or fetched yet. A platform administrator approves it first. After that you can preview it on the source’s page.',
  confirmRequired: 'Tick the box to confirm.',
  confirmTitle: 'Confirm, once',
  confirmed: 'Confirmed by',
  confirmedValue: (who: string, when: string) => `${who}, ${when}`,
  everyoneGets: 'Everyone who can use this knowledge base will get answers from every page Källa’s server can open.',
  everyoneGetsHint: 'Källa does not check who may read each page.',
  hosts: (hosts: string[]) => (hosts.length > 3 ? `${hosts.slice(0, 3).join(', ')} and ${formatNumber(hosts.length - 3)} more` : hosts.join(', ')),
  levelStays: 'Some of the content comes from a website that isn’t open to everyone, so the information class can only be raised.',
  manageOnly: 'Only a department administrator can add a website that isn’t open to everyone.',
  mark: 'Mark as not open to everyone',
  markLead: 'Use this when the website needs a sign-in, or lets in only some networks or servers. The source is then not fetched until a platform administrator approves the website. If nobody has within 90 days, its pages leave the answers.',
  markTitle: 'The website isn’t open to everyone',
  marked: 'The source is marked as not open to everyone.',
  mcpAllow: 'Allow MCP clients',
  mcpAllowConsequence: (hosts: string) =>
    `The MCP clients and groups listed here can then search the knowledge base. The text goes to another product, also from ${hosts}, which isn’t open to everyone.`,
  mcpAllowTitle: 'Allow MCP clients to search this knowledge base?',
  mcpAllowed: 'MCP clients can search this knowledge base.',
  mcpAllowedBy: (who: string, when: string) => `Allowed by ${who}, ${when}. Another website that isn’t open to everyone turns it off again.`,
  mcpNowAllowed: 'MCP clients can now search the knowledge base.',
  mcpNowOff: 'MCP clients can no longer search the knowledge base.',
  mcpOff: 'MCP clients can’t search this knowledge base, not even those listed below.',
  mcpOffAdmin: 'Answers would go to another product, and some of the content comes from a website that isn’t open to everyone.',
  mcpOffAsk: 'Answers from this knowledge base would go to another product. Ask a platform administrator.',
  mcpStop: 'Stop MCP clients',
  menu: 'Not open to everyone…',
  no: 'No, not everyone can open it',
  noHint: 'It needs a sign-in, or lets in only some networks or servers.',
  owner: 'The website’s owner agreed',
  ownerAgreed: 'The website’s owner has agreed that Källa reads these pages.',
  /** The drawer that marks a source, for one that is Public: its pages are brought over by raising it first. */
  publicSource: 'This source is Public. Raise the information class of its knowledge base, and then of the source, to Internal or higher. Its pages are then fetched again and stored with the new class, and the source can be marked when none is left as Public.',
  question: 'Is the website open to everyone?',
  readers: {
    everyone: 'Everyone who works here',
    some: 'Some departments or groups',
    mixed: 'It differs from page to page, or I don’t know',
  } as Record<SourceReaders, string>,
  readersQuestion: 'Who can read these pages today?',
  readersRequired: 'Choose who can read the pages.',
  readersTitle: 'Who can read the pages',
  removing: 'The source is deleted. The rules for a website that isn’t open to everyone hold until its pages have been removed, about two weeks after the delete.',
  save: 'Save',
  savedWaiting: (name: string) => `${name} has been added. It is fetched when a platform administrator has approved the website.`,
  sharedAll: (hosts: string) => `Shared with the whole organisation. Some of the pages come from ${hosts}, which isn’t open to everyone.`,
  sharedSelected: (hosts: string) => `Shared with other departments. Some of the pages come from ${hosts}, which isn’t open to everyone.`,
  stays: 'This can’t be taken back. The source and its knowledge base can’t be public, and MCP clients can’t search the knowledge base until a platform administrator allows it.',
  yes: 'Yes, anyone can open it',
  yesHint: 'Also people who don’t work here, without signing in.',
} as const

/** The approval of a website that isn't open to everyone: its card on the source, and the drawer where a platform administrator gives it. */
export const APPROVAL = {
  approve: 'Approve…',
  approveAction: 'Approve for 12 months',
  approveLead: (until: string) => `Källa may then fetch the pages of these websites until ${until}. No other source can fetch them.`,
  approveTitle: 'Approve the website',
  approved: (until: string) => `Källa may fetch this website until ${until}.`,
  approvedBy: 'Approved by',
  approvedNotice: 'The website is approved.',
  ask: 'Ask a platform administrator to approve it.',
  changed: (hosts: string, leaves: string) => `${hosts} has been added since the website was approved. Nothing is fetched for this source until a platform administrator approves it again. The pages it already has go on answering until ${leaves}.`,
  check: 'Preview pages',
  checkAddresses: 'Addresses to preview',
  checkHint: 'One per line, at most 5.',
  checkInvalid: 'Enter one to five addresses that start with http:// or https://.',
  checkLead: 'See what Källa reads on the website. Previews of a website that isn’t open to everyone are for administrators of the department, and each is written to the audit log.',
  checked: 'I have checked the websites, who can read the pages, and that the owner agrees.',
  conflict: (host: string, source: string, collection: string, department: string) => `${source} in ${collection}, ${department}: ${host}`,
  conflictsConfirm: 'These sources stop fetching the website.',
  conflictsHint: 'The pages they already have stay and go on answering. Their administrators see it on Home and decide what to do with the pages.',
  conflictsTitle: 'Other sources fetch the website today',
  end: 'End the approval',
  endConsequence: 'The fetching stops at once, also a run that is going. The pages go on answering for 90 days. After that they answer again only when a platform administrator has approved the website again.',
  endConsequenceNow: 'The fetching stops at once, also a run that is going, and the pages leave every answer. They answer again only when a platform administrator has approved the website again.',
  endTitle: 'End the approval of this website?',
  ended: (on: string, leaves: string) => `The approval ended on ${on}, so nothing is fetched. The pages go on answering until ${leaves}. After that they answer again only when a platform administrator has approved the website again.`,
  endedBy: 'Ended by',
  endedNotice: 'The approval has ended.',
  ending: (until: string) => `The approval ends on ${until}. The fetching then stops, unless a platform administrator renews it before.`,
  endingBadge: 'Ends soon',
  hosts: 'Websites',
  method: 'How Källa gets in',
  methods: { 'server-address': 'The website lets in the address of Källa’s server' } as Record<string, string>,
  newHosts: 'Not approved before',
  own: 'By the same person who marked the source.',
  ownHint: 'You marked this source yourself. The source’s page and the audit log will say that the approval is your own.',
  publicConflict: (host: string, collection: string, department: string, pages: string, n: number) =>
    `${collection}, ${department}, has ${pages} ${n === 1 ? 'page' : 'pages'} from ${host}.`,
  publicHint: 'Anyone can already get answers from them. Approving the website doesn’t change that. Ask the department to remove the pages.',
  publicTitle: 'Pages from the website are already public',
  renew: 'Renew the approval…',
  reserved: 'No other source can fetch these websites. Another source can again when this source has been deleted, or the website taken out of it, and the last page has been removed, about two weeks later.',
  states: {
    waiting: 'Waits for approval',
    changed: 'Waits for a new approval',
    approved: 'Approved',
    ended: 'Approval ended',
    withheld: 'Out of the answers',
  } as Record<SourceApprovalState, string>,
  title: 'Approval',
  waiting: (leaves: string) => `Nothing is fetched from this website until a platform administrator approves it. Pages that the source already has go on answering until ${leaves}. After that they answer again only when the website has been approved.`,
  withheld: (on: string, left: string) => `The approval ended on ${on}, and the pages left every answer on ${left}. They are kept: when a platform administrator approves the website again they answer at once, without being fetched again.`,
  withheldBy: 'Taken out of the answers by',
  withheldNever: (left: string) => `Nobody approved the website within 90 days, so its pages left every answer on ${left}. They are kept: when a platform administrator approves the website they answer at once, without being fetched again.`,
  withheldNow: (left: string) => `A platform administrator took the pages out of every answer on ${left}. They are kept: when a platform administrator approves the website again they answer at once, without being fetched again.`,
  withhold: 'Take the pages out of the answers…',
  withholdAction: 'Take the pages out',
  withholdConsequence: 'No search, assistant, MCP client or link gives the pages any more. They are kept, and answer again only when a platform administrator approves the website.',
  withholdHint: 'For example when the website’s owner no longer agrees. Only a new approval takes it back.',
  withholdNotice: 'The pages are out of the answers.',
  withholdNow: 'Take the pages out of the answers at once',
  withholdTitle: 'Take the pages of this website out of the answers?',
} as const

/** Sharing levels in plain words (admin design §3.2, §5.5.2). */
export const SHARING_LABEL: Record<SharingLevel, string> = {
  department: 'Only our department',
  selected: 'Selected departments',
  municipality: 'Whole organisation',
}

export const COLLECTION = {
  addContact: 'Add contact',
  /** The header's primary action once the knowledge base is published (admin design §5.5.2). */
  addContent: 'Add content',
  addFiles: 'Add files',
  archived: 'archived',
  /** The built-in handbook's Overview line (admin design §19.1): why nothing on it can be changed. */
  builtInNote: 'The handbook comes with the platform. Each release brings its pages, so nobody edits, shares or links this knowledge base.',
  contact: 'Contact',
  documentFetched: 'Fetched',
  documentState: 'State',
  documentTitle: 'Document',
  documents: 'Documents',
  draftOnly: 'draft',
  filesSource: 'Upload source',
  held: 'Kept',
  level: 'Information class',
  live: 'Searchable',
  more: 'Show more',
  /** A tab's dot, for assistive technology (§5.5.2): a failed fetch on Content, a worse or missing evaluation on Quality. */
  needsAttention: (tab: string) => `${tab}, needs attention`,
  noContact: 'No contact yet',
  noDocuments: 'No documents yet. They arrive when a source has been fetched.',
  noFilesSource: 'This knowledge base has no files source yet. Add files creates it.',
  /** The Documents tab's empty text while *Only documents with personal data* is ticked (#1271). */
  noPiiDocuments: 'No documents with personal data.',
  noSources: 'Add a source, for example a website or files.',
  notLive: 'Not searchable',
  notUsed: 'No assistant uses the knowledge base yet.',
  onlyPii: 'Only documents with personal data',
  /** A row's name opens the document's page (B-104). */
  openDocument: (name: string) => `Show the document ${name}`,
  openSource: 'Open the source',
  owner: 'Owner',
  pii: 'Personal data',
  publish: 'Publish',
  published: (name: string) => `${name} is published.`,
  sharedWithYou: (owner: string) =>
    `${owner} shares this knowledge base with your department. Your assistants can use it; its sources and settings belong to ${owner}.`,
  sourceDocuments: 'Documents',
  sourceLastRun: 'Last run',
  sourceName: 'Name',
  sourceNoRun: 'Not run yet',
  sourceState: 'State',
  sourceStates: { active: 'Active', paused: 'Paused' } as Record<string, string>,
  sourceType: 'Type',
  sources: 'Sources',
  /** The Overview's sources table, named apart from its heading. */
  sourcesCaption: 'The sources with their last run and documents',
  /** The six tabs (admin design §5.5.2, UX pass UX2 C), each named in `?tab=`. */
  tabs: { overview: 'Overview', content: 'Content', documents: 'Documents', topics: 'Topics', quality: 'Quality', sharing: 'Sharing' },
  tabsLabel: 'Parts of the knowledge base',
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
} as const

/**
 * A document's page, a panel over the knowledge base's Documents tab (B-104; connectors design §10): its facts, the e-mail an
 * attachment belongs to, and an e-mail's attachments. An attachment follows its e-mail, so neither offers remove, replace or keep.
 */
export const DOCUMENT = {
  address: 'Address',
  /** Followed by the e-mail's subject as a link: "Attachment of Kallelse till sammanträde". */
  attachmentOf: 'Attachment of',
  attachments: 'Attachments',
  attachmentsLead: 'Each attachment is a document of its own, searched and cited on its own. It is removed, replaced or kept with the e-mail.',
  fallbackTitle: 'Document',
  fetched: 'Fetched',
  fileName: 'File name',
  followsEmail: 'This attachment follows its e-mail: remove, replace or keep the e-mail to change it.',
  loading: 'Loading the document …',
  noSubject: 'the e-mail',
  openAttachment: (name: string) => `Show the attachment ${name}`,
  openEmail: (subject: string) => `Show the e-mail ${subject}`,
  outcome: 'Outcome',
  /** How the document was read (processing §3.5): the latest parse, and the older ones behind a disclosure. */
  parseQuality: {
    title: 'Parse quality',
    lead: 'How well the document could be read, the last time its text was read.',
    none: 'Nothing is recorded about how this document was read.',
    observed: 'Read',
    method: 'Method',
    /** One method's share of a document's pages: "Text recognition (OCR): 25%". */
    share: (method: string, share: string) => `${method}: ${share} of the pages`,
    rule: 'Rule',
    score: 'Score',
    /** Under the latest score: it reads right for a high one too. */
    scoreHint: 'Counts the amount of text per page and how clean it is, so a short document scores low even when all of it was read.',
    ocrConfidence: 'OCR confidence',
    tables: 'Tables',
    emptyPages: 'Empty pages',
    older: (count: number) => (count === 1 ? '1 earlier reading' : `${count} earlier readings`),
    olderScore: (score: string) => `Score ${score}`,
    /** A page's method (the parser's strategy names). */
    pageMethods: {
      blank: 'Blank',
      'docling-ocr': 'Layout, with text recognition (OCR) of images',
      'docling-ocr-force': 'Text recognition (OCR) of the whole page',
      'docling-ocr-force@3': 'Text recognition (OCR) of the enlarged page',
      'docling-tables': 'Layout and tables',
      'docling-text': 'Layout',
      'text-layer': 'Text stored in the file',
    } as Record<string, string>,
    csv: 'Table file (CSV)',
    text: 'Text file',
    unknownMethod: 'Unknown',
    webPage: 'Web page, with the standard rules',
    webPageProfile: (version: string | undefined) => (version ? `Web page, with the site's profile, version ${version}` : 'Web page, with the site\'s profile'),
    wholeFile: 'The whole file at once',
    /** The built-in rules by name; any other is one an administrator made. */
    rules: { default: 'Standard', protokoll: 'Minutes', regulations: 'Regulations' } as Record<string, string>,
    adminRule: 'Made by an administrator',
  },
  passages: 'Passages',
  processing: 'Processing',
  state: 'State',
  type: 'Type',
} as const

/** The Sharing tab (admin design §5.5.2, §3.2, V35). */
export const SHARING = {
  allTopics: 'all',
  archived: 'Archived',
  assistant: 'Assistant',
  department: 'Department',
  departments: 'Departments',
  departmentsRequired: 'Choose at least one department.',
  draft: 'Draft',
  manageOnly: 'Only a department administrator can change the sharing.',
  municipality: 'Whole organisation',
  notUsed: 'No assistant uses the knowledge base yet.',
  only: (department: string) => `Only ${department}`,
  published: 'Published',
  question: 'Who may use this knowledge base in their assistants?',
  readOnly: 'Shared use is read-only: other departments use the content in their assistants, not the sources.',
  saved: 'The sharing has been saved.',
  selected: 'Selected departments',
  status: 'Status',
  topics: 'Topics',
  usedBy: (assistants: number, departments: number) =>
    `Used by ${assistants} ${assistants === 1 ? 'assistant' : 'assistants'} in ${departments} ${departments === 1 ? 'department' : 'departments'}`,
} as const

/** The Sharing tab's Access over MCP (knowledge design §4.2): the clients and groups that may search the knowledge base. */
export const MCP_ACCESS = {
  add: 'Add',
  ceiling: "A signed-in user still needs the knowledge base's information class to be within the client's highest information class.",
  client: 'Add client',
  clientOption: (name: string, ceiling: string) => `${name} (up to ${ceiling})`,
  clientPlaceholder: 'Choose an MCP client',
  empty: 'No MCP client can search this knowledge base.',
  group: 'Add group',
  groupHint: "The value of the groups claim in the user's token.",
  groupTooLong: 'At most 256 characters.',
  kinds: { client: 'Client', group: 'Group', department: 'Department' } as Record<string, string>,
  lead: 'Which MCP clients may search this knowledge base?',
  noClients: 'No MCP client is registered.',
  remove: 'Remove',
  removeLabel: (name: string) => `Remove ${name}`,
  saved: 'The access over MCP has been saved.',
  title: 'Access over MCP',
  tooMany: 'At most 50 clients and groups.',
} as const

/** The Topics tab (admin design §5.5.2): tags set by the sources' path rules. */
export const TOPICS = {
  /** "Add topics" until a section is ticked. */
  add: (n: number) => (n === 0 ? 'Add topics' : `Add ${n} ${n === 1 ? 'topic' : 'topics'}`),
  /** The topic form (§5.5.2): Add topic, Edit, Remove. */
  addTopic: 'Add topic',
  address: 'Address or folder',
  addressHint: 'A path such as /bygga-bo-och-miljo/, an address pasted from the browser, or a folder of files such as HR/. One that ends in / covers everything under it.',
  advancedLead: 'Every rule kind of the processing. A rule the form cannot show in words is edited as its JSON.',
  changed: (topic: string) => `The topic ${topic} is saved. The documents are being processed again.`,
  covered: (tags: string) => `Already a topic: ${tags}`,
  date: 'Date from the path (optional)',
  dateHint: 'yyyy-MM-dd, with ${name} for a named group of the expression, such as ${y}-01-01.',
  documentType: 'Document type (optional)',
  documents: 'Documents',
  documentsField: 'Documents',
  edit: 'Edit',
  editRule: (topic: string, rule: string) => `Edit ${topic}: ${rule}`,
  editTitle: (topic: string) => `Save the topic ${topic}?`,
  editTopic: 'Edit topic',
  fileType: 'File type',
  firstTen: 'The first ten',
  hideUnder: 'hide the sections under it',
  json: 'The rule as JSON',
  jsonHint: 'This rule has more than the form shows. "tags" are its topics.',
  jsonInvalid: 'Write one rule as a JSON object with "match", "on" and "tags".',
  kinds: {
    under: 'under the address',
    title: 'whose title contains',
    type: 'of the file type',
    advanced: 'Advanced',
  } as Record<string, string>,
  lead: 'A topic is a part of the knowledge base: the documents under an address or a folder, with a title, or of a file type. Assistants can limit a link to some topics.',
  loadingUnder: (section: string) => `Loading the sections under ${section}…`,
  match: 'Pattern',
  matchRequired: 'Write what the rule matches.',
  matches: (n: string, total: string) => `Matches ${n} of ${total} documents`,
  matchesPartial: (n: string, checked: string, total: string) => `Matches ${n} of the first ${checked} of ${total} documents (the rest would take too long to check)`,
  noMatch: (source: string) => `No document of ${source} matches this rule yet.`,
  noRule: 'No rule any more',
  noSuggestions: 'No section of this source has 5 documents or more yet.',
  none: 'No topics yet. They appear once a source with path rules has been fetched.',
  noneUnder: 'No section under it has 5 documents or more.',
  on: 'Match on',
  onOptions: {
    path: 'Path (a pattern with * and **)',
    'path-regex': 'Path (a regular expression)',
    host: 'Host',
    'title-regex': 'Title (a regular expression)',
    mediaType: 'File type (media type)',
  } as Record<string, string>,
  otherSources: (n: number) => `${n} other ${n === 1 ? 'source' : 'sources'}`,
  /** A published rule's tag before its source has been processed again (§5.5.2). */
  pending: 'pending',
  /** A removed topic until its documents are processed again (§5.5.2, #1082). */
  pendingRemoval: 'Pending removal',
  pick: (section: string) => `Add ${section} as a topic`,
  pickUnder: (section: string, parent: string) => `Add ${section}, under ${parent}, as a topic`,
  planFailed: (processing: string) => `The plan for ${processing} could not be made. Nothing was saved.`,
  /** Saving: one publication plan per processing, confirmed as one (§6.6). */
  planning: 'Working out what needs processing again…',
  previewing: 'Counting the documents…',
  /** For `Edit` and `Read` of the owning department (§5.5.2). */
  readOnly: 'Topics are changed by whoever may edit processing.',
  remove: 'Remove topic',
  removeLead: 'The processing is published without the topic\u2019s rules, and these documents are processed again.',
  removeTitle: (topic: string) => `Remove the topic ${topic}?`,
  removed: (topic: string) => `The topic ${topic} is removed. The documents are being processed again.`,
  /** A plan writes the processing's draft (§6.6): an unpublished change made on a source page is replaced (#1075). */
  replacesDraft: 'An unpublished change to this processing’s settings is replaced by this one.',
  rowMenu: (topic: string) => `Actions for ${topic}`,
  rule: 'Rule',
  save: 'Save topic',
  saveConfirm: 'Confirm',
  saveLead: 'The processing is published with the new rules, and these documents are processed again. The topics show as pending until then.',
  savePlan: (processing: string, documents: string) => `${processing}: saving processes ${documents} documents again`,
  saveSources: (names: string) => `Sources: ${names}`,
  saveTitle: (n: number) => `Add ${n} ${n === 1 ? 'topic' : 'topics'}?`,
  saved: (n: number) => `${n === 1 ? 'The topic is' : `${n} topics are`} saved. The documents are being processed again.`,
  section: 'Section',
  showUnder: 'show the sections under it',
  source: 'Source',
  sourceField: 'Source',
  /** The suggestions (§5.5.2): one block per source. */
  suggested: (source: string) => `Suggested from ${source}`,
  suggestedLead: 'Sections of the source with 5 documents or more. Tick the ones that should be a topic.',
  tag: 'Topic',
  tagFor: (section: string) => `Topic for ${section}`,
  tagInvalid: 'Use lower-case letters, digits and hyphens, at most 50.',
  tagRequired: 'Write a topic.',
  tagsRequired: 'Give the rule at least one topic in "tags".',
  titleText: 'Title contains',
  topic: 'Topic',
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
  zeroConfirm: 'Save anyway',
  zeroConsequence: 'No document matches it now. It is allowed: it tags pages that are fetched later.',
  zeroTitle: 'Save a rule that matches nothing?',
} as const

/** The Map (admin design §5.5.6): its table and its drawing (B-67). */
export const MAP = {
  allDepartments: 'All',
  assistant: 'Assistant',
  caption: 'Map of knowledge bases, assistants and channels',
  channel: 'Channel',
  department: 'Department',
  draftOnly: 'draft',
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
  empty: 'Nothing to show for this choice.',
  filters: 'Filter the map',
  knowledgeBase: 'Knowledge base',
  lead: 'Which sources feed which knowledge bases, the assistants that use them and the channels that offer them, with who is responsible.',
  none: '–',
  notPublished: 'not published',
  responsible: 'Responsible',
  shared: 'Shared',
  sharedIn: (owner: string) => `shared by ${owner}`,
  show: 'Show',
  showOptions: { all: 'Everything', shared: 'Shared knowledge bases', unlinked: 'Knowledge bases without an assistant' } as Record<string, string>,
  /** The filter row's count (admin design §5.12 *Filters*). */
  shown: (n: number) => `${n} ${n === 1 ? 'row' : 'rows'}`,
  source: 'Source',
  topics: (t: string) => `topics: ${t}`,
  version: (n: number) => `version ${n}`,
  /** The drawing (admin design §5.5.6, B-67). */
  view: 'Show as',
  views: { table: 'Table', drawing: 'Drawing' },
} as const

export const SOURCE = {
  add: 'Add source',
  /** The Add source drawer's fold: the sitemaps and the advanced crawl fields (admin design §5.12, Drawers). */
  advanced: 'More options',
  /** The built-in handbook's source (admin design §19.1). */
  builtInNote: 'The handbook’s files come with each release. Nobody uploads, replaces or deletes them here.',
  check: 'Check',
  checkFailed: 'The check found something you must fix before you save.',
  checkInfo: 'Info',
  checkResult: 'Result of the check',
  checkStates: { pass: 'OK', warn: 'Note', fail: 'Blocks' } as Record<'pass' | 'warn' | 'fail', string>,
  checking: 'Checking the website',
  chooseType: 'What do you want to fetch?',
  estimatedPages: (n: string) => `About ${n} pages`,
  exclude: 'Skip',
  excludeHint: 'Patterns, one per line, written like Only include. Skip wins over Only include.',
  fetchMode: 'Fetch pages with',
  fetchModeHint: 'HTTP is faster and right for most websites. Choose a browser for a website that builds its pages with JavaScript.',
  fetchModes: { http: 'HTTP', browser: 'A browser (JavaScript)' } as Record<'http' | 'browser', string>,
  include: 'Only include',
  includeHint: 'Patterns, one per line, for example www.example.org/building* for that page (also when its address goes on, as in building.4.1a2b.html) and www.example.org/building/** for every page under it. * stays within one part of the path, ** crosses parts. A leading https:// is ignored. Empty means the whole website.',
  level: 'Information class',
  levelHint: 'At most the same as the knowledge base.',
  maxDepth: 'Maximum number of link steps from a start address',
  maxPages: 'Maximum number of pages',
  name: 'Name of the source',
  nameRequired: 'Enter a name for the source.',
  needsJavaScript: 'This site seems to need JavaScript.',
  noPipeline: 'There is no processing for this source type yet. Contact the platform team.',
  numberInvalid: 'Enter a whole number.',
  piiMode: 'If a document may contain personal data',
  piiModes: {
    hold: 'Keep it out of the search until someone has looked at it',
    report: 'Make it searchable and show it in the report (personal identity numbers are always kept out)',
  } as Record<'hold' | 'report', string>,
  preview: 'Preview',
  previewCrawlHint: 'For a new website it also reads up to about 60 more of its pages to learn which parts are the content, which can take up to two minutes.',
  previewFirst: 'Only the first 5 addresses are previewed.',
  previewHint: 'Fetches up to 5 of the addresses and shows what is left of the pages. Nothing is saved.',
  previewResult: 'Result of the preview',
  previewing: 'Previewing the pages',
  readySelector: 'Content is ready when this element has text',
  readySelectorHint:
    'Optional. A CSS selector naming the element that holds the loaded content, for example #content article; not a container that shows “Loading…”. Empty: the page is ready when it has stopped loading.',
  readySelectorInvalid: 'Enter at most 500 characters.',
  renderWords: (raw: string, rendered: string) => `${raw} words without JavaScript, ${rendered} with JavaScript`,
  save: 'Save and fetch',
  saveUpload: 'Save',
  saved: (name: string) => `The source ${name} has been saved and fetching has started.`,
  savedNoSync: (name: string) => `The source ${name} has been saved.`,
  schedule: 'Fetch again',
  scheduleCustom: 'Cron expression',
  scheduleCustomHint:
    'Five fields: minute, hour, day of the month, month, day of the week. For example 30 3 * * * for every night at 03:30, or 0 6 * * 1-5 for weekdays at 06:00.',
  scheduleDefaultIs: (schedule: string) => `The platform default (${schedule})`,
  scheduleHint:
    'When the source is fetched again to pick up changes, in Swedish time. Each source starts a fixed while after the time (up to 90 minutes by default) so they do not all start at once. Fetch now works at any time.',
  scheduleInvalid: 'Enter five fields separated by spaces, for example 30 3 * * *.',
  schedulePresets: {
    default: 'The platform default for this type',
    nightly: 'Every night at 02:00',
    weekly: 'Every Saturday night at 01:00',
    custom: 'At a time of my own (cron)',
  } as Record<'default' | 'nightly' | 'weekly' | 'custom', string>,
  scrollToLoad: 'Scroll to load more content',
  scrollToLoadHint: 'For pages that load more content as you scroll. Slower.',
  signInHost: (host: string) => `The sign-in page is on ${host}`,
  sitemaps: 'Sitemaps',
  sitemapsHint: 'Optional, one address per line, for example https://www.example.org/sitemap.xml or a compressed …/sitemap.xml.gz. Use it when the check finds no sitemap: the website’s robots.txt and /sitemap.xml are always tried.',
  sitemapsInvalid: 'Each sitemap address must start with http:// or https://. At most 20.',
  startUrls: 'Start addresses',
  startUrlsHint: 'One per line. The website is fetched from them, following links within the same website.',
  typeHelp: {
    'url-list': 'Specific pages. Only the addresses in the list are fetched; no links are followed.',
    crawl: 'A whole website or a part of it. Links are followed from the start addresses.',
    upload: 'Files that you upload, for example PDF or Word.',
    sharepoint: 'Documents in SharePoint.',
  } as Record<SourceType, string>,
  uploadLater: 'You upload files on the source’s page once it has been created.',
  urls: 'Addresses',
  urlsHint: 'One address per line, starting with https://.',
  urlsRequired: 'Enter at least one address that starts with http:// or https://.',
  useBrowser: 'Fetch pages with a browser',
} as const

/** The preview result (admin design §6.4): documents as tabs, the stage strip, Before / After and each stage's output. */
export const PREVIEW = {
  after: 'After: with the site profile',
  before: 'Before: without a site profile',
  beforeAfter: 'Before / After',
  breadcrumb: 'Breadcrumbs',
  chunks: (n: number, tokens: number) => `${formatNumber(n)} ${n === 1 ? 'passage' : 'passages'}, ${formatNumber(tokens)} tokens`,
  document: (n: number) => `Page ${n}`,
  documentDate: 'Document date',
  documents: 'Previewed pages',
  expired: 'The preview no longer exists (it is kept for 24 hours). Run it again.',
  expires: (time: string) => `Kept until ${time}.`,
  fetchModes: { http: 'over HTTP', browser: 'in a browser' } as Record<string, string>,
  noOutput: 'The step has no output to show.',
  noText: 'No text was left.',
  page: (n: number) => `page ${n}`,
  piiCounts: 'Personal data found',
  piiFired: 'Makes the document flagged',
  piiNone: 'No personal data was found.',
  piiState: 'State in the knowledge base',
  piiStates: { live: 'Searchable', held: 'Kept out of the search' } as Record<string, string>,
  piiTypes: {
    personnummer: 'Personal identity numbers', samordningsnummer: 'Coordination numbers', email: 'Email addresses', emailExternal: 'External email addresses',
    phone: 'Phone numbers', name: 'Names',
  } as Record<string, string>,
  /** Why a crawl's website without a profile shows the preset (`siteProfile.fallback`). */
  profileFallbacks: {
    off: 'No profile was learned for the website: learning is switched off here.',
    time: 'No profile was learned for the website: there was too little time to read enough of its pages.',
    pages: 'No profile was learned for the website: fewer than ten of its pages could be read.',
    listing: 'No profile was learned for the website: its robots.txt or a sitemap could not be read, so too few pages were found.',
    'other-host': 'No profile was learned for the website: the page is on a different website from the start addresses.',
    error: 'No profile was learned for the website: something went wrong while learning. Run the preview again.',
  } as Record<string, string>,
  profileGeneric: (host: string) => `Site profile for ${host}: none, general rules`,
  profileLearned: (host: string) => `Site profile for ${host}: learned by Källa`,
  profileLearnedNow: (host: string, pages: number) =>
    `Site profile for ${host}: Learned from ${formatNumber(pages)} sampled ${pages === 1 ? 'page' : 'pages'}; saved when the source first fetches`,
  profileManual: (host: string) => `Site profile for ${host}: own profile`,
  profilePreset: (host: string, preset: string) => `Site profile for ${host}: the preset ${preset}`,
  reused: 'reused',
  stageLabel: {
    fetch: 'Fetch', scan: 'Virus scan', detect: 'File type', parse: 'Read', clean: 'Clean', chunk: 'Passages',
    'personal-data': 'Personal data', embed: 'Vectors', index: 'Index',
  } as Record<string, string>,
  stageState: { succeeded: 'Done', failed: 'Failed', skipped: 'Skipped' } as Record<string, string>,
  stages: 'Steps',
  title: 'Title',
  tokens: (n: number) => `${formatNumber(n)} tokens`,
  truncated: 'The output is larger than 2 MB and is shown cut short.',
  view: 'Show',
  visibleDate: 'Date on the page',
} as const

/** A flagged document's personal-data actions (admin design §4.5, §5.5.2, §5.5.3, V26; B-63). */
export const PII_ACTIONS = {
  /** The decision column's hidden label in the report (screen readers). */
  actions: 'Decide',
  addingExclude: 'Adding the page to the source’s exclude patterns…',
  approve: 'Approve',
  clearConsequence:
    'Approving says the personal data is real and may be shown. A version held back is released to the search at once, and later versions are covered too as long as no count rises. The reason is recorded in the audit log.',
  clearFailed: 'The decision could not be saved. Try again.',
  clearTitle: (title: string) => `Approve ${title}?`,
  clearUnknown: 'Källa could not check whether the decision was saved. Reload the page to see its state.',
  cleared: 'The document has been approved.',
  clearing: 'Saving the decision…',
  excludeFailed: (problem: string) =>
    `The document has been rejected, but the page could not be added to the source’s exclude patterns: ${problem} Add it on the source’s page under Edit.`,
  excludeHint: 'The source stops fetching this page, and it is removed at the next fetch. The change is saved to the source’s settings.',
  excludeOffer: 'Also stop fetching this page',
  /** The list of exclude patterns the reject would add (screen readers). */
  excludePatterns: 'Exclude patterns to add',
  failed: 'The highlights could not be made. Try again.',
  falsePositive: 'False positive',
  falsePositiveConsequence:
    'A false positive says that what was found is not personal data. The document is released as with an approval, and the types you tick are recorded so the detection can be tuned. The reason is recorded in the audit log.',
  falsePositiveReason: 'Why is it not personal data?',
  falsePositiveReasonHint: 'At least 10 characters, for example: "The numbers are case numbers, not personal identity numbers."',
  falsePositiveTitle: (title: string) => `Mark ${title} as a false positive?`,
  highlightsLead: 'The document’s text with what the check found marked. Opening this is recorded in the audit log.',
  highlightsTitle: (title: string) => `Personal data in ${title}`,
  markedFalsePositive: 'The document has been marked as a false positive.',
  match: (type: string) => `Found: ${type}`,
  none: 'Nothing was found in the current text.',
  passage: (n: number) => `Passage ${n}`,
  reason: 'Why may it be shown?',
  reasonHint: 'At least 10 characters, for example: "The phone numbers are the contact centre’s."',
  reasonTooShort: 'Write at least 10 characters.',
  reject: 'Reject',
  rejectConsequence:
    'Rejecting says the document must not be used. It leaves the search in every knowledge base at once, and later versions stay out too, until someone approves it or marks it as a false positive. The reason is recorded in the audit log.',
  rejectFailed: 'The reject could not be saved. Try again.',
  rejectReason: 'Why must it not be used?',
  rejectReasonHint: 'At least 10 characters, for example: "The page shows a private person’s phone number."',
  rejectTitle: (title: string) => `Reject ${title}?`,
  rejectUnknown: 'Källa could not check whether the reject was saved. Reload the page to see its state.',
  rejectUpload: 'The file stays in the source. To remove it for good, delete it from the source’s file list.',
  rejected: 'The document has been rejected.',
  rejectedExcluded: 'The document has been rejected, and the source no longer fetches it.',
  rejecting: 'Rejecting the document…',
  running: 'Finding the personal data…',
  showHighlights: 'Show highlights',
  typesLegend: 'Which types were wrong?',
  typesLoading: 'Reading the types that were found…',
  typesNone: 'No type is flagged on this document now. Reload the page to see its state.',
  typesRequired: 'Tick at least one type.',
} as const

/** A document's personal-data review decision (processing §9.5; admin design §5.5.2, §5.5.3). */
export const PII_DECISION = {
  approved: 'Approved',
  false_positive: 'False positive',
  rejected: 'Rejected',
} as Record<string, string>

/** Edit source (admin design §5.5.3, V25). */
export const SOURCE_EDIT = {
  archived: 'archived',
  closedHosts: 'The source gets another website, and it isn’t open to everyone. Make sure that everyone who works here can read it and that its owner has agreed. Nothing is fetched for the source until a platform administrator has approved it again. MCP clients can’t search the knowledge base until a platform administrator allows it again.',
  demote: 'Demote',
  demoteHint: 'One pattern per line, for example www.example.org/building/**/archive/**, and after a space a factor between 0 and 1 (without a factor: 0,5). Results from those pages rank lower.',
  demoteInvalid: 'Enter one pattern per line, optionally followed by a factor between 0 and 1, for example 0,5.',
  demoted: 'Demoted',
  draft: 'draft',
  edit: 'Edit',
  identity: 'Addresses are recognised in a new way. Documents may be fetched again and old ones removed.',
  impactTitle: 'The change affects what is fetched',
  impactTitleFiles: 'The change affects the files',
  level: (n: number, level: string) =>
    `The information class changes to ${level}. Every document of the source (${formatNumber(n)} now) is fetched again, and processed and stored as ${level}. That takes about as long as the first fetch. Answers use a document’s old copy until the new one is ready.`,
  levelFiles: (n: number, level: string) =>
    `The information class changes to ${level}. Every file of the source (${formatNumber(n)} ${n === 1 ? 'document' : 'documents'} now) is processed again and stored as ${level}. That takes about as long as when the files were uploaded. Answers use a file’s old copy until the new one is ready.`,
  refetch: 'Pages are fetched in a new way: every page of the source is fetched again now. A browser is slower than HTTP, so this fetch takes longer.',
  save: 'Save',
  saveAnyway: 'Save anyway',
  saved: 'The source has been saved. The change applies from the next fetch.',
  savedFiles: 'The source has been saved.',
  savedLevel: 'The source has been saved. Its documents are stored again with the new information class.',
  scope: (n: number) => `The scope changes. Of the source’s ${formatNumber(n)} documents, those that end up outside are removed at the next fetch.`,
  title: 'Edit source',
  usedBy: (names: string) => `Affects the assistants: ${names}.`,
} as const

/** `1 question`, `2 questions`. */
const questionCount = (n: number) => `${n} ${n === 1 ? 'question' : 'questions'}`

const ratio = (v: number | null) => (v == null ? '–' : formatDecimal(v, 2, 2))

/** Publication (admin design §6.6, §6.7): plan, re-processing, report, Keep / Restore. */
export const PUBLICATION = {
  accuracy: (recall: number | null, questions: number) => `Accuracy ${ratio(recall)} · ${questionCount(questions)}`,
  affected: 'Affected sources',
  compared: (before: number | null, wins: number, losses: number) => `Before: ${ratio(before)} · ${wins} better, ${losses} worse`,
  confirm: 'Confirm',
  confirmConsequence: 'The sources are processed again with the new settings. Afterwards the test questions run and the result is shown here.',
  confirmTitle: 'Publish the change?',
  documents: (n: string) => `${n} documents`,
  estimatedCost: 'Estimated cost',
  /** An embedding model in the plan has no price in the model list: not the same as free. */
  estimatedCostUnknown: 'The model’s price is unknown.',
  evaluating: 'The test questions are running.',
  lead: (pipeline: string, draft: number) => `Processing ${pipeline}, version ${draft}`,
  nothingToDo: 'No document needs new work.',
  openRun: 'Show run',
  plan: 'Plan',
  /** The plan table (§6.6 step 2, B-102): one row per group of the result, by the step it starts from, and a total line. */
  planCaption: 'Documents processed again, by the step they start from',
  planColumns: {
    fromStage: 'Starts from', documents: 'Documents', parserPages: 'Pages to read', embeddingTokens: 'Embedding tokens', llmTokens: 'LLM tokens',
    estimatedMinutes: 'Time',
  },
  planNote: 'The search uses the old passages until each document is done. Steps that have not changed are reused at no cost.',
  planning: 'Working out what needs processing again',
  published: 'Published',
  publishedDone: 'The change is published. The sources are being processed again.',
  rekeyed: (n: string, count: number) => `${n} ${count === 1 ? 'document needs' : 'documents need'} no new work.`,
  report: 'Result',
  reprocessing: (since: string) => `The sources have been processing again since ${since}. The result is shown when they are done.`,
  rollback: 'Restore',
  rollbackConsequence: (n: number) =>
    `Version ${n} is published again and the sources are processed again. Within 14 days the earlier passages are taken back without reading the documents again.`,
  rollbackTitle: (n: number) => `Restore version ${n}?`,
  rolledBack: 'Restored',
  rolledBackDone: (n: number) => `Version ${n} is published again.`,
  rolledBackHint: 'The change has been restored. A newer version now applies.',
  /** Beside Restore: doing nothing keeps the publication, so there is no Keep (admin design §6.6 step 5). */
  staysHint: 'The change stays published unless you restore the version before it.',
  superseded: 'Replaced by a newer plan',
  supersededHint: 'There is a newer plan for the same processing. Open that one instead.',
  /** A conservative estimate in minutes: `~25 min`, `~1 h`, `~1 h 25 min`. */
  time: (n: number) => {
    const hours = Math.floor(n / 60)
    const minutes = n % 60
    return hours === 0 ? `~${minutes} min` : minutes === 0 ? `~${hours} h` : `~${hours} h ${minutes} min`
  },
  title: 'Publication',
  total: 'Total',
  waiting: 'Waiting',
} as const

/** The source page's Processing card and the parameter drawer (admin design §6.3, §6.6). */
export const PIPELINE = {
  draft: (n: number) => `Draft: version ${n}`,
  edit: 'Edit processing',
  editLead: 'The change applies to every source that uses the processing. You see the plan before anything is processed again.',
  invalidJson: 'This is not valid JSON.',
  invalidNumber: 'Enter a whole number.',
  json: 'JSON. Leave it as it is if you are unsure.',
  name: 'Processing',
  options: {
    auto: 'Automatic', force: 'Always', off: 'Off', fast: 'Fast', accurate: 'Accurate',
  } as Record<string, string>,
  params: {
    chunkTokens: 'Passage length (tokens)',
    overlapPercent: 'Overlap between passages (percent)',
    ocr: 'Text recognition in scanned documents',
    tables: 'Tables',
    pathRules: 'Topics',
  } as Record<string, string>,
  pathRulesEdit: 'Edit on the Topics tab',
  pathRulesKept: 'Topics are edited on the knowledge base\u2019s Topics tab; publishing here keeps them as they are.',
  pathRulesNone: 'No topics',
  platformShared: 'The processing is shared by the whole platform. When you publish, the knowledge base gets its own copy.',
  publish: 'Publish…',
  range: (min: number, max: number) => `From ${min} to ${max}.`,
  title: 'Processing',
  /** The source page's Topics field, read-only (§5.8): the rules are edited on the knowledge base's Topics tab. */
  /** The read-only Topics row (`pathRules`, §5.8). */
  topics: 'Topics',
  version: 'Published version',
} as const

/** Files and Quarantine on the source page (admin design §4.5, connectors §9, §11). */
export const FILES = {
  attachmentOf: (name: string) => `Attachment of ${name}`,
  /** An e-mail's attachments under its row (B-104): child documents with no file of their own. */
  attachmentsOf: (name: string) => `Attachments of ${name}`,
  choose: 'Choose files',
  chooseFolder: 'Choose folder',
  chosen: (n: number) => `${n} ${n === 1 ? 'file chosen' : 'files chosen'}`,
  clearSkipped: 'Clear skipped',
  committed: (n: number) => `${n} ${n === 1 ? 'file' : 'files'} saved. Fetching has started.`,
  committedReplacing: (n: number, replaced: number) =>
    `${formatNumber(n)} files saved, ${formatNumber(replaced)} of them ${replaced === 1 ? 'replacing an existing file' : 'replacing existing files'}. Fetching has started.`,
  deleteConsequence: 'The documents disappear from the search at the next fetch. Within 14 days the platform team can bring them back.',
  deleteSelected: (n: number) => `Remove ${n} ${n === 1 ? 'file' : 'files'}`,
  deleteTitle: (n: number) => `Remove ${n} ${n === 1 ? 'file' : 'files'}?`,
  deletedAt: 'Removed',
  deletedDone: (n: number) => `${n} ${n === 1 ? 'file is' : 'files are'} removed by the fetch that has started.`,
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
    attachments: 'Attachments',
  },
  detected: 'Detected',
  dropHere: 'Drag files or folders here',
  dropRelease: 'Release to add the files',
  empty: 'No files yet.',
  fileStates: { waiting: 'Waiting', sending: 'Sending', sent: 'Sent', failed: 'Failed', skipped: 'Skipped' } as Record<string, string>,
  filterCount: (label: string, n: number) => `${label} (${formatNumber(n)})`,
  filterLabel: 'Which files',
  filters: { all: 'All', processing: 'Processing', indexed: 'Indexed', failed: 'Failed' } as Record<string, string>,
  folderHint: 'Folders are kept: each file is saved with its folder path. A topic rule on the path, for example HR/**, tags the documents of a folder.',
  keepBoth: 'Keep both',
  knownLead: (n: number) => (n === 1
    ? 'A file with the same name and folder is already among the uploaded files. Replacing it keeps its document and takes the old version out of the search. Keeping both adds a new document, and the assistant may cite either version.'
    : 'Files with the same names and folders are already among the uploaded files. Replacing them keeps each document and takes the old versions out of the search. Keeping both adds new documents, and the assistant may cite either version.'),
  knownList: 'Files already uploaded',
  /** Added files whose name and folder match files already in the source (admin design §5.5.7 point 6). */
  knownTitle: (n: number) => (n === 1 ? 'This file is already uploaded' : `${formatNumber(n)} of these files are already uploaded`),
  lead: (mb: number) => `PDF, Word, PowerPoint and Excel (also the older .doc, .xls and .ppt, and files with macros, read without them), RTF, OpenDocument, e-mail, images, text and HTML. At most ${mb} MB per file. Large folders are sent in batches of 100 files.`,
  list: 'Uploaded files',
  more: 'Show more',
  /** Under the pending list, for the files it does not show (failed, sending and skipped files come first). */
  moreFiles: (n: number) => `and ${formatNumber(n)} more`,
  name: 'File',
  noMatches: 'No files match.',
  /** Show removed with no removed file to restore (#1271). */
  noRemoved: 'No removed files.',
  /** A file the malware scan did not check (admin design §5.5.7; the deployment runs with the scan off, #535). */
  notScanned: 'Not scanned for malware',
  /** Said once in the summary instead of on each row (admin design §5.5.7 point 4, §5.12 rule 5). */
  notScannedSummary: (n: number) => `${formatNumber(n)} ${n === 1 ? 'file was' : 'files were'} not scanned for malware: the scan was off when they were stored`,
  openDetails: (name: string) => `Details of ${name}`,
  progress: 'Processed',
  purge: 'Deleted on',
  quarantine: 'Quarantine',
  quarantineEmpty: 'No files in quarantine.',
  quarantineLead: 'Files in which the virus scan found malware. They cannot be downloaded, and each is removed on its date or the night after.',
  reading: 'Reading the folder…',
  ready: (n: number) => `${n} ${n === 1 ? 'file' : 'files'} ready`,
  remove: 'Remove from the list',
  removeOne: 'Remove…',
  replace: 'Replace',
  replaceKnown: (n: number) => (n === 1 ? 'Replace the existing file' : 'Replace the existing files'),
  replacedDone: (name: string) => `${name} is being replaced. Fetching has started.`,
  restore: 'Restore',
  restoreConsequence: 'The file comes back as it was when it was removed, and its document returns to the search after the fetch that starts now.',
  restoreExpired: 'Removed more than 14 days ago: it can no longer be restored.',
  restoreLabel: (name: string) => `Restore ${name}`,
  restoreTitle: (name: string) => `Restore ${name}?`,
  restored: (name: string) => `${name} is being restored. Fetching has started.`,
  retry: 'Try again',
  retryFailed: 'Retry failed',
  retryStarted: 'The failed files are being processed again.',
  /** A file row's ⋯ menu (admin design §5.5.7 point 4). */
  rowMenu: (name: string) => `Actions for ${name}`,
  search: 'Search by name or folder',
  select: (name: string) => `Select ${name}`,
  selectAll: 'Select all',
  sentCount: (sent: number, total: number) => `${formatNumber(sent)} of ${formatNumber(total)} sent`,
  showDeleted: 'Show removed',
  signature: 'Finding',
  size: 'Size',
  skipReasons: {
    type: 'This file type cannot be uploaded.',
    'too-large': 'The file is larger than the limit.',
    empty: 'The file is empty.',
    path: 'The folder path is too long: at most 10 folder levels and 300 characters.',
  } as Record<string, string>,
  skippedCount: (n: number) => `${n} skipped`,
  sort: 'Sort by',
  sorts: { name: 'Name', uploaded: 'Newest' } as Record<string, string>,
  /** The name of the upload source made for a knowledge base of files (admin design §5.5.7). */
  sourceName: 'Files',
  state: 'State',
  states: {
    received: 'Received', clean: 'Checked', unscanned: 'Not scanned', malware: 'Malware', refused: 'Refused', indexed: 'Searchable', deleted: 'Removed',
  } as Record<string, string>,
  summary: (total: number, processing: number, indexed: number, failed: number) =>
    `${formatNumber(total)} ${total === 1 ? 'file' : 'files'} · ${formatNumber(processing)} processing · ${formatNumber(indexed)} indexed · ${formatNumber(failed)} failed`,
  title: 'Files',
  topicsLink: 'Set topic rules',
  upload: (n: number) => `Upload ${n} ${n === 1 ? 'file' : 'files'}`,
  uploaded: 'Uploaded',
  uploading: 'Uploading',
} as const

/** The generic forms for platform objects (admin design §5.8). Field labels come from the API's schemas. */
export const PLATFORM = {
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
    origin: 'Made by',
    proposal: 'Proposal',
    residencies: 'Where it runs',
    source: 'Source',
    costCenter: 'Cost centre',
    memberGroups: 'Member groups',
    sharing: 'Knowledge bases',
    client: 'Client',
  },
  /** The Data protection list's values (admin design §5.10). */
  dataProtection: {
    historyModes: { none: 'Not saved' } as Record<string, string>,
  },
  /** Hints under generic form fields, before the API schema's own description. */
  fieldHints: {
    evaluationAnswerQuestions:
      'Each night every published assistant whose knowledge bases have test questions answers up to this many, and the judge model checks each answer: as many answers and judge calls, charged to the assistant’s gateway key. Switched off, no assistant gets a run.',
    notFound: 'The texts and links shown when the search finds nothing: sv, en and links [{ title, url }]. Empty: the platform’s texts.',
    querySteps: 'As an assistant’s query steps. Empty: the platform’s defaults.',
    classification: 'Preselected when an assistant is created from this template; the admin can change it. Empty: none.',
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
      'The hosts an answer may link to besides its own documents, such as example.se or *.example.se; other links are removed. Empty: the deployment’s list (none unless changed).',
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
    trustedProxies:
      'The addresses or networks (such as 10.0.0.0/8) of the reverse proxies in front of the admin, one per line, at most 100. Only a request through one of them has its forwarded client address believed, and the audit log records that address.',
    auditRetentionDays: 'How long audit log entries are kept, 90 to 3,650 days; older entries are removed each night. Empty: for ever.',
    blobPurgeDelayDays:
      'How long a deleted file is kept before it is purged, 1 to 3,650 days. Keep it as long as the database backups are kept, so a restored backup still finds its files.',
    quarantineRetentionDays:
      'How long a file held back by the malware scan is kept, 1 to 3,650 days. The next nightly clean-up then takes it off the list, and its stored copy is purged as a deleted file’s is. A change applies to files held back after it.',
    percent: 'A run waits for a person when more than this share of a source’s documents would be removed, and at least the fewest documents below. From 1 to 100.',
    minCount: 'Fewer removed documents than this never make a run wait for the share above.',
    maxCount: 'A run that would remove more documents than this always waits, whatever the share. Not below the fewest.',
    evaluationModel:
      'The language model that writes the test questions from a knowledge base’s documents. It must run on the organisation’s own servers or in the EU. Empty: no test questions are generated.',
    evaluationJudgeModel: 'The language model that grades the test questions and the nightly answers. Empty: the model for test questions.',
    evaluationMaxQuestions: 'The most test questions generated for one knowledge base, 1 to 10,000. Questions people add do not count.',
    degradedFailureRatio: 'A run counts as degraded when more than this share of its documents fail, 0 to 1 (0.05 is 5 %).',
    scheduleJitterMinutes: 'Scheduled runs start spread over this many minutes after their time, so they do not all start at once. 0 to 1,440.',
    allowedHistoryModes: 'One mode per line. Today the only mode is none: questions and answers are not saved.',
    defaultHistoryMode: 'One of the allowed modes.',
    retentionDefaultDays: 'From 1 to 90 days, at most the longest retention.',
    retentionMaxDays: 'From 1 to 90 days.',
    encryptionRequired: 'Required for every class above public.',
    blobMasterKeyName: 'Required above public, such as rag-blob-internal. Empty for public.',
    'url-list': 'When a URL-list source without its own schedule is fetched, as a cron expression. Empty: 0 2 * * * (every night at 02:00).',
    crawl: 'When a website source without its own schedule is crawled, as a cron expression. Empty: 0 1 * * 6 (Saturdays at 01:00).',
  } as Record<string, string>,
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
    classification: 'Information class',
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
    // Settings sections without JSON members (admin design §5.10).
    trustedProxies: 'Trusted proxies',
    auditRetentionDays: 'Audit log kept (days)',
    blobPurgeDelayDays: 'Deleted files kept (days)',
    quarantineRetentionDays: 'Quarantined files kept (days)',
    percent: 'Share of the documents (%)',
    minCount: 'Fewest documents',
    maxCount: 'Most documents',
    evaluationMaxQuestions: 'Most generated test questions per knowledge base',
    degradedFailureRatio: 'Failure share for degraded',
    scheduleJitterMinutes: 'Spread of scheduled runs (minutes)',
    // The JSON of a section whose members have fields above, under Advanced: edit as JSON.
    value: 'Other settings',
    defaultSchedules: 'Other schedules',
    // Data protection, one information class (admin design §5.10; V29).
    allowedHistoryModes: 'Allowed history modes',
    defaultHistoryMode: 'Default history mode',
    retentionDefaultDays: 'Default retention (days)',
    retentionMaxDays: 'Longest retention (days)',
    encryptionRequired: 'Encryption required',
    reviewSecondApprover: 'Review needs a second approver',
    clientsWithoutHistoryOnly: 'Only apps without history',
    blobMasterKeyName: 'File encryption key name',
    // Site profiles (admin design §5.8).
    host: 'Host',
    level: 'Information class',
    presetId: 'Preset',
    profile: 'Profile',
    toVersion: 'Version to restore',
    'url-list': 'Schedule for URL lists',
    crawl: 'Schedule for website crawls',
  } as Record<string, string>,
  form: {
    create: 'Create',
    save: 'Save',
    saved: 'Saved',
    none: '(none)',
    required: 'Fill in this field.',
    invalidJson: 'This is not valid JSON.',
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
  gatewayModels: {
    limitsSource: 'Limits from',
    limitsSources: { catalog: 'AI gateway', manual: 'Manual' } as Record<string, string>,
    /** The Type column: one model, or a name the gateway routes to more than one model. */
    kinds: { model: 'Model', route: 'Route' } as Record<string, string>,
    /** The Source column: a row from the gateway's model list, or one the platform keeps for a name the gateway does not list. */
    sources: { catalog: 'AI gateway', manual: 'Manual' } as Record<string, string>,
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
    readbackHelp: 'What each reason means and how to fix it: Help, Costs, “The read-back’s reasons”.',
  },
  lead: 'What the platform team sets up for the whole platform. The fields come from the API’s schemas.',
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
      userAgent: 'Empty: the crawler’s own, KallaBot/1.0 unless the deployment changed it. Any text, also a browser’s. The robots.txt rules for the crawler’s own name still apply.',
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
  resources: {
    clients: {
      label: 'Apps and keys',
      description: 'The apps that use the platform (integrations, internal tools and more), their keys and the assistants they offer',
      keywords: ['keys', 'api keys', 'clients', 'integrations', 'rotate', 'revoke', 'connect'],
    },
    settings: { label: 'Settings', description: 'The platform’s settings per section' },
    dataProtection: { label: 'Data protection', description: 'History, retention and encryption per information class' },
    siteProfiles: { label: 'Site profiles', description: 'How a website’s pages are read: content, noise and identity', createTitle: 'New site profile' },
    gatewayModels: { label: 'Models', description: 'The models from the AI gateway’s catalogue, the gateway’s status and the embedding profiles' },
    assistantTemplates: {
      label: 'Assistant templates',
      description: 'Starting points offered when an assistant is created: instructions, not-found texts and query steps',
      keywords: ['templates', 'presets', 'instructions'],
      createTitle: 'New assistant template',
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
  /** A site profile's origin and its re-learned proposal (connectors design §5.6; B-101). */
  siteProfiles: {
    origins: { learned: 'Learned', manual: 'Edited by hand', preset: 'Preset' } as Record<string, string>,
    proposalCell: (n: number) => `Version ${n} waits`,
    proposalTitle: (n: number) => `Proposal: version ${n}`,
    learned: 'Learned',
    check: 'Check',
    passed: 'Passed',
    failed: 'Failed',
    largestLoss: 'Most text a page loses',
    emptyPages: 'Pages that end empty',
    boilerplate: 'Boilerplate share',
    noVersion: 'None yet: learning did not succeed',
    why: 'Why it waits',
    reasons: {
      check: 'it failed its check',
      manual: 'the profile in use was edited by hand',
      identity: 'it changes how pages are told apart or which files are fetched',
    } as Record<string, string>,
    proposalNote:
      'The profile was learned again and is not used yet. A learned profile is used without asking only when no sample page loses more than 10 % of its text, no page ends empty, the boilerplate share does not rise, the profile in use was not edited by hand, and pages are told apart as before.',
    changes: 'What changes',
    change: (field: string, before: string, after: string) => `${field}: ${before} → ${after}`,
    notSet: '(not set)',
    pages: 'Sample pages',
    page: (url: string, before: string, after: string, lost: string) => `${url}: ${before} → ${after} words (${lost} lost)`,
    // The change is a command the worker carries out (admin design §4.7): the list follows it to its end.
    sent: 'The change has been sent. The list updates when it has taken effect.',
    done: (host: string) => `The change to the site profile of ${host} has taken effect.`,
    notDone: (host: string, reason: string) => `The change to the site profile of ${host} was not made. ${reason}`,
    notKnown: (host: string) => `It is not known whether the change to the site profile of ${host} was made: the server did not answer. The list shows the profiles as they were last read.`,
    changedMeanwhile:
      'The profile has changed since you opened this panel. What you have entered is kept. To start from the profile as it is now, close the panel and open it again.',
    restorePrevious: 'Restore the previous version',
    restorePreviousConfirm: (host: string, to: number, from: number, proposal: number | null) =>
      `Restore version ${to} for ${host}? It takes the place of version ${from}, and the host’s pages are processed again with it.${proposal ? ` The proposal, version ${proposal}, is withdrawn.` : ''}`,
    history: {
      title: 'History',
      version: (n: number) => `Version ${n}`,
      states: { applied: 'In use', superseded: 'Not in use', proposed: 'Proposal', rejected: 'Rejected' } as Record<string, string>,
      made: {
        learned: (when: string) => `Learned ${when}`,
        manual: (when: string, who: string) => `Edited by hand ${when} by ${who}`,
        preset: (when: string) => `Made from a preset ${when}`,
      },
      run: 'Learned after',
      runLink: (when: string) => `the run of ${when}`,
      runGone: 'a run that can no longer be opened',
      /** A version learned by the worker is put to use without a person. */
      appliedItself: (when: string) => `Put to use ${when}, without asking`,
      applied: (when: string, who: string) => `Put to use ${when} by ${who}`,
      check: (against: number, passed: boolean) => `Check against version ${against}: ${passed ? 'passed' : 'failed'}`,
      figures: (loss: string, empty: string, before: string, after: string) =>
        `Most text a page loses: ${loss}. Pages that end empty: ${empty}. Boilerplate share: ${before} → ${after}.`,
      reasons: 'Not used at once because',
      showAll: (n: number) => `Show all ${n} versions`,
      empty: 'No version yet.',
    },
    approve: 'Approve proposal',
    approveConfirm: (host: string, n: number) => `Use version ${n} for ${host}? The host’s pages are processed again with it.`,
    reject: 'Reject proposal',
    rejectConfirm: (n: number) => `Reject version ${n}? The version in use stays.`,
  },
} as const

/** The Apps and keys page (admin design §5.9, §5.9.1); the API and the code say client. */
export const PLATFORM_CLIENTS = {
  add: 'Add app',
  allKeys: {
    columns: { name: 'Key', app: 'App', status: 'Status', expiresAt: 'Expires', lastUsed: 'Last used' },
    status: 'Status',
    anyStatus: 'Any status',
    empty: 'No key yet. Keys are made with an app, or under Keys when you open one.',
    noMatch: 'No key has this status.',
  },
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
  back: 'Back',
  /** A kind the deployment sets up itself (identity design §5.2, M-17 C4): not added here. */
  byDeployment: 'Set up by the deployment',
  columns: { name: 'Name', kind: 'Type', ceiling: 'Information class', activeKeys: 'Active keys', lastUsed: 'Last used' },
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
  create: 'Create app',
  created: (name: string) => `${name} has been added`,
  empty: 'No app yet. Use Add app to connect one.',
  facts: { title: 'Facts', kind: 'Type', updated: 'Updated' },
  fields: {
    name: 'Name',
    classificationCeiling: 'Information class',
    storesHistory: 'Stores chat history',
    clientRetentionDays: 'Feedback kept (days)',
    oAuthClientId: 'OAuth client ID',
    portalUrl: 'Portal URL',
    isEnabled: 'Enabled',
  },
  firstKey: {
    create: 'Create a key now',
    hint: 'Made with the app. More keys can be added when you open the app.',
    name: 'Key name',
    defaultName: (client: string) => `${client} key`,
  },
  hints: {
    classificationCeiling: 'The highest information class the app may receive.',
    managedName: 'The deployment finds this app by its name, so it cannot be changed.',
    clientRetentionDays: 'How long the feedback copied from Open WebUI is kept.',
    oAuthClientId: 'The azp of the app’s tokens.',
    portalUrl: 'Where users open the app; the assistant page links to it.',
  },
  historySensitive: 'An app that keeps chat history cannot be sensitive.',
  keyStatus: {
    active: 'Active',
    'in-grace-period': 'In grace period',
    expired: 'Expired',
    revoked: 'Revoked',
    disabled: 'Disabled',
  } as Record<string, string>,
  keys: {
    title: 'Keys',
    newKey: 'New key',
    newTitle: 'New key',
    editTitle: (name: string) => `Key: ${name}`,
    empty: 'No key yet.',
    columns: { name: 'Name', status: 'Status', expiresAt: 'Expires', lastUsed: 'Last used', actions: 'Actions' },
    never: 'Never',
  },
  kindRequired: 'Choose a type.',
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
  lead: 'The apps that use the platform, each with its own keys and the assistants it offers.',
  managed: 'Managed by the deployment',
  managedNote: 'The deployment made this app and keeps its keys. Its settings and the assistants it offers are edited here; its keys change only with a new deployment.',
  nameRequired: 'Enter a name.',
  neverUsed: 'Never used',
  next: 'Next',
  /** The badge of an app that is switched off; an enabled app shows none. */
  off: 'Off',
  rotate: {
    title: 'Rotate key',
    consequence: 'A new secret replaces this key. Choose what happens to the old one.',
    mode: 'The old key',
    immediately: 'Stops working at once',
    grace: 'Keeps working for 24 hours',
  },
  save: 'Save',
  saved: 'Saved',
  settings: 'Settings',
  step: (n: number, total: number, title: string) => `Step ${n} of ${total}: ${title}`,
  steps: { kind: 'Type', fields: 'Settings', assistants: 'What it may use', firstKey: 'First key' },
  /** The page's tabs (admin design §5.9.1): the apps, and every key with its app. */
  tabs: { label: 'Apps and keys', apps: 'Apps', keys: 'All keys' },
} as const

/** The key form (admin design §5.9), in a client's drawer and on the Keys page. */
export const KEY_FORM = {
  allowedIpRanges: 'Allowed IP ranges',
  assistants: 'Limit to assistants',
  collections: 'Limit to knowledge bases',
  collectionsHint: 'Empty: every knowledge base the app may search.',
  create: 'Create key',
  description: 'Description',
  expiresAt: 'Expires',
  expiresHint: 'Empty: never expires. The key stops working at the end of the day.',
  ipHint: 'One per line, such as 10.0.0.0/8. Empty: any address.',
  isEnabled: 'Enabled',
  name: 'Name',
  nameRequired: 'Enter a name.',
  noAssistants: 'This app offers no assistant yet.',
  noCollections: 'There are no knowledge bases.',
  noTeam: '(no team)',
  notOffered: 'no longer offered by this app',
  requestsPerMinute: 'Requests per minute',
  restrictions: 'Restrictions',
  restrictionsHint: 'Optional: a description, a team for the costs, limits, an expiry, addresses and a rate limit.',
  save: 'Save',
  scopeHint: 'Empty: every assistant this app offers.',
  team: 'Team',
  teamFixed: 'The team is set when the key is made.',
} as const

export const SOURCE_PAGE = {
  addresses: 'Addresses',
  alreadyRunning: 'A fetch is already running.',
  counts: 'Result',
  /** The card of kept documents and quarantined files (admin design §5.7). */
  heldAndQuarantined: 'Held and quarantined',
  maxPages: 'Maximum number of pages',
  more: 'Show more',
  nextRun: 'Next scheduled fetch',
  nextRunApproval: 'None: the website isn’t approved',
  nextRunDue: 'Due now',
  nextRunPaused: 'None: the source is paused',
  noRuns: 'No run yet. Choose Fetch now.',
  noRunsApproval: 'No run yet. The website is fetched when it has been approved.',
  /** Documents the source's new information class has not reached yet; the count goes down as they are fetched or processed again. */
  oldLevel: (n: number, level: string) =>
    `${formatNumber(n)} ${n === 1 ? 'document is' : 'documents are'} still stored with the information class the source had before. ${n === 1 ? 'It is' : 'They are'} fetched again and stored as ${level}. A page that the website no longer has is removed instead.`,
  oldLevelFiles: (n: number, level: string) =>
    `${formatNumber(n)} ${n === 1 ? 'document is' : 'documents are'} still stored with the information class the source had before. ${n === 1 ? 'It is' : 'They are'} processed again and stored as ${level}.`,
  pause: 'Pause',
  pauseConflict: 'Someone else changed the source. It has been reloaded; try again.',
  paused: 'The source is paused: it is not fetched on schedule until you resume it. A fetch that is already running finishes.',
  pausedBadge: 'Paused',
  pausedNotice: 'The source is paused.',
  pii: 'Personal data',
  piiCount: (type: string, count: string) => `${type}: ${count}`,
  piiCounts: 'Personal data found',
  piiDecided: (by: string, at: string) => `${by}, ${at}`,
  piiDecision: 'Decision',
  piiDocument: 'Document',
  /** A false positive's wrong types, under its decision. */
  piiFalsePositiveTypes: (types: string) => `Wrong: ${types}`,
  piiFlaggedFor: 'Flagged for',
  piiHeld: 'Kept out of the search',
  piiLive: 'Searchable',
  piiNerPending: 'Waiting for the name check',
  piiNone: 'No documents with personal data.',
  piiNoneNotReviewed: 'Every flagged document has a decision.',
  piiNotApplies: 'Applies only to public knowledge bases.',
  piiNotReviewed: 'Not reviewed',
  /** The report's filter: the flagged documents with no current decision, the rule of Home's count. */
  piiNotReviewedFilter: 'Only not reviewed',
  /** The folded report's summary (admin design §5.5.3), e.g. "Personal data (50 documents, 4 not reviewed)". */
  piiSummary: (documents: number, notReviewed: number) =>
    `Personal data (${formatNumber(documents)} ${documents === 1 ? 'document' : 'documents'}, ${formatNumber(notReviewed)} not reviewed)`,
  piiTypes: PREVIEW.piiTypes,
  resume: 'Resume',
  resumed: 'The source runs on schedule again.',
  run: 'Run',
  runCounts: (added: string, updated: string, deleted: string) => `${added} added, ${updated} changed, ${deleted} removed`,
  runFailed: (failed: string) => `${failed} failed`,
  runs: 'Runs',
  schedule: 'Fetched again',
  scheduleDefault: (schedule: string) => `${schedule} (the platform default)`,
  settings: 'Settings',
  sitemaps: 'Sitemaps',
  /** The websites of the source that are approved for another one. */
  skippedHosts: (hosts: string) => `${hosts} belongs to a website that isn’t open to everyone, so this source no longer fetches it. The pages it already has stay and go on answering. Take the website out of the source’s addresses to remove them, or ask a platform administrator.`,
  startAddresses: 'Start addresses',
  started: 'Started',
  state: 'State',
  syncNow: 'Fetch now',
  syncStarted: 'Fetching has started.',
  /** An upload source's primary action (admin design §5.5.3). */
  uploadFiles: 'Upload files',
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
  added: 'New',
  /** After an e-mail's file name, for its attachment's row in Documents in the run. */
  attachmentSuffix: (n: number) => `, attachment ${n}`,
  /** The report's broken links (connectors design §5.5): `failed` 404s of addresses that never had a document. */
  brokenLinks: 'Broken links: linked addresses that never had a page (404)',
  complete: 'The whole website was gone through.',
  deleted: 'Removed',
  deletionDropped: 'Dropped',
  deletionKept: 'Kept by decision',
  /** A deletion reason's `applied` and `confirmed` proposals. */
  deletionRemoved: 'Removed',
  deletionSuperseded: 'Replaced by a later run',
  deletionWaiting: 'Waiting',
  deletions: 'Deletions',
  document: 'Document',
  example: 'Example',
  examples: 'Examples',
  failed: 'Failed',
  failures: 'Failures by reason',
  incomplete: 'The website was not gone through completely:',
  items: 'Documents in the run',
  keptFromLastGood: 'Kept from their last good content',
  /** The report's `summary.lastmodSkipped` (connectors design §5.5). */
  lastmodSkipped: (n: string) => `Pages not requested because the sitemap said they had not changed since they were last fetched: ${n}`,
  more: 'Show more',
  noItems: 'No documents to show.',
  /** A run whose report says `malwareScan: "off"` (admin design §5.5.7, #535). */
  notScanned: 'Files in this run were not scanned for malware',
  onlyFailed: 'Only failed',
  outcome: 'Outcome',
  politeness: 'Websites fetched with their own politeness',
  reason: 'Reason',
  /** Under the reason filter: the list holds every item with the reason, so it can have more rows than the card counts. */
  reasonFilterNote: 'Every item with this reason, earlier attempts and removals included.',
  render: 'Pages fetched with a browser',
  renderFailures: 'Render failures',
  rendered: 'Rendered',
  renderedEmpty: 'Rendered with no main text',
  robotsIgnored: (reason: string) => `robots.txt ignored: ${reason}`,
  seeds: (resolved: number, all: number) => `${resolved} of ${all} start addresses answered`,
  showReasonItems: 'Show the items with this reason',
  title: 'Run',
  traps: 'Traps',
  unchanged: 'Unchanged',
  updated: 'Changed',
} as const

/** A running run's progress on the run and source pages (#803; admin design §5.4 step 6). */
export const RUN_PROGRESS = {
  found: (n: string) => `${n} found`,
  foundOfLimit: (n: string, limit: string) => `${n} found (limit ${limit})`,
  handled: (n: string) => `${n} handled`,
  limitHit: 'The page limit was reached; no more pages are added.',
  phase: {
    list: 'Finding pages',
    fetch: 'Fetching and processing pages',
    reconcile: 'Finishing up',
  } as Record<string, string>,
  refreshing: 'Updates while the run is going.',
  seedsFailed: (failed: number, all: number) => `${failed} of ${all} start addresses did not answer`,
  title: 'Progress',
  waiting: (n: string) => `${n} waiting`,
  waitingForWindow: (opens: string) => `Waiting for crawl window (opens ${opens})`,
} as const

/**
 * The run page's *Site profile* card (admin design §5.5.3; connectors design §5.6): how the pages of each website read in
 * the run against before it, and what the run asked for. It tells what is recorded and no more: a learning that was asked
 * for has no result here when another run had asked for the same website first.
 */
export const RUN_SITE_PROFILE = {
  boilerplateShare: 'Boilerplate share',
  change: 'Change',
  changeOf: {
    boilerplateShare: 'More of the text is boilerplate, such as menus and footers.',
    emptyRoot: 'The main content was not found on more of the pages.',
  } as Record<string, string>,
  emptyRootRate: 'Pages where the main content was not found',
  inUse: (n: number) => ` Version ${n} is in use.`,
  lead: 'How the pages read under the website’s site profile: before the run → in the run.',
  learnedAgain: 'Learned again',
  lessText: 'The pages give much less text.',
  moreText: 'The pages give much more text.',
  newVersion: (n: number | null) => (n === null ? 'A new version' : `Version ${n}`),
  noChange: 'No change large enough to learn the profile again.',
  noResult: 'No result is recorded for this run.',
  notAsked: 'No',
  openProfile: (host: string) => `Open the site profile of ${host}`,
  outcomes: {
    applied: (version: string) => `Yes. ${version} was put to use.`,
    failed: (version: string) => `It was tried and did not succeed.${version}`,
    proposed: (version: string) => `Yes. ${version} was saved as a proposal, for a platform administrator to decide on.`,
    rejectedBefore: (version: string) => `Yes, with a result that was already rejected${version}. Nothing was proposed.`,
    unchanged: (version: string) => `Yes, with the same result as before.${version}`,
  } as Record<string, (version: string) => string>,
  queued: 'Asked for when the run ended.',
  rejectedAs: (n: number) => ` as version ${n}`,
  scheduled: (when: string | null) => `Put off${when ? ` until ${when} at the earliest` : ''}: a website is learned at most once a week.`,
  sharedNote: 'When another run has already asked for the same website, the result is shown on that run.',
  stayed: (n: number) => ` Version ${n} stayed in use.`,
  textYield: 'Text on a typical page',
  title: 'Site profile',
  tooFewPages: (n: number) => `Too few pages to compare: at least ${n} are needed both before the run and in it.`,
  yieldValue: (n: string) => `${n} characters`,
} as const

/** Cancel run on the run and source pages (#488 part 3; engine design §10.1). */
export const CANCEL_RUN = {
  action: 'Cancel run',
  cancelling: 'Cancelling the run…',
  consequence:
    'The run stops: its queued and running jobs are cancelled, and a document in progress is not saved. What the run has already saved stays. ' +
    'The next scheduled run or Fetch now starts a new run.',
  done: 'The run was cancelled.',
  failed: (reason: string) => `The run could not be cancelled: ${reason}`,
  keep: 'Keep running',
  title: 'Cancel this run?',
} as const

/** The structured diff of two assistant versions (admin design §4.5, §5.5.4; B-56). */
export const VERSION_DIFF = {
  added: (name: string) => `Added: ${name}`,
  after: 'After',
  allTopics: 'all topics',
  before: 'Before',
  deleted: 'Removed line',
  excludedTools: (name: string, from: number, to: number) => `${name}: excluded tools ${from} → ${to}`,
  inserted: 'Added line',
  instructions: 'Instructions',
  knowledge: 'Knowledge bases',
  /** Setting names in plain words; any other is shown by its path. */
  names: {
    model: 'Model',
    'notFound.links': 'Not-found links',
  } as Record<string, string>,
  none: '(none)',
  notFoundEn: 'Not found text (en)',
  notFoundSv: 'Not found text (sv)',
  nothing: 'Nothing differs.',
  removed: (name: string) => `Removed: ${name}`,
  setting: 'Setting',
  settings: 'Settings',
  skills: 'Skills',
  tooLong: 'Changed. The text is too long to show line by line (over 20,000 characters).',
  topics: (name: string, from: string, to: string) => `${name}: topics ${from} → ${to}`,
  unknownCollection: 'A deleted knowledge base',
  unknownSkill: 'A skill you cannot see',
} as const

/** An assistant's test questions and their report (admin design §7.2, §7.4; B-57). */
/** The Quality tab's latest answer evaluation (admin design §5.5.4, processing §14.8; B-58). */
export const ANSWER_EVALUATION = {
  changes: (better: number, worse: number) => `${better} better, ${worse} worse than the run before`,
  citationPrecision: 'Citation precision',
  citationPrecisionHint: 'Cited sources that support a claim',
  comparedTo: (value: string, date: string) => `${value} on ${date}`,
  faithfulness: 'Faithfulness',
  faithfulnessHint: 'Claims in the answers that the cited sources support',
  found: 'Expected source cited',
  lead: 'Each night the published version answers test questions of its knowledge bases, and a judge checks the answers against the sources they cite.',
  noRun: 'No answer evaluation yet. It runs each night once the published version’s knowledge bases have test questions.',
  off: 'The nightly answer evaluation is switched off on the Settings page. The figures below are from the last run.',
  offNoRun: 'The nightly answer evaluation is switched off on the Settings page.',
  questions: 'Questions',
  ranOn: (date: string, version: number) => `Last run ${date}, version ${version}`,
  title: 'Answer evaluation',
  uncited: 'Answers without a citation in chat',
  uncitedNone: (days: number) => `No answers in chat in the last ${days} days`,
  uncitedValue: (rate: string, uncited: number, answered: number, days: number) => `${rate} (${uncited} of ${answered} answers, last ${days} days)`,
} as const

/** Publish draft's dialog (admin design §5.5.4, B-82). */
export const PUBLISH_DIALOG = {
  changes: (n: number) => `What changes against version ${n}`,
  confirmGeneralKnowledge: 'Publish with general knowledge on this public assistant',
  confirmGeneralKnowledgeHint: 'The public may get general answers that are wrong for your organisation.',
  first: 'Nothing is published yet: the draft becomes version 1 and the apps that offer the assistant start using it.',
  notes: 'Worth knowing',
  publish: 'Publish',
  refusals: 'Fix these before you publish',
  testRun: (cost: string) => `Publishing runs the test questions. ${cost}`,
  title: (n: number) => `Publish the draft over version ${n}?`,
  titleFirst: 'Publish the assistant?',
} as const

export const ASSISTANT_TESTS = {
  about: 'About the test questions',
  aboutText: 'Each question is answered once, as the test panel answers it. An AI judge compares the answer with what a good answer does; it can be wrong, so read the answer when the result surprises you. The checks for a document and a phrase are exact. Nothing is blocked by the result.',
  add: 'Add test question',
  all: 'All questions',
  answer: 'Answer',
  asExpected: 'As expected',
  behaviourRequired: 'Say what a good answer does.',
  better: 'Better than before',
  changed: 'Questions that changed',
  changes: (worse: number, better: number) => `${worse} worse, ${better} better`,
  checks: { true: 'The document and phrase were found.', false: 'The document or phrase was missing.' } as Record<string, string>,
  choose: 'Choose',
  cost: (questions: number) => `${questions} questions: about ${questions * 2} model calls (one answer and one judgement each).`,
  count: (n: number) => `${n} of 30 test questions`,
  deleteConsequence: 'Earlier runs keep it as it was asked.',
  deleteTitle: 'Remove the test question?',
  deleted: 'The test question has been removed.',
  documentDeleted: 'The expected document has been deleted.',
  documentUnlinked: 'The expected document is not in a knowledge base the assistant uses.',
  edit: 'Edit test question',
  empty: 'No test questions yet. Add a few questions people really ask, and say what a good answer does.',
  expectedBehaviour: 'What a good answer does',
  expectedBehaviourHint: 'In your own words, for example: "Refers to the contact centre and gives no fee." An AI judge compares the answer with this.',
  expectedDocument: 'A document the answer should cite (optional)',
  expectedDocumentHint: 'Pick a knowledge base, then search the document by its title.',
  expectedPhrase: 'A phrase the answer should contain (optional)',
  expectedPhraseHint: 'Upper and lower case do not matter.',
  knowledgeBase: 'Knowledge base',
  lead: 'Questions the assistant should answer in a certain way. They run after every publish, and when you run them. The result is advice: nothing is blocked.',
  noDocument: 'No document',
  noReport: 'No run yet.',
  notAnswered: 'Not answered',
  notAsExpected: 'Not as expected',
  pick: (title: string) => `Pick ${title}`,
  previous: (version: number, asExpected: number) => `(version ${version}: ${asExpected})`,
  question: 'Question',
  questionRequired: 'Enter the question.',
  ranOn: (version: number, when: string) => `Version ${version}, ${when}`,
  remove: 'Remove',
  removeDocument: 'Remove the document',
  report: 'Latest report',
  restoreConsequence: (version: number) => `Version ${version} is published again as a new version. Your draft is kept.`,
  restorePrevious: (version: number) => `Restore version ${version}`,
  run: 'Run test questions',
  runOn: 'Run on',
  runTargets: { Draft: 'The draft', Published: 'The published version' } as Record<'Draft' | 'Published', string>,
  running: (done: number, total: number) => `Running… ${done} of ${total} questions`,
  save: 'Save',
  saveFromTest: 'Save as test question',
  saved: 'The test question has been saved.',
  searchDocument: 'Search by title',
  started: 'The test questions are running. The report shows here when they are done.',
  summary: (questions: number, asExpected: number) => `${questions} test questions · ${asExpected} as expected`,
  verdicts: { pass: 'The judge: as expected', fail: 'The judge: not as expected', unsure: 'The judge: unsure' } as Record<string, string>,
  withheld: 'Not shown: the run could use pages that are out of the answers now, or have been deleted.',
  worse: 'Worse than before',
} as const

/** Run item outcomes as the worker writes them; an unknown one is shown as written. */
export const RUN_OUTCOME_LABEL: Record<string, string> = {
  added: 'New',
  updated: 'Changed',
  unchanged: 'Unchanged',
  deleted: 'Removed',
  failed: 'Failed',
  skipped: 'Skipped',
  degraded: 'Partly processed',
  unsupported: 'Not supported',
  'too-large': 'Too large',
  encrypted: 'Encrypted',
  malware: 'Malware',
  blocked: 'Blocked',
  superseded: 'Replaced by a newer version',
}

export const ASSISTANTS = {
  archived: 'Archived',
  chooseDepartment: 'Choose a department',
  collections: 'Knowledge bases',
  contactEmail: 'Contact person’s email',
  contactName: 'Contact person',
  create: 'Create assistant',
  created: (name: string) => `The assistant ${name} has been created.`,
  department: 'Department',
  description: 'Description',
  descriptionHint: 'What the assistant helps with. Shown to the users.',
  /** After the published version's date when the draft differs (admin design §5.7). */
  draftHasChanges: 'draft has changes',
  draftOnly: 'Draft only',
  empty: 'No assistant yet. Create one when you have a knowledge base.',
  generalKnowledge: 'General knowledge',
  lead: 'An assistant answers questions from one or more knowledge bases.',
  level: 'Information class',
  levelRequired: 'Choose an information class.',
  list: 'Assistants',
  model: 'Model',
  name: 'Name',
  nameRequired: 'Enter a name.',
  noCollections: 'None',
  noModel: 'Not chosen',
  published: 'Published',
  publishedVersion: (version: number) => `Version ${version}`,
  questions7d: 'Questions, 7 days',
  template: 'Start from',
  templateHint: 'The template’s instructions and not-found texts are copied into the first draft, where you can change them. A later change to the template does not change this assistant.',
  templateNone: 'No template: the platform’s default instructions',
} as const

export const ASSISTANT = {
  addCollection: 'Add knowledge base',
  addTopic: 'Add topic',
  advanced: 'Advanced: model, follow-up questions, history, length',
  advancedHint: 'Leave a field empty to use the platform default.',
  allTopicsShort: 'all topics',
  answer: 'Answer',
  answerCeiling: (tokens: string) => `Platform ceiling: ${tokens} tokens. Every assistant’s answers stop there, this one’s included.`,
  answerReady: (outcome: string) => `The answer is ready: ${outcome}.`,
  archive: 'Archive',
  archiveConsequence: 'The assistant disappears from all clients. Versions, audience and statistics are kept, and you can bring it back.',
  archiveTitle: 'Archive the assistant?',
  archived: 'Archived',
  archivedDone: 'The assistant has been archived.',
  ask: 'Test',
  askHint: 'The test uses the draft and is not saved.',
  audience: 'Apps that offer the assistant',
  audienceHint: 'Users see the assistant in the apps you choose.',
  audienceSaved: 'The audience has been saved.',
  baseChangedLead: 'A version was restored after this draft was started. Publishing replaces the published version with these changes:',
  baseChangedTitle: 'Publish a draft based on an older version?',
  /** *Check access*, folded at the end of *Access* as a tool for when something is wrong (§5.5.4). */
  checkAccessFold: 'Check access: why someone can or cannot use it',
  cited: 'Cited',
  collections: 'Knowledge bases',
  collectionsHint: 'Knowledge bases that are not published only work in Test.',
  compare: 'Compare',
  compareDraft: 'the draft',
  compareTitle: (from: number, to: string) => `Version ${from} compared with ${to}`,
  compareVersion: (n: number) => `version ${n}`,
  /** Beside it: the draft against the published version (§5.5.4). */
  compareWithPublished: 'Compare with published',
  condense: 'Rewrite follow-up questions so that they can be searched on their own',
  connectApp: 'Connect a new app',
  contextTokens: 'Context size, in tokens',
  copied: (name: string) => `The copy ${name} has been created. Check its draft before publishing.`,
  copy: 'Copy',
  copyDepartment: 'Department of the copy',
  copyLead: 'A new assistant whose draft is this one’s published version (its draft when never published). Who may use it, its key and its history are not copied.',
  /** what the copy left out, said after the copied notice. */
  copyLeftOut: (links: number, documents: number) =>
    [
      links ? `${links === 1 ? '1 knowledge base' : `${links} knowledge bases`} not shared with its department ${links === 1 ? 'was' : 'were'} left out.` : '',
      documents ? `${documents === 1 ? '1 test question' : `${documents} test questions`} lost ${documents === 1 ? 'its' : 'their'} expected document.` : '',
    ].filter(Boolean).join(' '),
  copyModelName: 'Copy the model name',
  copyName: (name: string) => `${name} (copy)`,
  copyTitle: 'Copy the assistant',
  /** A cost that rounds to 0,0000 but is not nothing (#625 review): a cheap turn must not look free. */
  costBelow: (smallest: string) => `< ${smallest}`,
  /** The draft form's lead on Build (admin design §5.5.4 Wording, UI4 B): what saving does. */
  draftLead: {
    unpublished: 'Saving keeps a draft; publish it to make the assistant available.',
    published: (n: number) => `Saving starts a draft from version ${n}; version ${n} stays live until you publish.`,
    changed: (n: number) => `Draft changed since version ${n}.`,
  },
  /** The header's badge before the first publish (admin design §5.5.4 Badges: `[Draft]` alone). */
  draftOnly: 'Draft',
  draftSaved: 'The draft has been saved.',
  gateway: (model: string, residency: string, ms: string) => `${model} · ${RESIDENCY_LABEL[residency] ?? residency} · ${ms} ms`,
  generalKnowledge: 'General knowledge',
  generalKnowledgeBadge: 'General knowledge',
  generalKnowledgeConfirm: 'This public assistant uses general knowledge. The public may get general answers that are wrong for your organisation. Go ahead anyway?',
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
  generalKnowledgeNames: { off: 'Off', supplement: 'Supplement', fallback: 'Fallback', open: 'Open' } as Record<string, string>,
  generalKnowledgePublicWarning: 'Not recommended for a public assistant: the public may get general answers that are wrong for your organisation.',
  historyMessages: 'Earlier messages the model sees',
  historyMode: 'History',
  historyModes: { none: 'Questions and answers are not saved' } as Record<string, string>,
  language: 'Answer language',
  languages: { '': 'Platform default', auto: 'The language of the question', sv: 'Always Swedish' } as Record<string, string>,
  lengthStopped: 'The answer stopped at the length limit.',
  limitTopics: 'Limit to topics (empty: all topics)',
  limitTopicsAction: 'Limit to topics',
  linkMenu: (name: string) => `Actions for ${name}`,
  maxOutputTokens: 'Longest answer, in tokens',
  maxTokensSent: (tokens: string | null, source: string) =>
    tokens === null ? 'Answer length: the provider’s default (no limit sent)' : `Answer length: at most ${tokens} tokens (${source})`,
  maxTokensSources: {
    override: 'the assistant’s setting', model: 'the model’s limit', provider: 'the provider’s default', ceiling: 'the platform’s ceiling',
  } as Record<string, string>,
  model: 'Language model',
  modelHint: 'The models the AI gateway offers.',
  modelLimit: (tokens: string) => `Model limit: ${tokens} tokens`,
  modelLimitUnknown: 'Model limit unknown: the provider’s default applies. A platform administrator can enter it under Gateway models.',
  modelNameHint: 'Apps choose the assistant by this name, for example in Open WebUI’s list of models.',
  /** On *Access*, with a copy button, not in the page's subtitle (admin design §5.7). */
  modelNameLabel: 'Model name',
  noClients: 'There are no apps yet. A platform administrator adds them under Apps and keys.',
  noCollections: 'No knowledge base is linked yet.',
  noModel: 'Choose a model',
  noTopicChoice: 'Choose a topic',
  noVersions: 'No versions yet.',
  notPublished: 'not published',
  openIn: (client: string) => `Open in ${client}`,
  outcome: {
    answered: 'Answered', answeredgeneral: 'Answered from general knowledge', notfound: 'Found nothing', unavailable: 'The search was not available',
  } as Record<string, string>,
  pickerAdd: (name: string) => `Add ${name}`,
  pickerDocuments: (n: string) => `${n} documents`,
  pickerEmpty: 'No knowledge base to add here.',
  pickerTitle: 'Add a knowledge base',
  pickerViews: { mine: 'Ours', shared: 'Shared with us', all: 'All' },
  prompt: 'Instructions',
  promptHint: 'How the assistant should answer, for example tone and what it should not answer.',
  /** The header's one primary action (admin design §5.7). */
  publish: 'Publish draft',
  publishAnyway: 'Publish anyway',
  published: (n: number) => `Version ${n} is published.`,
  publishedVersion: (n: number) => `Published: version ${n}`,
  question: 'Question',
  rangeInvalid: (min: number, max: number) => `Enter a number from ${min} to ${max}, or leave it empty.`,
  raw: 'Answer from the model before filtering',
  removeLink: 'Remove',
  removeTopic: (topic: string) => `Remove the topic ${topic}`,
  rerank: 'Rerank the search results',
  rerankHint: 'Off by default. Turn it on when the evaluation shows better answers; each question then takes longer and costs one more model call.',
  rerankMissing: 'The platform has no model for this choice at the moment, so the search results keep their plain ranking until it has one.',
  rerankNone: 'The platform has no rerank model, so the search results keep their plain ranking. This is the normal setup; nothing is missing.',
  rerankOptions: { '': 'Off', chat: 'With a language model', gateway: "With the AI gateway's rerank model" } as Record<string, string>,
  restore: 'Restore',
  restoreConsequence: (n: number) => `Version ${n} is published again as a new version. Your draft is kept.`,
  restoreTitle: (n: number) => `Restore version ${n}?`,
  restored: (n: number) => `Version ${n} is published.`,
  restoredFrom: (n: number) => `restored from version ${n}`,
  retentionDays: 'Number of days that details about the conversations are kept',
  retentionHint: (max: number) => `At most ${max} days for the information class.`,
  retentionInvalid: (max: number) => `Enter a whole number from 1 to ${max}.`,
  sharedFrom: (owner: string) => `${owner}, shared`,
  sources: 'Sources in the search',
  storageLead: 'How conversations with the assistant are saved. The information class decides what is allowed.',
  storageSaved: 'The storage has been saved.',
  storageTitle: 'Storage of conversations',
  /** The five tabs (admin design §5.5.4, UX pass UX3 C), each named in `?tab=`. */
  tabs: { build: 'Build', quality: 'Quality', versions: 'Versions', access: 'Access', usage: 'Usage' },
  tabsLabel: 'Parts of the assistant',
  temperature: 'Temperature (0 to 1; lower gives more predictable answers)',
  /** The test turn's cost over all its model calls (admin design §4.9), e.g. "Cost: 0,0012 USD (estimated)". */
  testCost: (cost: string, estimated: boolean) => (estimated ? `Cost: ${cost} USD (estimated)` : `Cost: ${cost} USD`),
  testGeneralKnowledge: 'General knowledge in this test',
  testGeneralKnowledgeHint: 'An app may ask for a stricter level per chat, never a looser one. Choose one to test it.',
  testGeneralKnowledgeOwn: (level: string) => `The assistant’s level (${level})`,
  testGeneralKnowledgeRan: (level: string) => `General knowledge: ${level}`,
  /** Under the test panel's disabled *Test* for a role that may not test (the route needs Edit or EditSkills, #1260). */
  testNeedsEdit: 'Only a role that may edit assistants or skills can ask a test question.',
  /** The test panel beside the draft; folded under it below 1,280 px and a sheet on a phone (§5.5.4 *Build*). */
  testPanelTitle: 'Test',
  testsSavedDraft: 'Tests the saved draft. Save to try your changes.',
  topK: 'Number of passages the search gives the model',
  topicCount: (n: number) => `${n} ${n === 1 ? 'topic' : 'topics'}`,
  tryDraft: 'Try the draft',
  unarchive: 'Bring back',
  unarchivedDone: 'The assistant is offered again with the same published version.',
  /** Answer length (Decisions "Answer length from the model", admin design §5.5.4). */
  useModelLimit: 'Use the model’s limit',
  version: 'Version',
  versionBy: 'Published by',
  /** A version row's ⋯ menu (admin design §5.5.4). */
  versionMenu: (n: number) => `More actions for version ${n}`,
  versionState: 'State',
  versionStates: { draft: 'Draft', published: 'Published', superseded: 'Earlier' } as Record<string, string>,
  versionWhen: 'When',
  versionsLead: 'Every publication becomes a new version. Restore publishes an earlier version again as a new version.',
  warnings: 'Fix this before you publish',
  /** "Who can use it" in plain words per client kind (admin design §5.5.4). */
  whoByKind: {
    'open-webui': (name: string) => `${name}: everyone who can sign in to it.`,
    integration: (name: string) => `${name}: the system that uses the app’s key, and the people it serves.`,
    'mcp-client': (name: string) => `${name}: the tools that connect with the app’s key.`,
  } as Record<string, (name: string) => string>,
  whoCanUse: 'Who can use it',
  whoCanUseNone: 'Nobody yet: choose an app below and save.',
  whoFallback: (name: string) => `${name}: everyone the app lets in.`,
} as const

/** The deletion decision on the run page and Kept documents on the source page (admin design §5.5.3, connectors §13). */
export const DELETIONS = {
  csv: 'Download all (CSV)',
  examples: 'Examples',
  exempt: 'removed anyway',
  held: 'Kept documents',
  heldAt: (when: string, by: string | null) => (by ? `Kept ${when} by ${by}` : `Kept ${when}`),
  heldEmpty: 'No kept documents.',
  heldLead: 'Documents that were kept when a removal was stopped. They are not removed even if they are not found.',
  keep: 'Keep the documents',
  keepConsequence: 'The documents stay in the search and are shown under Kept documents on the source’s page. You can release them there later.',
  keepTitle: 'Keep the documents?',
  kept: 'The documents are kept.',
  lastSeen: 'Last seen',
  more: 'Show more',
  reason: 'Reason',
  release: 'Release all',
  releaseConsequence: 'Documents that are not found are proposed for removal again at the next run.',
  releaseTitle: 'Release the kept documents?',
  released: 'The documents have been released and are checked again at the next run.',
  remove: (n: string) => `Remove ${n} documents`,
  removeConsequence: 'The documents are removed from the search. A page that comes back within 14 days returns with the next fetch.',
  removeTitle: (n: string) => `Remove ${n} documents?`,
  removed: 'The documents are being removed.',
  summary: (n: string) => `${n} documents were not found in the run and have not been removed.`,
  title: 'Removal waiting for a decision',
  why: (g: { percent: number; minCount: number; maxCount: number }) =>
    `The deletion guard waits for a decision before removing more than ${g.percent} % of the source’s documents (from ${g.minCount} documents) or more than ${g.maxCount} documents. Check whether the pages really are gone.`,
} as const

/** Test questions and the evaluation on the knowledge base's Quality tab (admin design §7.1, §7.2). */
export const EVALUATION = {
  about: 'About the evaluation',
  aboutText:
    'The evaluation gives advice and blocks nothing. The questions are put to the search, and we check whether the expected documents come among the first 10 results. Differences of a few percentage points may be chance.',
  add: 'Add question',
  addDocument: (title: string) => `Add ${title}`,
  addShort: 'Add',
  addTitle: 'New test question',
  allLayers: 'All layers',
  allStates: 'All states',
  better: (n: number) => `Questions that got better (${n})`,
  candidate: 'trial settings',
  change: (before: string, after: string) => `${before} → ${after}`,
  comparedWith: (when: string) => `compared with ${when}`,
  coverage: 'Coverage',
  coverageStates: { ok: 'Answer exists', low: 'Found nothing' } as Record<string, string>,
  deletedDocument: 'Deleted document',
  deletedNotice: (n: number) =>
    n === 1
      ? '1 question expects a document that was deleted or is out of the answers. It is left out of the evaluation until the document is back, or you choose another one or remove the question.'
      : `${n} questions expect a document that was deleted or is out of the answers. They are left out of the evaluation until the document is back, or you choose another one or remove the question.`,
  documentDeleted: 'Its expected document was deleted',
  documentGone: (n: number) =>
    n === 1 ? '1 question left out: its document was deleted or is out of the answers' : `${n} questions left out: their documents were deleted or are out of the answers`,
  documentSearch: 'Search documents by title',
  edit: 'Edit',
  editGenerated: 'A generated question that you edit becomes a question from your organisation.',
  editTitle: 'Edit test question',
  expected: 'Expected documents',
  expectedAnswer: 'Expected answer (optional)',
  expectedCount: (n: number) => (n === 1 ? '1 document' : `${n} documents`),
  expectedDocuments: 'Expected documents',
  expectedHint: 'Documents the search should find. Choose none if the knowledge base has no answer to the question.',
  expectedNone: 'no answer expected',
  falseNotFound: 'Wrongly “found nothing”',
  forecast: (needed: number, target: number, calls: number) =>
    `${needed} new ${needed === 1 ? 'question is' : 'questions are'} needed to reach ${target}. That is about ${calls} calls to the language model.`,
  forecastCost: (tokens: string, cost: string) => `Estimated ${tokens} tokens, ${cost}.`,
  forecastEnough: (target: number) => `The knowledge base already has ${target} active generated questions. Nothing needs to be created.`,
  forecastModel: (model: string) => `Model: ${model}`,
  forecastTokens: (tokens: string) => `Estimated ${tokens} tokens. The model’s price is unknown.`,
  forecastTopUp: 'Out-of-date questions that are found are replaced too, so there may be more.',
  generate: 'Create more',
  generateFirst: 'Create test questions',
  /** The dialog's title before the first test questions, matching its button Create test questions (#1271 point 5). */
  generateFirstTitle: 'Create test questions?',
  generateTitle: 'Create more test questions?',
  generatedLayer: 'Generated questions (regression)',
  generating: 'The test questions are being created. It may take a while.',
  hideResults: 'Hide the questions',
  history: 'Earlier evaluations',
  historyCaption: 'Earlier evaluations with accuracy and MRR',
  humanLayer: (n: number) => `Test questions from your organisation · ${questionCount(n)}`,
  kind: 'Type',
  kinds: { 'publish-report': 'publication', nightly: 'nightly run', 'on-demand': 'run on request' } as Record<string, string>,
  layer: 'Layer',
  layerCount: (active: number, stale: number, retired: number) =>
    `${active} active${stale ? ` · ${stale} out of date` : ''}${retired ? ` · ${retired} removed` : ''}`,
  layers: { human: 'From your organisation', generated: 'Generated' } as Record<string, string>,
  maxDocuments: 'At most 10 documents.',
  more: 'Show more',
  mrr: 'MRR',
  noDocumentsFound: 'No documents were found.',
  noReport: 'No evaluation has been run yet.',
  noSet: 'Test questions are created automatically when the first fetch is done (about 10–20 minutes).',
  notFoundRank: 'not in the top 10',
  previousRank: 'Place last time',
  proposal: 'Proposed limits for “found nothing”',
  proposalDistance: (value: string, wrong: number) => `Largest distance: ${value} (${wrong} ${wrong === 1 ? 'question ends' : 'questions end'} up wrong)`,
  proposalKeyword: (value: string, wrong: number) => `Lowest keyword score: ${value} (${wrong} ${wrong === 1 ? 'question ends' : 'questions end'} up wrong)`,
  proposalLead: 'The values that best separate your organisation’s questions that have an answer from those that do not.',
  question: 'Question',
  questionLabel: 'Question',
  questionRequired: 'Enter a question.',
  questions: 'Questions',
  questionsCaption: 'Test questions with layer, state and expected documents',
  questionsCount: 'Questions',
  rank: 'Place now',
  rankChange: (before: string, after: string) => `place ${before} → ${after}`,
  recall: 'Accuracy (recall@10)',
  removeDeleted: 'Remove the deleted document and choose another one.',
  removeDocument: (title: string) => `Remove ${title}`,
  report: 'Latest evaluation',
  reportTitle: (kind: string, when: string) => `Evaluation · ${kind} ${when}`,
  results: 'Questions in the evaluation',
  resultsCaption: 'Place of the expected document per question, now and last time',
  retire: 'Remove',
  retireConsequence: 'The question is not used in coming evaluations. Earlier results are kept.',
  retireTitle: 'Remove the question?',
  retired: 'The question is removed from coming evaluations.',
  run: 'Run evaluation',
  runDone: 'The evaluation is done.',
  runFailed: 'The evaluation failed. Try again or contact the platform team.',
  runQueued: 'An evaluation is already running. The result is shown here when it is done.',
  running: 'The evaluation is running …',
  save: 'Save',
  saved: 'The question is being saved. It shows in the list in a moment.',
  search: 'Search questions',
  set: 'Test questions',
  showDeleted: 'Show them',
  showResults: 'Show all questions',
  started: 'Started',
  state: 'State',
  states: { active: 'Active', stale: 'Out of date', retired: 'Removed' } as Record<string, string>,
  summary: (n: number, worse: number, better: number) => `${questionCount(n)} · ${worse} worse, ${better} better`,
  tooFew: 'Too few questions to compare.',
  /** The trend (§7.1, B-69): the latest 30 finished runs. */
  trend: 'Accuracy over time',
  trendLabel: 'Accuracy and MRR per evaluation',
  trendLead: 'The latest 30 evaluations, test questions from your organisation first. The table under the chart has the same figures.',
  trendSeries: (layer: string, metric: string) => `${layer} · ${metric}`,
  unanswerableNotFound: 'Unrelated questions answered “found nothing”',
  unfinished: 'running',
  useProposal: 'Use in Tune the search',
  withheldAnswer: 'The expected answer is not shown, and the question can’t be changed: its document is out of the answers.',
  withheldQuestion: 'Not shown: its document is out of the answers, or has been deleted.',
  worse: (n: number) => `Questions that got worse (${n})`,
} as const

/** Search settings on the collection page (admin design §7.1, V16). */
export const RETRIEVAL = {
  candidates: 'Candidates per result list',
  coverage: 'Coverage threshold for “found nothing”',
  coverageLead: 'If the best result is further away than the limit, the assistant answers that it found nothing.',
  coverageMaxDistance: 'Largest distance',
  coverageMinKeywordScore: 'Lowest keyword score',
  coverageMinKeywordScoreHint: 'Empty field: only the distance decides.',
  defaultHint: (value: string) => `Empty field: the platform’s default (${value}).`,
  expandMaxTokens: 'Maximum number of tokens when a passage is expanded',
  halfLifeDays: 'Half-life in days',
  invalidInteger: (min: string, max: string) => `Enter a whole number from ${min} to ${max}.`,
  invalidKinds: 'Enter at least one document type in lower-case letters, digits or hyphens.',
  invalidPositive: 'Enter a number greater than 0, or leave the field empty.',
  invalidRange: (min: string, max: string) => `Enter a number from ${min} to ${max}.`,
  keywordWeight: 'Weight of keyword search',
  kinds: 'Document types',
  kindsHint: 'Separate the types with commas, for example pdf, page.',
  lead: 'Changes apply at once. An evaluation runs afterwards and shows the effect above, with the test questions.',
  maxChunksPerDocument: 'Maximum number of passages per document',
  proposalFilled: 'The proposal from the evaluation has been filled in. Save to use it.',
  recency: 'Age decay',
  recencyLead: 'Older documents of the chosen types rank lower.',
  recencyOn: 'Use age decay',
  saved: 'The search settings have been saved. An evaluation is running.',
  savedNoSet: 'The search settings have been saved.',
  /** The card's title: the section of the Quality tab (admin design §5.5.2), the title inside the card (§5.12). */
  title: 'Tune the search',
  tryStarted: 'A comparing evaluation is running with the new values. The result shows above, with the test questions.',
  tryWithout: 'Try without saving',
  vectorWeight: 'Weight of meaning search',
  weight: 'Weight',
  weights: 'Weighting',
} as const

/** The setup checklist "Get started" (admin design §5.4, §5.5.2), on the start page and the collection's Overview. */
export const SETUP = {
  allDone: 'All knowledge bases are done and available.',
  create: 'Create knowledge base',
  done: 'done',
  empty: 'You have no knowledge bases yet. Start by creating one.',
  fold: 'Fold',
  inProgress: 'in progress',
  listLabel: 'Steps to get started',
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
  summary: (name: string, done: number, total: number) => `${name}: ${done} of ${total} steps done`,
  title: 'Get started',
  titleFor: (name: string) => `Get started: ${name}`,
  todo: 'not done',
} as const

/** The audit log (admin design §9.1). */
export const AUDIT = {
  action: 'Event',
  actor: 'Who',
  actorHint: 'Name or user id',
  any: 'Any',
  caption: 'The audit log, newest first',
  classification: 'Classification',
  clear: 'Clear filters',
  detail: 'Event',
  empty: 'No events match the filters.',
  entity: 'Object',
  entityId: 'Object id',
  entityType: 'Type of object',
  filters: 'Filter the audit log',
  from: 'From',
  /** The platform admin sees every event, a department admin only its departments' (#1271 point 16). */
  lead: (everyEvent: boolean) => `Who changed what, and when. ${everyEvent ? 'You see every event.' : 'You see the events of your departments.'}`,
  more: 'Show more',
  moreFilters: 'More filters',
  noSnapshot: 'The event has no stored before and after.',
  onlyThis: 'Only this object',
  onlyThisLabel: (name: string) => `Only this object: ${name}`,
  /** The origin filter (admin design §18.14): every entry, those made on the pages (no origin), or the admin assistant's. */
  origin: 'Origin',
  originAll: 'All',
  /** Beside the actor, and in the detail, for an entry with an origin; an unknown origin shows its code. */
  originMarks: { 'admin-assistant': 'via the assistant' } as Record<string, string>,
  originOptions: { pages: 'The pages', 'admin-assistant': 'The assistant' } as Record<string, string>,
  reason: 'Reason',
  requestId: 'Request id',
  roles: 'Roles',
  service: 'Service',
  /** The services that write events: the admin API and the worker (#1271 point 17; a job's actor, system:…, is a Who). */
  serviceHint: 'For example kalla-admin or kalla-worker',
  /** The filter row's count (admin design §5.12 *Filters*). */
  shown: (n: number, more: boolean) => `${n} ${n === 1 ? 'event' : 'events'}${more ? ' shown, more below' : ''}`,
  snapshot: 'Before and after',
  time: 'Time',
  to: 'To',
} as const

/**
 * The audit log's events in plain words (admin design §9.1, §9.2), by `entityType.action` as the code writes them; an event
 * missing here shows its code.
 */
export const AUDIT_EVENTS = {
  'assistant.archive': 'Assistant archived',
  'assistant.audiences': 'Assistant’s apps changed',
  'assistant.create': 'Assistant created',
  'assistant.draft': 'Assistant draft saved',
  'assistant.draft-discard': 'Assistant draft discarded',
  'assistant.keep': 'Unused assistant kept',
  'assistant.publish': 'Assistant published',
  'assistant.restore': 'Earlier assistant version restored',
  'assistant.retention': 'Assistant’s chat history changed',
  'assistant.unarchive': 'Assistant taken out of the archive',
  'assistant.update': 'Assistant changed',
  'assistanttemplate.create': 'Assistant template created',
  'assistanttemplate.delete': 'Assistant template deleted',
  'assistanttemplate.update': 'Assistant template changed',
  'assistanttest.create': 'Assistant test question added',
  'assistanttest.delete': 'Assistant test question deleted',
  'assistanttest.run': 'Assistant test questions run',
  'assistanttest.update': 'Assistant test question changed',
  'client.assistants': 'App’s assistants changed',
  'client.create': 'App created',
  'client.update': 'App changed',
  'collection.audience': 'Access over MCP changed',
  'collection.close': 'Knowledge base got a website that isn’t open to everyone',
  'collection.close-hosts': 'Another website in a source that isn’t open to everyone',
  'collection.create': 'Knowledge base created',
  'collection.delete': 'Knowledge base deleted',
  'collection.evaluation-generate': 'Test question generation started',
  'collection.evaluation-run': 'Evaluation started',
  'collection.mcp-allowed': 'MCP clients allowed or stopped',
  'collection.preflight': 'Source checked before adding',
  'collection.publish': 'Knowledge base published',
  'collection.retrieval-settings': 'Search settings changed',
  'collection.share': 'Knowledge base sharing changed',
  'collection.update': 'Knowledge base changed',
  'content.retention': 'Old content removed',
  'conversation.conversation.delete': 'Conversation deleted',
  'dataprotection.update': 'Data protection changed',
  'document.pii.clear': 'Personal-data decision: approved or false positive',
  'document.pii.reject': 'Personal-data decision: rejected',
  'document.pii.view': 'Personal data in a document viewed',
  'document.reprocess': 'Document processed again',
  'embedding-profile.check-canary': 'Embedding canary checked',
  'embedding-profile.create': 'Embedding profile created',
  'embedding-profile.record-canary': 'Embedding canary recorded',
  'embedding-profile.update': 'Embedding profile changed',
  'embeddingprofile.hnsw-reindex': 'Search index rebuilt',
  'evaluationquestion.evaluation-question.create': 'Test question added',
  'evaluationquestion.evaluation-question.retire': 'Test question retired',
  'evaluationquestion.evaluation-question.update': 'Test question changed',
  'feedback.review_state': 'Feedback review changed',
  'gateway-model.update': 'Model limits changed',
  'gateway-models.sync': 'Models synced from the gateway',
  'key.copy': 'Key copied',
  'key.create': 'Key created',
  'key.reveal': 'Key shown',
  'key.revoke': 'Key revoked',
  'key.rotate': 'Key rotated',
  'key.update': 'Key changed',
  'organisation.sync': 'Organisation synced',
  'parserule.create': 'Parse rule created',
  'parserule.disable': 'Parse rule turned off',
  'parserule.update': 'Parse rule changed',
  'pipeline.plan': 'Processing change prepared',
  'pipeline.preview': 'Processing change previewed',
  'pipeline.publish': 'Processing change published',
  'pipeline.rollback': 'Processing rolled back',
  'run.cancel': 'Run cancelled',
  'run.confirm-deletion': 'Deletions confirmed',
  'run.continue': 'Run continued',
  'run.reject-deletion': 'Deletions rejected',
  'settings.update': 'Settings changed',
  'siteprofile.site-profile.approve': 'Site profile proposal approved',
  'siteprofile.site-profile.create': 'Site profile created',
  'siteprofile.site-profile.edit': 'Site profile changed',
  'siteprofile.site-profile.reject': 'Site profile proposal rejected',
  'siteprofile.site-profile.rollback': 'Site profile rolled back',
  'source.approve': 'Website that isn’t open to everyone approved',
  'source.close': 'Source marked as not open to everyone',
  'source.create': 'Source added',
  'source.delete': 'Source deleted',
  'source.end-approval': 'Approval of a website that isn’t open to everyone ended',
  'source.pause': 'Source paused',
  'source.preview.view': 'Preview of a website that isn’t open to everyone read',
  'source.release-hold': 'Held documents released',
  'source.resume': 'Source resumed',
  'source.retry-failed': 'Failed pages fetched again',
  'source.sync': 'Fetch started',
  'source.update': 'Source changed',
  'source.upload-commit': 'Files uploaded',
  'source.upload-restore': 'Uploaded files restored',
  'source.withhold': 'Pages of a website that isn’t open to everyone taken out of the answers',
} as Record<string, string>

/** The audit log's types of object (admin design §9.2), by the `entityType` the code writes. */
export const AUDIT_OBJECT_TYPES = {
  assistant: 'Assistant',
  assistanttemplate: 'Assistant template',
  assistanttest: 'Assistant test question',
  client: 'App',
  collection: 'Knowledge base',
  content: 'Content retention',
  conversation: 'Conversation',
  dataprotection: 'Data protection',
  document: 'Document',
  'embedding-profile': 'Embedding profile',
  embeddingprofile: 'Search index',
  evaluationquestion: 'Test question',
  feedback: 'Feedback',
  'gateway-model': 'Model',
  'gateway-models': 'Model catalogue',
  key: 'Key',
  organisation: 'Organisation',
  parserule: 'Parse rule',
  pipeline: 'Processing',
  run: 'Run',
  settings: 'Settings',
  siteprofile: 'Site profile',
  source: 'Source',
} as Record<string, string>

/** Feedback (admin design §8.1, chat design §14.4): ratings without content. */
export const FEEDBACK = {
  allAssistants: 'All assistants',
  allOutcomes: 'All answers',
  allRatings: 'All ratings',
  allStates: 'All states',
  answers: 'Answers',
  assistant: 'Assistant',
  caption: 'Feedback, newest first',
  cited: 'Cited documents',
  /** The cited-document filter (§8.1), set from Feedback on documents (§8.8). */
  citedFilter: (title: string | null) => (title === null ? 'Only ratings of answers that cited the selected document' : `Only ratings of answers that cited ${title}`),
  clearCited: 'Show all documents',
  coverage: { ok: 'Covered', low: 'Low coverage', unknown: 'Coverage unknown', skipped: 'No search' } as Record<string, string>,
  down: 'Thumbs down',
  empty: 'No feedback yet. It arrives when users give a thumbs up or down in Open WebUI.',
  /** Without Open WebUI, ratings arrive only through kalla-api's feedback endpoint (chat design §3.5). */
  emptyApi: 'No feedback yet. It arrives when an app sends a thumbs up or down.',
  /** The technical part, behind Details (admin design §5.7). */
  emptyApiDetails: 'Details',
  emptyApiEndpoint: 'Apps send ratings to kalla-api’s feedback endpoint, POST /v1/feedback, with the id of the answer.',
  filters: 'Filter feedback',
  importAlert: (runs: number) => `The last ${runs} imports failed, so no ratings arrive. Check the Open WebUI address and admin key.`,
  importLine: (when: string, unmapped: number) => `Last run ${when} · ${unmapped} could not be matched`,
  importOutcome: (outcome: string | null) => (outcome === null ? 'Not run' : outcome === 'ok' ? 'OK' : 'Failed'),
  imports: 'Import from Open WebUI',
  lead: 'Thumbs up and down from the people using your assistants.',
  mark: 'Mark as handled',
  more: 'Show more',
  noContent: 'Questions, answers and comments are not stored, so only the rating, the reason and the cited documents show here.',
  noImports: 'No import has run yet.',
  /** The Answers tile's sub-line, e.g. "12 not found (6 %)"; no share without answers. */
  notFound: (count: string, share: string | null) => (share === null ? `${count} not found` : `${count} not found (${share})`),
  outcome: 'Answer',
  /** `Messages.Outcome`'s values (#1271: answered-general too). */
  outcomes: {
    answered: 'Answered',
    'answered-general': 'Answered from general knowledge',
    'not-found': 'Found nothing',
    unavailable: 'Unavailable',
    refused: 'Refused',
    error: 'Error',
    cancelled: 'Cancelled',
  } as Record<string, string>,
  rating: 'Rating',
  ratings: 'Ratings',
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
  reopen: 'Open again',
  /** The filter row's count (admin design §5.12 *Filters*). */
  shown: (n: number, more: boolean) => `${n} ${n === 1 ? 'rating' : 'ratings'}${more ? ' shown, more below' : ''}`,
  state: 'State',
  states: { open: 'Open', reviewed: 'Handled', dismissed: 'Dismissed' } as Record<string, string>,
  thumbs: (up: number, down: number) => `${up} up, ${down} down`,
  time: 'Time',
  untitled: 'Untitled document',
  up: 'Thumbs up',
  version: (n: number) => `version ${n}`,
  /** For a role without the FeedbackComments policy (the user, 2026-12-02, #1271 point 25). */
  whoMarks: 'Department administrators and reviewers mark ratings as handled.',
} as const

/** Explain access (Check access) on the assistant's Access tab (admin design §4.5, identity design §4.9). */
export const EXPLAIN = {
  allowed: 'Allowed',
  allowedText: (level: string | null, residency: string | null) =>
    `Allowed${level ? `, at the ${level} level` : ''}${residency ? `, with models running at most ${residency}` : ''}.`,
  chooseClient: 'Choose a client',
  client: 'Client',
  departments: 'Department ids',
  groups: 'Groups',
  id: 'Id',
  idLabels: { 'owui-user': 'Open WebUI user id', 'entra-user': 'Object id (oid)', key: 'Key id' } as Record<string, string>,
  idRequired: 'Enter the id.',
  kind: 'Who',
  kinds: { 'owui-user': 'Open WebUI user', 'entra-user': 'Organisation account (Entra)', key: 'Application with a key' } as Record<string, string>,
  lead: 'Why a person or an application can or cannot use this assistant through a client. Nothing is opened or logged as access.',
  listHint: 'One per line, or separated by commas. Leave empty for none.',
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
    closed_collection: 'A knowledge base of the assistant has a website that isn’t open to everyone, and MCP clients aren’t allowed to search it.',
    audience_mismatch: "The user is not in the assistant's audience for this client.",
    membership_unavailable: "The user's departments and groups could not be read.",
  } as Record<string, string>,
  refused: 'Refused',
  run: 'Check access',
  step: (step: string, reason: string, status: number) => `Step ${step} of the access check · ${reason} · HTTP ${status}`,
  title: 'Check access',
  unknownReason: 'Refused for a reason this page does not know yet.',
} as const

/** The save bar and the leave guard (admin design §5.12 rule 7, *Saving*); every form saves with these words. */
export const UNSAVED = {
  count: (n: number) => `${n} unsaved ${n === 1 ? 'change' : 'changes'}`,
  discard: 'Discard',
  discardConsequence: 'The form goes back to what is saved.',
  discardTitle: (n: number) => `Discard ${n} unsaved ${n === 1 ? 'change' : 'changes'}?`,
  draftConsequence: (n: number) => `Version ${n} stays published until you publish the draft`,
  firstDraftConsequence: 'Saving keeps a draft; publish it to make the assistant available',
  leave: 'You have unsaved changes. Leave without saving them?',
  publishFirst: 'Save or discard the draft\'s changes before you publish.',
  region: 'Unsaved changes',
  save: 'Save changes',
  /** The assistant keeps a tab's changes while another tab shows. */
  switchTabKept: 'You have unsaved changes on this tab. Switch anyway? They stay here until you save or discard them.',
} as const

/** The assistant's *Usage* tab (admin design §5.5.4): the last use and a period's questions, not found and ratings. */
export const USAGE = {
  lastUsed: (date: string) => `Last used ${date}.`,
  neverUsed: 'Not used yet.',
  /** In place of the Use card for a role without the feedback policy, which its figures need (#1260). */
  noAccess: 'Questions, not found and ratings are shown to the roles that read feedback.',
  notFound: 'Not found',
  questions: 'Questions',
  ratings: 'Ratings',
  thumbs: (up: string, down: string) => `${up} up · ${down} down`,
  title: 'Use',
} as const

/** The filter rows of Feedback, Costs, the Audit log, the Map and the lists' search (admin design §5.12 *Filters*). */
export const FILTERS = {
  clear: 'Clear filters',
  from: 'From',
  period: 'Period',
  periods: { '7d': 'Last 7 days', '30d': 'Last 30 days', month: 'This month', custom: 'Custom…' } as Record<string, string>,
  remove: (filter: string) => `Remove the ${filter.toLowerCase()} filter`,
  to: 'To',
} as const

/** The ⋯ menu of a header or a row (admin design §5.12 rule 1); its name says whose actions they are. */
export const MENU = {
  delete: 'Delete…',
  editNameAndContact: 'Edit name and contact',
  /** Every page header's ⋯ menu (admin design §19.4): the route's handbook page. */
  help: 'Help',
  more: (name: string) => `More actions for ${name}`,
} as const

/** Help, the handbook in the admin UI (admin design §19.4). */
export const HELP = {
  allPages: 'All help pages',
  found: (count: number) => `${count} ${count === 1 ? 'section' : 'sections'} found`,
  groups: {
    pages: 'Pages of the admin',
    tasks: 'Tasks',
    concepts: 'Concepts',
    troubleshooting: 'Troubleshooting',
    reference: 'Reference',
    operations: 'Running the platform',
  },
  hideSections: 'Hide',
  loadingPage: 'Loading the page',
  /** The table of contents of a page: its sections. */
  onThisPage: 'On this page',
  /** The Ctrl K search's group for Help and the handbook's pages. */
  paletteGroup: 'Help',
  paletteKeywords: ['handbook', 'documentation', 'manual', 'guide'],
  results: 'Search results',
  search: 'Search',
  /** The search box (shown while the handbook's search is available). */
  searchLabel: 'Search the handbook',
  searching: 'Searching the handbook',
  /** Below 1,024 px the table of contents is folded behind these. */
  showSections: (count: number) => `Show ${count} sections`,
  version: (version: string) => `Handbook version ${version}`,
} as const

/** The edit drawers of a knowledge base and an assistant: their own fields, the level included (#446). */
export const EDIT_DRAWER = {
  assistantTitle: 'Edit assistant',
  collectionTitle: 'Edit knowledge base',
  edit: 'Edit',
  levelHint: 'Changing the information class is checked against the sources, the knowledge bases and the assistants it affects. If something stops it, it is listed here.',
  refused: 'Not saved:',
  save: 'Save',
  saved: 'Saved.',
} as const

/** Change department on a knowledge base and an assistant (#811, admin design §3.2; platform admins only). */
export const MOVE_DEPARTMENT = {
  action: 'Change department',
  assistantTitle: 'Move the assistant to another department',
  blocked: 'These sources use a pipeline of the old department. Give them a platform pipeline or one of the new department first:',
  brokenLink: (assistant: string, department: string, collection: string) => `${assistant} (${department}) → ${collection}`,
  brokenLinks: 'These links do not work today, and the move does not change that:',
  check: 'Check what the move does',
  choose: 'Choose a department',
  chooseTeam: 'Choose an owner team',
  collectionTitle: 'Move the knowledge base to another department',
  department: 'New department',
  intro:
    'For an object created under the wrong department. Its history stays: costs and the audit log keep the department they were recorded under.',
  keyHint: 'A key of the new department, or none. A published assistant needs one.',
  move: 'Move',
  moved: (department: string) => `Moved to ${department}.`,
  noShares: 'No sharing changes: every link keeps working as it is.',
  noTeam: 'No owner team (the department has no teams)',
  ownerTeam: 'Owner team',
  refused: 'Not moved:',
  scopedKey: (key: string, department: string) => `${key} (${department})`,
  scopedKeys: 'These keys of other departments are limited to it. They keep working, but their department’s admins should check the key’s limits:',
  share: (collection: string, department: string) => `${collection} with ${department}`,
  shares: 'To keep every link working, the move shares:',
} as const

/** The gateway key picker on an assistant's and a knowledge base's edit drawer (admin design §5.5.2, §5.5.4; B-36, V39). */
export const GATEWAY_KEY = {
  all: 'All',
  assistantHint: 'The key in the AI gateway that this assistant’s calls run as, so their cost lands on the key’s team. Its settings are kept in the gateway.',
  budgetScopes: { key: 'Key budget', team: 'Team budget', department: 'Department budget' } as Record<string, string>,
  /** The key's budget status (admin design §5.5.4; B-46). */
  budgets: 'Budgets in the AI gateway',
  collectionHint: 'The key in the AI gateway that indexing and evaluation run as, so their cost lands on the key’s team. Its settings are kept in the gateway.',
  contentGuard: 'Content guard',
  expires: 'Expires',
  gone: 'The saved key is no longer in the AI gateway. Choose another one.',
  label: 'AI gateway key',
  loadFailed: 'The keys could not be loaded.',
  models: 'Models',
  never: 'Never',
  noKeys: 'The department has no AI gateway keys for this platform yet. Ask a gateway administrator to assign one.',
  none: 'No key (charged to the platform’s owner team)',
  noneWarning: 'Without a key, the calls are charged to the platform’s owner team.',
  notSelectable: (reason: string) => `cannot be chosen: ${reason}`,
  openInGateway: 'Open the keys in the AI gateway',
  outputCap: 'Longest answer',
  pii: 'Personal data policy',
  rate: (rpm: string, tpm: string, concurrent: string) => `${rpm} requests/min · ${tpm} tokens/min · ${concurrent} at a time`,
  rateLimits: 'Rate limits',
  residencies: 'Residencies',
  settings: 'Key settings (read-only)',
  spentOf: (spent: string, limit: string, percent: string) => `${spent} of ${limit} (${percent})`,
  status: 'Status',
  systemPrompt: 'This key adds its team’s system prompt to every call, which changes the assistant’s prompts.',
  team: 'Team',
  tokens: (n: string) => `${n} tokens`,
  /** The badge of an object whose key cannot be used now (admin design §5.5.2, §5.5.4). */
  unavailable: 'Unavailable',
  unlimited: 'no limit',
  until: (date: string) => `until ${date}`,
  usedUp: 'Used up',
} as const

/** The model pickers' availability flag (#447): models the platform's key may use at the ceiling. */
export const MODEL_AVAILABILITY = {
  notAvailable: 'Not available to this platform’s key',
  /** The list is the AI gateway key's of an assistant, or of the admin assistant (`availableTo` is `key`). */
  notAvailableToKey: 'Not available to the assistant’s AI gateway key',
  notListed: 'Not among the gateway’s models of this kind',
  unknown: 'Availability unknown: the AI gateway could not be asked, so every model can be chosen. Publishing checks it.',
  /** The platform settings' pickers (#466): V32 checks the model when the section is saved, not at a publish. */
  unknownOnSave: 'Availability unknown: the AI gateway could not be asked, so every model can be chosen. Saving checks it.',
} as const

/** Why a model whose `available` is false cannot be chosen: the key whose list the response gives. */
export const notAvailableText = (model: { availableTo?: 'key' | 'platform' | null }): string =>
  model.availableTo === 'key' ? MODEL_AVAILABILITY.notAvailableToKey : MODEL_AVAILABILITY.notAvailable

/** Embedding profiles on Platform → Gateway models (admin design §4.5, §5.8; Decisions "Editable embedding profiles before use"). */
export const EMBEDDING_PROFILES = {
  ceiling: 'Residency ceiling',
  create: 'Create profile',
  /** The create form's hints, where a field left empty means something else than in the edit form. */
  createHints: {
    name: 'Empty: the model’s name.',
    dimensions: 'Only with Send dimensions: the size the model is asked for. Otherwise the test embedding measures it.',
    maxInputTokens: 'Empty: the model’s context window, as the AI gateway lists it.',
    maxResidency: 'Empty: the highest residency the model runs at, at most EU.',
  } as Record<string, string>,
  createLead:
    'Pick one of the AI gateway’s embedding models. Empty fields come from the model. Creating runs one test embedding, which measures the size of the vectors and is kept as the profile’s canary. The first profile is the default for new knowledge bases.',
  createTitle: 'New embedding profile',
  created: 'Embedding profile created',
  dimensions: 'Dimensions',
  edit: 'Edit',
  editTitle: (name: string) => `Embedding profile ${name}`,
  inUse: 'In use by content',
  inUseNote: 'Content is indexed with this profile, so only the residency ceiling can change. A new model or size needs a profile migration.',
  isDefault: 'Default',
  lead: 'The embedding model that indexes the content and embeds the questions. A profile can be changed until content is indexed with it; after that only its residency ceiling. Every save first tests the new values against the AI gateway.',
  model: 'Model',
  name: 'Profile',
  none: 'There is no embedding profile yet. Create one from the AI gateway’s embedding model: knowledge bases can be created only after that.',
  saved: 'Embedding profile saved',
  test: 'Test',
  testLead: 'Test runs one embedding with the values in the form. Nothing is saved.',
  testing: 'Testing…',
  title: 'Embedding profiles',
  unused: 'Not used yet',
  use: 'Use',
} as const

/** The Settings page's Prompt texts panel (admin design §4.5; chat design §7.3; Decisions "Chat prompt texts configurable"). */
/** The Personal data section's flag rules (processing design §9.4) as a table, on the Settings page (admin design §5.10). */
export const PII_RULES = {
  flag: 'Flag the document',
  listLike: 'Lists of people',
  listLikeHint: 'Flags member lists, attendance lists and case lists: many names together with phone numbers or e-mail addresses.',
  listLikeOn: 'Flag lists of people',
  min: 'From',
  minContacts: 'Phone numbers or e-mail addresses, at least',
  minHint: (type: string) => `How many of ${type.toLowerCase()} before the document is flagged.`,
  minNames: 'Names, at least',
  modes: { always: 'Always', threshold: 'From a number', never: 'Never' } as Record<string, string>,
  nerMinScore: 'Lowest certainty for a name',
  nerMinScoreHint: 'How sure the language model must be that a word is a person’s name, 0–1. Default: 0.8.',
  ownDomains: 'Our own e-mail domains',
  ownDomainsHint: 'One per line, such as example.se. An address outside them counts as an external e-mail address.',
  rules: 'When a document is flagged',
  rulesHint: 'A flagged document waits for a person before it is searchable in a public knowledge base. It is flagged when any rule below fires.',
  scoreRange: 'Enter a number from 0 to 1.',
  type: 'Personal data',
  types: {
    personnummer: 'Personal identity number',
    samordningsnummer: 'Coordination number',
    email: 'E-mail address in our domains',
    emailExternal: 'E-mail address outside our domains',
    phone: 'Phone number',
    name: 'Name',
  } as Record<string, string>,
  wholeNumber: 'Enter a whole number of at least 1.',
} as const

/** Settings → Personal data, for platform admins: the false positives per type over 90 days (admin design §5.10; processing §9.5). */
export const PII_FALSE_POSITIVES = {
  caption: (type: string) => `Documents marked false positive for ${type.toLowerCase()}`,
  count: (n: number) => (n === 1 ? '1 document' : `${n} documents`),
  decided: (date: string) => `Decided ${date}`,
  more: (shown: number, count: number) => `Showing the newest ${shown} of ${count}.`,
  title: 'False positives, last 90 days',
} as const

/** The Settings page (admin design §5.10): every platform setting, a section at a time, grouped by what it affects. */
export const SETTINGS_PAGE = {
  /** The Evaluation section's nightly answer run (admin design §5.10): a switch over the one setting, and its count while on. */
  answerRun: {
    switch: 'Run the nightly answer evaluation',
    count: 'Questions per assistant and night',
    countHint: 'From 1 to 100.',
  },
  /** One line under each section's title. */
  descriptions: {
    chat: 'The model that condenses follow-up questions, the longest answer any assistant may give, and the other chat settings.',
    'prompt-texts': 'The texts sent to the AI model around each assistant’s own instructions.',
    retrieval: 'How knowledge bases are searched and the results ranked, unless an assistant or knowledge base says otherwise.',
    crawl: 'How hard each website may be fetched, and the other fetching settings.',
    'site-profiles': 'How a website’s pages are read: content, noise and identity.',
    'assistant-templates': 'The starting points offered when an assistant is created. An assistant keeps its copy when a template changes.',
    worker: 'When a run counts as degraded, how scheduled runs are spread, and when sources are fetched by default.',
    pii: 'What counts as personal data in documents, and how sure the detection must be.',
    'data-protection': 'Chat history, retention and encryption for each information class.',
    retention: 'How long the audit log, deleted files and quarantined files are kept.',
    'deletion-guard': 'When a crawl that would remove many documents waits for a person to decide.',
    evaluation: 'The models and limits of test questions and their grading.',
    network: 'The reverse proxies in front of the admin whose forwarded client address is trusted.',
    identity: 'Which sign-in groups give which role. A change applies at each user’s next sign-in.',
    'admin-assistant': 'The chat assistant in the top bar that answers questions about the platform as the signed-in user. It reads what that person may read and changes nothing, unless changes are switched on below: then it can propose them, and each runs only when the person confirms it.',
  } as Record<string, string>,
  groups: {
    answers: 'Answers',
    content: 'Content',
    protection: 'Data protection',
    platform: 'Platform',
  },
  lead: 'How the platform answers, fetches and keeps content. Each section is saved on its own.',
  saved: (section: string) => `${section} saved`,
  section: 'Section',
  sections: 'Sections',
  title: 'Settings',
} as const

export const PROMPT_TEXTS = {
  edited: 'Changed',
  lead: 'The texts the platform sends to the AI model around each assistant’s own instructions. Locked lines keep citations, links and the defences against instructions in the sources working, so they cannot be changed.',
  locked: 'Locked',
  maxLength: (n: string) => `At most ${n} characters.`,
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
  note: 'Saving changes the answers of every assistant at once, from the next question.',
  placeholders: {
    '{assistant}': '{assistant} is replaced by the assistant’s name.',
    '{N}': '{N} is replaced by the number of suggestions asked for.',
  } as Record<string, string>,
  reset: 'Reset to default',
  saved: 'Prompt texts saved',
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
  title: 'Prompt texts',
} as const


/** Cost (admin design §8.6): the cards on the assistant and knowledge base pages and the Costs page. */
export const COSTS = {
  allDepartments: 'All departments',
  byClient: 'By client',
  byDay: 'By day',
  byMonth: 'By month',
  /** Decisions "Cost per outcome" (admin design §8.6): the turns and their cost by outcome, real use and the test panel apart. */
  byOutcome: 'By outcome',
  byOutcomeTestPanel: 'By outcome in the test panel',
  byStep: 'By step',
  calls: 'Calls',
  caption: 'Cost per assistant and knowledge base, highest first',
  card: 'Cost',
  client: 'Client',
  cost: 'Cost',
  costPerTurn: 'Cost per turn',
  csvMonthOnly: 'Ranges over 400 days download by month.',
  /** Over 36 calendar months neither granularity can be exported (period_too_long). */
  csvTooLong: 'Ranges over 36 months cannot be exported.',
  deleted: (id: string) => `${id} (deleted)`,
  department: 'Department',
  departmentTotal: (department: string) => `Total for ${department}`,
  downloadCsv: 'Download CSV',
  estimated: 'Estimated',
  evaluation: 'Evaluation',
  /** Export in the header (admin design §5.12 Filters): the CSV with the page's filters. */
  export: 'Export',
  exportBy: (by: string) => `Export the costs as CSV, ${by.toLowerCase()}`,
  filters: 'Cost filters',
  gateway: 'From the AI gateway',
  /** B-46: the gateway's figures beside Källa's (admin design §8.6). */
  gatewayCounted: 'Gateway',
  gatewayReport: 'See the key’s usage in the AI gateway',
  grandTotal: 'Total',
  granularities: { day: 'Day', month: 'Month' } as Record<string, string>,
  granularity: 'Per',
  hideSteps: 'Hide steps',
  indexing: 'Indexing',
  kind: 'Kind',
  kindAssistant: 'Assistant',
  kindCollection: 'Knowledge base',
  kinds: { '': 'Assistants and knowledge bases', assistant: 'Assistants', collection: 'Knowledge bases' } as Record<string, string>,
  object: 'Assistant or knowledge base',
  openCosts: 'Open the Costs page',
  outcome: 'Outcome',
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
  period: 'Period',
  periods: { '30': 'Last 30 days', '90': 'Last 90 days', '365': 'Last 12 months' } as Record<string, string>,
  /** The group of the platform-owned handbook's costs (no department; admin design §19.1), as *Knowledge bases* names its owner. */
  platform: 'Platform',
  showSteps: 'Show steps',
  shown: (n: number) => `${n} ${n === 1 ? 'assistant or knowledge base' : 'assistants and knowledge bases'}`,
  step: 'Step',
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
  stepsCaption: (name: string) => `Cost of ${name} by step`,
  /** The test panel's client row (admin design §4.9). */
  testPanel: 'Test panel',
  tokens: 'Tokens',
  total: 'Total',
  turns: 'Turns',
} as const

/** Content gaps (admin design §8.7; Decisions "Content-gap report"): the card on the assistant's Quality tab. */
export const CONTENT_GAPS = {
  /** Short, so the two count columns share the width: the card's sentence says it in full. */
  answeredGeneral: 'General knowledge',
  caption: 'The documents the unanswered questions came nearest to, most first',
  card: 'Content gaps',
  deleted: '(deleted)',
  document: 'Nearest document',
  knowledgeBase: 'Knowledge base',
  /** The row of the turns whose search found nothing. */
  noHit: 'No hit',
  notFound: 'Not found',
  /** A knowledge base of another department that the assistant's department may no longer link: no name, no title. */
  notShared: 'A knowledge base that is no longer shared with this department',
  showAll: (count: number) => `Show all ${count}`,
  showFewer: 'Show fewer',
} as const

/** The Feedback on documents card on the knowledge base's Overview (admin design §8.8, B-66). */
export const DOCUMENT_FEEDBACK = {
  caption: 'The documents cited in rated answers, most downvotes first',
  card: 'Feedback on documents',
  deleted: '(deleted)',
  document: 'Document',
  showAll: (count: number) => `Show all ${count}`,
  showFewer: 'Show fewer',
  /** Under each title: the Feedback page filtered by the document (§8.1). */
  showRatings: 'Show the ratings',
  thumbsDown: 'Downvotes',
  thumbsUp: 'Upvotes',
} as const

/** Continue on a crawl run (#804): goes on from the pages the run left open or failed, instead of starting again. */
export const CONTINUE_RUN = {
  action: 'Continue',
  alreadyRunning: 'A run of this source is already running or queued.',
  carried: (open: string, failed: string) => `Took over ${open} pages left open and ${failed} failed pages.`,
  continuedFrom: 'Continued from',
  dropped: (n: string) => `${n} pages were left out because they are no longer within the scope or the depth limit.`,
  earlierRun: 'the earlier run',
  hint: 'Fetch the pages this run left or failed, and follow their links, without starting again from the start addresses.',
  limit: (admitted: string) => `Only ${admitted} of them were fetched before the page limit.`,
  started: 'The run is being continued.',
} as const

/** Delete a knowledge base or a source (admin design §5.5 *Delete in the UI*; Decisions "Deleting knowledge bases, sources and assistants"). */
export const DELETE = {
  action: 'Delete',
  assistantApps: (names: string) => `It is offered to: ${names}. No app can use it any more.`,
  assistantConsequence:
    'This cannot be undone. Its name is free for a new assistant at once, and an app that has chats or settings for that name keeps them for the new one. Its conversations and statistics stay for their own time.',
  assistantDeleted: (name: string) => `The assistant ${name} has been deleted.`,
  assistantNoApps: 'It is offered to no app.',
  assistantQuestions: (count: string) => `Questions in the last 7 days: ${count}.`,
  assistantTitle: 'Delete the assistant?',
  close: 'Close',
  inUseAssistants: (names: string) => `Used by: ${names}. Delete or unlink them first.`,
  inUseSources: (count: string) => `It has ${count} ${count === '1' ? 'source' : 'sources'}. Delete its sources first.`,
  inUseTitle: 'The knowledge base is still in use',
  knowledgeBaseConsequence: (documents: string) =>
    `Its ${documents} documents leave the search at once and are then removed for good. This cannot be undone. Its name is free for a new knowledge base.`,
  knowledgeBaseDeleted: (name: string) => `The knowledge base ${name} has been deleted.`,
  knowledgeBaseTitle: 'Delete the knowledge base?',
  sourceConsequence: (documents: string) =>
    `Its ${documents} documents leave the search at once and are then removed for good. This cannot be undone.`,
  sourceDeleted: (name: string) => `The source ${name} has been deleted.`,
  sourceTitle: 'Delete the source?',
  typeName: (name: string) => `Type “${name}” to confirm`,
} as const

/** The Skills list (tools design §3.6; admin design §5.3). */
export const SKILLS = {
  chooseDepartment: 'Choose a department',
  create: 'Create skill',
  created: (name: string) => `The skill ${name} has been created.`,
  department: 'Department',
  departmentRequired: 'Choose the department that owns the skill.',
  description: 'Description',
  descriptionHint: 'What the skill does and when to use it. You can change it in the draft.',
  draftChanged: 'draft has changes',
  draftOnly: 'draft',
  empty: 'No skill yet.',
  lead: 'A skill is reviewed know-how, and optionally tools, that assistants use. Every assistant that links it uses its served version.',
  level: 'Information class',
  levelRequired: 'Choose an information class.',
  list: 'Skills',
  name: 'Name',
  nameRequired: 'Enter a name.',
  notServed: 'Not served',
  owner: 'Owner',
  platform: 'Platform',
  platformSkill: 'The platform (every department may use it)',
  served: 'Served',
  sharedWithUs: 'Shared with us',
  slug: 'Skill name for models',
  slugHint: 'Lowercase letters, digits and single hyphens. Made from the name when empty; it cannot change later.',
} as const

/** A skill's page (tools design §3.5–§3.7, §3.10; admin design §5.12): the draft, versions and sharing. */
export const SKILL = {
  actions: 'Actions',
  addFile: 'Add file',
  addQuestion: 'Add test question',
  advice: 'Worth a look',
  assistantProblems: (name: string, problems: string) => `${name}: ${problems}`,
  compared: (value: string) => `was ${value}`,
  consequence: (label: string | null) =>
    label ? `Version ${label} stays served until you publish and serve another one` : 'Saving keeps a draft; publish and serve it to use it',
  description: 'Description',
  descriptionCount: (n: string) => `${n} of 1,024 characters`,
  descriptionHint: 'What the skill does and when to use it. Models read it to decide when to use the skill.',
  descriptionLong: 'Above 300 characters: an assistant with many skills pays for the description on every question.',
  draftBadge: 'Draft changed',
  /** The draft form's lead (admin design §5.5.4's wording, for a skill). */
  draftLead: {
    none: 'Saving keeps a draft. Publish it as a version, then serve it to the assistants that link the skill.',
    served: (label: string) => `Version ${label} stays served until you publish and serve another version.`,
    fromLatest: (label: string) => `No draft: the form shows version ${label}. Saving starts a draft from it.`,
    /** For a role that reads the skill but cannot edit it (#1317). */
    readOnly: (label: string | null) => (label ? `The form shows version ${label}.` : 'The skill has no published version yet.'),
  },
  /** A skill with a draft and no published version yet: nothing it changed from (#1317). */
  draftNew: 'Draft',
  draftSaved: 'The draft has been saved.',
  estimate: (questions: string, models: string, cost: string) => `Publishing starts a test run: ${questions} questions on ${models}, about ${cost}.`,
  estimateNoModels: 'Publishing starts a test run, but no active assistant links the skill, so it has no model to answer on.',
  estimateUnknown: (questions: string, models: string) => `Publishing starts a test run: ${questions} questions on ${models}. A model's price is unknown, so no cost is shown.`,
  expected: 'Expected answer (optional)',
  fieldLine: (field: string, message: string) => `${field}: ${message}`,
  /** The field a format rule names (`skill_format`), for the refusal's line. */
  fieldNames: {
    slug: 'Skill name for models', name: 'Name', description: 'Description', instructions: 'Instructions', license: 'Licence', files: 'Files',
    toolIds: 'Tools', testQuestions: 'Test questions', manifest: 'kalla.json', classification: 'Information class',
  } as Record<string, string>,
  fileContent: 'Content',
  fileField: (n: number) => `File ${n}`,
  filePath: 'Path',
  filePathHint: 'For example references/fees.md.',
  fileSize: (chars: string) => `${chars} characters`,
  files: 'Files',
  filesHint: 'Reference texts a model reads on demand: .md, .txt, .csv or .json under references/ or assets/, at most 20.',
  instructions: 'Instructions',
  instructionsHint: (tokens: string, chars: string) => `About ${tokens} tokens (estimated) · ${chars} of ${formatNumber(20_000)} characters`,
  instructionsLong: 'Above 12,000 characters the skill no longer fits the budget for including every skill’s instructions, so the assistant loads skills one at a time.',
  invalid: 'Publish would refuse the draft:',
  level: 'Information class',
  levelHint: 'At least the class of what the instructions say and of what a linked tool returns.',
  license: 'Licence (optional)',
  measureValue: (value: string, n: string) => `${value} of ${n} questions`,
  measures: { retrieval: 'retrieval', 'tool-use': 'tool use', restraint: 'restraint' } as Record<string, string>,
  modelCount: (n: number) => (n === 1 ? '1 model' : `${formatNumber(n)} models`),
  negative: 'The skill should not answer this question',
  newFile: 'New file',
  noFiles: 'No files.',
  noMeasure: 'No questions measure this',
  noQuestions: 'No test questions yet.',
  noVersions: 'No version yet. Publish the draft to make one.',
  notServed: 'Not served',
  platformBadge: 'Platform skill',
  prompt: 'Question',
  publish: 'Publish draft',
  publishConsequence: 'The version cannot be changed afterwards. Assistants keep the served version until you serve the new one.',
  publishLabel: 'Version',
  publishLabelHint: (latest: string | null) =>
    latest ? `MAJOR.MINOR.PATCH, greater than ${latest}.` : 'MAJOR.MINOR.PATCH, for example 1.0.0.',
  publishLabelInvalid: 'Enter the version as three numbers, for example 1.2.0.',
  publishTitle: 'Publish the draft as a version',
  published: (label: string) => `Version ${label} has been published. Serve it when you have read the test questions.`,
  publishedAt: 'When',
  publishedBy: 'Published by',
  question: (n: number) => `Question ${n}`,
  questions: 'Test questions',
  questionsCount: (total: number, negative: number) => `${total} ${total === 1 ? 'question' : 'questions'}, ${negative} it should not answer`,
  questionsHint: 'Publishing needs at least 5, one of them a question the skill should not answer. The test report uses them.',
  readOnly: 'You see this skill through a share: it is read only, and assistants use its served version.',
  refused: 'The change was refused',
  removeFile: (path: string) => `Remove ${path || 'the new file'}`,
  removeQuestion: (n: number) => `Remove question ${n}`,
  /** The gate's report arrives with the skill gate (tools design §3.7). */
  report: 'Test report',
  reportCompared: (label: string | null) => (label ? `Compared with version ${label}, the served one.` : 'No served version to compare with.'),
  reportFinished: (when: string) => `Finished ${when}.`,
  reportModel: (model: string) => `On ${model}`,
  reportNoModels: 'No active assistant links the skill, so the run had no model to answer on. Link it to an assistant and run again.',
  reportNone: 'This version has no test run yet. Run it to get a report.',
  reportRunning: (n: string) => `The test run is going: ${n} questions on each model. The report updates when it is done.`,
  /** The gate report (tools design §3.7, admin design §7.2). */
  reportVersion: 'Version',
  restraint: 'Restraint',
  retire: 'Retire',
  retireConsequence: 'A retired version can never be served again.',
  retireTitle: (label: string) => `Retire version ${label}?`,
  retiredDone: (label: string) => `Version ${label} has been retired.`,
  retrieval: 'Retrieval',
  retrievalValue: (recall: string, mrr: string) => `recall@10 ${recall} · MRR ${mrr}`,
  rollBack: 'Roll back',
  rollBackConsequence: (label: string) => `Every assistant that links the skill uses version ${label} again from its next question. Each is checked first.`,
  rollBackTitle: (label: string) => `Roll back to version ${label}?`,
  runAgain: 'Run again',
  runAgainStarted: 'A new test run has started.',
  serve: 'Serve',
  serveConsequence: (label: string) => `Every assistant that links the skill uses version ${label} from its next question. Each is checked first.`,
  serveFromReport: (label: string) => `Serve ${label}`,
  serveTitle: (label: string) => `Serve version ${label}?`,
  servedDone: (label: string) => `Version ${label} is served.`,
  servedState: 'Served',
  servedVersion: (label: string) => `Served: version ${label}`,
  sharedBadge: 'Shared with us',
  sharedBy: (who: string, when: string) => `Shared by ${who} on ${when}`,
  sharingLead: 'Assistants of the departments you choose may link the skill. Sharing never gives them its tools: each department needs its own grant.',
  sharingNone: 'There is no other department to share with.',
  sharingSaved: 'The share list has been saved.',
  state: 'State',
  tabs: { draft: 'Draft', versions: 'Versions', sharing: 'Sharing' },
  tabsLabel: 'Parts of the skill',
  tooFew: 'Too few questions to measure (fewer than 5)',
  toolUse: 'Tool use',
  tools: 'Tools',
  toolsLater: 'Tools are linked once tool servers are registered on the Tool servers page.',
  toolsLinked: (n: number) => `${n} ${n === 1 ? 'tool is' : 'tools are'} linked. Assistants that link the skill answer with the tools.`,
  toolsNone: 'No tools. The skill is know-how only: assistants that link it keep answering from their knowledge bases.',
  valid: 'The draft passes every check. You can publish it.',
  validate: 'Validate',
  version: 'Version',
  versionMenu: (label: string) => `Actions for version ${label}`,
  versionStates: { published: 'Published', retired: 'Retired' } as Record<string, string>,
  versionsLead: 'Every assistant that links the skill uses its served version. Serve a newer version, or roll back to an older one.',
  versionsLeadReadOnly: 'Every assistant that links the skill uses its served version.',
  warnings: 'Fix this before you publish',
  worse: 'Questions that got worse',
  worseLine: (question: string, model: string, measure: string) => `${question} (${measure}, ${model})`,
  worseNone: 'No question got worse.',
} as const

/** Skills on the assistant's Build tab (admin design §5.5.4; tools design §3.9, §5.1 layer 3). */
export const ASSISTANT_SKILLS = {
  add: 'Add skill',
  directTools: (n: number) => `${n} ${n === 1 ? 'tool is' : 'tools are'} linked directly.`,
  excluded: (n: number) => `${n} excluded`,
  hint: 'Know-how the assistant follows. A skill whose served version carries tools switches the assistant to answering with tools.',
  linkMenu: (name: string) => `Actions for ${name}`,
  modeProgressive: (tokens: string) =>
    `The skills’ instructions (about ${tokens} tokens) exceed the 4,000-token budget, so the model loads a skill when a question needs it (progressive).`,
  modeRag: 'Without tools every skill’s instructions go into each question; together they may be at most 6,000 tokens.',
  /** Static or progressive (tools design §3.9). */
  modeStatic: 'Every skill’s instructions go into each question (static).',
  moveDown: 'Move down',
  moveUp: 'Move up',
  none: 'No skill is linked.',
  notServed: 'not served',
  pickerAdd: (name: string) => `Add ${name}`,
  pickerEmpty: 'No served skill to add.',
  pickerTitle: 'Add a skill',
  platform: 'platform',
  remove: 'Remove',
  served: (label: string) => `version ${label}`,
  shared: 'shared',
  title: 'Skills',
  tokens: (tokens: string) => `about ${tokens} tokens`,
  tools: (used: number, total: number) => `${used} of ${total} ${total === 1 ? 'tool' : 'tools'}`,
  unknownSkill: 'A skill you cannot see',
  usesTools: 'Uses tools',
  usesToolsHint: 'A linked skill’s served version carries tools, so the assistant answers with tools (the agent loop).',
} as const

/** Tool servers (tools design §4.4, §4.5, §8.4; admin design §3.3): the list and the register form. */
export const TOOL_SERVERS = {
  activeLabel: 'Active',
  chooseDepartment: 'Choose a department',
  clearance: 'May receive conversations up to',
  clearanceHint: 'The highest information class of the conversations whose questions the server may see.',
  created: (name: string) => `The tool server ${name} has been registered. Discover its tools next.`,
  edit: 'Edit server',
  empty: 'No tool server you can see yet.',
  lastDiscovered: 'Last discovered',
  lead: 'MCP servers whose tools assistants and skills can use. A tool works only after two people have approved its definition and it is granted to a department.',
  leadReader: 'The tool servers with tools granted to your departments, and those you are a system owner of. Ask the platform team for a server or a grant.',
  levels: 'Information class',
  levelsText: (clearance: string, result: string) => `Receives up to ${clearance}, returns up to ${result}`,
  list: 'Tool servers',
  name: 'Name',
  nameRequired: 'Enter a name.',
  neverDiscovered: 'Never',
  ownerDepartment: 'Owner department',
  register: 'Register server',
  residency: 'Runs at',
  resultLevel: 'Returns data up to',
  resultLevelHint: 'The highest information class of what its tools return. An assistant below it cannot use the tools.',
  save: 'Save',
  saved: 'The tool server has been saved.',
  scope: 'Token scope',
  scopeHint: 'The scope Källa asks for when it fetches the server’s token (client credentials).',
  slug: 'Prefix for models',
  slugHint: 'Lowercase letters, digits and hyphens. Models see each tool as prefix_tool, so keep it short.',
  slugRequired: 'Enter a prefix.',
  state: 'State',
  stateTurnedOff: 'Turned off: no assistant can use its tools',
  states: { 'pending-approval': 'Waiting for approval', active: 'Active', disabled: 'Turned off' } as Record<string, string>,
  systemOwners: 'System owners',
  systemOwnersHint: 'The object ids (oid) of the people who own the system behind the tools, one per line. They give the second approval.',
  thirdParty: 'Returns text written by others',
  thirdPartyHint: 'Text from citizens, the web or other systems that a model could read as instructions. Turn off only for the municipality’s own data.',
  tools: 'Tools',
  toolsCount: (n: number, notActive: number) => `${n} ${n === 1 ? 'tool' : 'tools'}${notActive ? `, ${notActive} not active` : ''}`,
  url: 'Address',
  urlHint: 'The server’s MCP address: https, in the network for tool servers.',
  urlRequired: 'Enter the address.',
} as const

/** A tool server's page (tools design §4.4, §4.5, §8.4): tools, approvals, grants, pre-registrations and observations. */
export const TOOL_SERVER = {
  access: 'Access',
  actions: 'Actions',
  address: 'Address',
  allDepartments: 'All departments',
  allowed: 'Allowed',
  checkFailed: (reason: string) => `The check could not reach the server: ${reason}.`,
  checkNotRegistered: 'The server is not in the tool catalog yet: discover its tools first, then check it.',
  checkNow: 'Check now',
  checked: (r: { listed: number; repinned: string[]; disabled: string[]; added: string[] }) =>
    [
      `Checked: the server lists ${r.listed} ${r.listed === 1 ? 'tool' : 'tools'}.`,
      r.repinned.length ? `Moved to the pre-registered definition: ${r.repinned.join(', ')}.` : '',
      r.disabled.length ? `Turned off after an unexpected change: ${r.disabled.join(', ')}.` : '',
      r.added.length ? `New, waiting for approval: ${r.added.join(', ')}.` : '',
    ].filter(Boolean).join(' '),
  definition: 'Definition',
  definitionFor: (name: string) => `Show the definition of ${name}`,
  details: 'Server',
  discover: 'Discover tools',
  discovered: 'The tools have been discovered. New tools wait for approval.',
  grantedTo: (n: number) => `${n} ${n === 1 ? 'department' : 'departments'}`,
  grants: 'Access',
  grantsFor: (name: string) => `Access to ${name}`,
  instructions: 'The server’s instructions',
  instructionsHint: 'Shown to approvers only. Models never see them.',
  lastDiscovered: 'Last discovered',
  levels: 'Information class',
  more: 'Show more',
  no: 'No',
  noInstructions: 'The server sends no instructions.',
  noObservations: 'Nothing differed.',
  noPreRegistrations: 'No planned change waits.',
  noTools: 'No tools yet. Discover them to register what the server lists.',
  notAllowed: 'Not allowed',
  observationKinds: {
    changed: 'Definition changed', removed: 'Tool removed', added: 'New tool', 'instructions-changed': 'Instructions changed',
  } as Record<string, string>,
  observations: 'Seen by the tool hub',
  observationsLead: 'What a process saw that differed from the approved definitions, newest first.',
  observedTool: (name: string | null) => name ?? 'The server',
  owner: 'Owner department',
  ownerBadge: 'You are a system owner',
  preApproved: (when: string) => `Approved on ${when}; moves when the server serves it`,
  preRegisteredBy: (who: string, when: string) => `Uploaded by ${who} on ${when}`,
  preRegistrations: 'Planned changes',
  preRegistrationsLead: 'Before a release changes tool definitions, a system owner uploads its tools/list here and one platform admin approves it. The definition then moves when the server serves it, without turning the tool off.',
  preWaiting: 'Waiting for a platform admin’s approval',
  protocol: 'MCP version',
  residency: 'Runs at',
  review: 'Review',
  reviewFor: (name: string) => `Review the definition of ${name}`,
  risk: 'Kind',
  riskLevels: { read: 'Reads only', write: 'Changes data' } as Record<string, string>,
  systemOwners: 'System owners',
  test: 'Test connection',
  testChanged: 'changed',
  testFailed: (reason: string) => `The connection failed: ${reason}.`,
  testInstructionsChanged: 'The server’s instructions have changed since the last discovery.',
  testNew: 'new',
  testOk: (n: number) => `Connected. The server lists ${n} ${n === 1 ? 'tool' : 'tools'}; nothing was stored.`,
  testSame: 'as approved',
  testTitle: 'Connection test',
  testTool: (name: string) => name,
  thirdParty: 'Text written by others',
  tool: 'Tool',
  toolState: 'State',
  toolStates: {
    active: 'Active', 'pending-approval': 'Waiting for approval', 'disabled-changed': 'Off: definition changed', removed: 'Removed by the server',
  } as Record<string, string>,
  tools: 'Tools',
  toolsLead: 'Each tool is callable only at its approved definition. A changed definition turns the tool off until two people approve it again.',
  toolsReader: 'The tools granted to your departments. Assistants of those departments can link them.',
  upload: 'Upload planned tools/list',
  uploadHint: 'The golden file of the coming release: the result object { "tools": [...] } or its array. Only tools already registered, active and approved.',
  uploadInvalid: 'This is not JSON. Paste the file’s content as it is.',
  uploadLabel: 'tools/list (JSON)',
  uploadTitle: 'Upload a planned tools/list',
  uploaded: 'The planned change has been uploaded. A platform admin approves it next.',
  waiting: (n: number) => `${n} ${n === 1 ? 'definition waits' : 'definitions wait'} for approval`,
  yes: 'Yes',
} as const

/** The definition drawer (tools design §4.4, §4.5): what the model reads, the warnings, the diff, the approvals. */
export const TOOL_DEFINITION = {
  addedLine: 'added',
  annotations: 'Annotations',
  approvalKinds: { 'platform-admin': 'Platform admin (security)', 'system-owner': 'System owner (correctness)' } as Record<string, string>,
  approvals: 'Approvals',
  approvalsLead: 'A new or changed definition needs two approvals by two different people; a planned change needs one platform admin.',
  approve: 'Approve',
  approveAs: (kind: string) => `Approve as ${kind}`,
  approved: 'Your approval has been recorded.',
  approvedBy: (who: string, when: string) => `${who} on ${when}`,
  brokenLine: (name: string, problems: string) => `${name}: ${problems}`,
  captured: 'Captured',
  comment: 'Comment (optional)',
  description: 'Description',
  diff: 'What changed from the approved definition',
  diffField: { title: 'Title', description: 'Description', inputSchema: 'Input schema', annotations: 'Annotations' } as Record<string, string>,
  diffNone: 'Nothing the model reads changed (only formatting or other members).',
  hash: 'Fingerprint',
  inputSchema: 'Input schema',
  kindAdmin: 'platform admin',
  kindOwner: 'system owner',
  noAnnotations: 'None.',
  noDescription: 'No description.',
  noWarnings: 'No warnings.',
  notYet: 'Not yet',
  pending: 'Waiting for approval',
  pinned: 'Approved definition',
  pinnedNow: 'Both approvals are in: the tool now uses this definition.',
  preRegistered: 'Planned change',
  readOnlyConfirm: 'I have checked that the tool only reads and changes nothing',
  readOnlyRequired: 'Confirm that the tool only reads.',
  readerNote: 'You see the approved definition because the tool is granted to your department.',
  removedLine: 'removed',
  risk: 'Kind',
  standsForOwner: 'The system owner’s upload stands for this approval',
  superseded: 'Older than the approved definition',
  title: (name: string) => `Definition of ${name}`,
  titleField: 'Title',
  unknownWarning: (code: string, where: string) => `${where}: ${code}`,
  warningKinds: {
    instruction_word: (where: string, match: string | null) => `${where}: the word “${match ?? ''}” can read as an instruction to a model`,
    url: (where: string, match: string | null) => `${where}: an address (${match ?? ''})`,
    base64: (where: string) => `${where}: a long run of encoded text`,
    invisible_character: (where: string) => `${where}: an invisible character`,
    long_description: (where: string, match: string | null) => `${where}: ${match ?? 'more than 1,024'} characters, above 1,024`,
  } as Record<string, (where: string, match: string | null) => string>,
  warnings: 'Check the text before you approve',
  warningsLead: 'Heuristic warnings: text that may read as instructions to a model. They never refuse; you decide.',
  withdraw: 'Withdraw',
  withdrawConsequence: 'An approved tool is turned off at once, and the assistants that use it lose it until it is approved again.',
  withdrawFor: (kind: string) => `Withdraw the ${kind} approval`,
  withdrawTitle: 'Withdraw the approval?',
  withdrawn: 'The approval has been withdrawn.',
  withdrawnAffected: (names: string) => `The approval has been withdrawn. These assistants lost the tool: ${names}.`,
  writeTool: 'The tool says it changes data. Write tools are not enabled, so it cannot be approved.',
} as const

/** A tool's access (tools design §4.5, §5.5): allowed, its departments and its rate limits; the grants are a platform admin's. */
export const TOOL_GRANTS = {
  add: 'Grant to department',
  allDepartments: 'Every department',
  allDepartmentsHint: 'Every department may link the tool, now and later.',
  allowed: 'Allowed',
  allowedHint: 'Only an approved tool that reads only can be allowed.',
  callsPerMinute: 'Calls per minute, all users',
  callsPerMinutePerUser: 'Calls per minute per user',
  choose: 'Choose a department',
  departments: 'Departments',
  grant: 'Grant',
  granted: (name: string) => `Granted to ${name}.`,
  grantedBy: (who: string, when: string) => `Granted by ${who} on ${when}`,
  grantedOn: (when: string) => `Granted on ${when}`,
  inUse: 'Still used:',
  noGrants: 'Not granted to any department.',
  rangeInvalid: (min: number, max: number) => `Enter a whole number from ${formatNumber(min)} to ${formatNumber(max)}.`,
  revoke: 'Revoke',
  revokeFor: (name: string) => `Revoke the grant to ${name}`,
  revoked: (name: string) => `The grant to ${name} has been revoked.`,
  save: 'Save',
  saved: 'The tool’s access has been saved.',
  title: (name: string) => `Access to ${name}`,
} as const

/** Tools on the assistant's Build tab (B-98; tools design §5.1 layer 2, §6.5): direct links and the agent loop's limits. */
export const ASSISTANT_TOOLS = {
  add: 'Add tool',
  count: (n: number) => `${n} of 20`,
  hint: 'Tools the assistant may call directly, without a skill. Any tool switches the assistant to answering with tools (the agent loop).',
  limitHint: (def: string, cap: string) => `Default ${def}, at most ${cap}`,
  limitInvalid: (min: string, max: string) => `Enter a number from ${min} to ${max}.`,
  limits: 'Limits of the agent loop',
  limitsLead: 'Each question stops calling tools at the first limit reached, then answers. You can lower the defaults; only a platform admin raises them, up to the platform’s caps.',
  limitsLeadAdmin: 'Each question stops calling tools at the first limit reached, then answers. Above the defaults is allowed up to the platform’s caps.',
  maxCostUsd: 'Cost per question (USD)',
  maxParallelCalls: 'Calls at the same time',
  maxSeconds: 'Seconds per question',
  maxToolCalls: 'Tool calls per question',
  none: 'No tool is linked directly.',
  notUsable: 'not usable: not active, not allowed or not granted',
  pickerAdd: (name: string) => `Add ${name}`,
  pickerEmpty: 'No tool to add. Ask the platform team for a grant.',
  pickerLead: 'Active, allowed tools granted to the assistant’s department.',
  pickerTitle: 'Add a tool',
  remove: (name: string) => `Remove ${name}`,
  title: 'Tools',
  unknownTool: 'A tool you cannot see',
} as const

/**
 * The admin assistant's panel (admin design §18.9): the top-bar button, the panel's header, the page context, the starter
 * prompts, the composer and an answer's activity and caption. Its error sentences are in messages.ts.
 */
export const ADMIN_ASSISTANT = {
  answer: 'Answer',
  answerReady: 'The answer is ready.',
  askAgain: 'Ask again',
  button: 'Assistant',
  /**
   * The caption's first line, as the test panel's (`ASSISTANT.gateway`) with the tokens in place of the time; the cost
   * goes on a second line in the test panel's words (`ASSISTANT.testCost`).
   */
  caption: (model: string, residency: string, tokens: string) => `${model} · ${residency} · ${tokens} tokens`,
  charactersLeft: (n: string) => `${n} characters left`,
  checked: (n: number) => (n === 1 ? 'Checked 1 item' : `Checked ${formatNumber(n)} items`),
  close: 'Close the assistant',
  contextObject: (name: string, type: string) => `Context: ${name} (${type})`,
  /** The page-context chip: what the next question is sent with. */
  contextPage: (title: string) => `Context: ${title}`,
  contextThisPage: 'Context: this page',
  contextTypes: { assistant: 'assistant', collection: 'knowledge base', source: 'source', run: 'run' } as Record<AdminAssistantEntityType, string>,
  /** The object's name is not loaded (yet). */
  contextUnnamed: (type: string) => `Context: this ${type}`,
  empty: 'Ask about your knowledge bases, assistants, runs and costs.',
  input: 'Ask the assistant',
  inputHint: 'Enter sends the question; Shift and Enter start a new line.',
  newChat: 'New chat',
  paletteDescription: 'Ask about your knowledge bases, assistants, runs and costs.',
  paletteKeywords: ['ask', 'chat', 'question', 'help'],
  placeholder: 'Ask a question',
  /** The panel's accessible name, docked and as a drawer. */
  region: 'Admin assistant',
  removeContext: 'Remove the context',
  /** Where an answer ran (§18.9: *EU* or *On-prem*); an unknown one is shown as written. */
  residency: { Eu: 'EU', OnPrem: 'On-prem' } as Record<string, string>,
  resize: 'Resize the assistant panel',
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
  send: 'Send',
  /** The shell's second skip link: opens the panel and puts focus in its input. */
  skipLink: 'Open assistant',
  starters: {
    attention: 'What needs attention today?',
    reviewInstructions: 'Review these instructions for clarity',
    failsToAnswer: 'What does this assistant fail to answer?',
    failedDocuments: 'Why did the last sync have failed documents?',
    pausedSources: 'Which sources are paused or failing?',
    costs: 'Show our department’s costs this month',
    whoCanUse: 'Who can use this assistant, and why might someone be refused?',
  },
  startersLabel: 'Suggested questions',
  stop: 'Stop',
  stopped: 'Stopped before the answer was finished.',
  tightened: 'On-prem only for the rest of this chat (sensitive content)',
  title: 'Assistant',
  transcript: 'Conversation',
  /** The activity line before the first status arrives. */
  working: 'Working on it…',
  yourQuestion: 'Your question',
} as const

/**
 * The Settings page's *Admin assistant* section (admin design §18.6, §18.9): the model, the ceiling, the gateway key and the
 * limits per question. The off line and the sentence beside the ceiling are §18.9's, word for word. The ceilings' names are
 * `ADMIN_ASSISTANT.residency`.
 */
export const ADMIN_ASSISTANT_SETTINGS = {
  ceiling: 'Ceiling',
  ceilingHelp: {
    Eu: 'Models in data centres in the EU.',
    OnPrem: 'Models on the municipality’s own servers. Needs an on-prem model that can use tools.',
  } as Record<string, string>,
  ceilingNote: 'The assistant sends names, crawled text and usage figures to this model. Choose EU only when your data protection assessment covers it.',
  costRange: 'Enter an amount from 0 to 0.25.',
  handbook: 'Search the handbook',
  /** The *Handbook* switch (admin design §19.1), always shown; on by default. */
  handbookGroup: 'Handbook',
  handbookNote: 'The assistant searches the handbook before it explains how the platform works, and Help has a search box. Off, the Help pages stay.',
  handbookSwitchOff: 'The assistant and Help stop searching the handbook',
  handbookSwitchOn: 'The assistant and Help can search the handbook',
  key: 'Key',
  keyGroup: 'AI gateway key',
  keyGroupHint: 'Without a key the calls run as the admin service’s own key. A key of its own gives the assistant a budget and a rate limit in the AI gateway.',
  keyNone: 'None (the admin service’s own key)',
  /** A key in the picker, with the department it is assigned to. */
  keyOption: (name: string, department: string) => `${name} (${department})`,
  limitsGroup: 'Limits per question',
  limitsGroupHint: 'When one is reached, the assistant answers with what it has found so far.',
  maxCostUsd: 'Estimated model cost',
  maxCostUsdHint: 'Default 0.05, at most 0.25.',
  maxCostUsdUnit: 'USD',
  maxSeconds: 'Time until the answer starts',
  maxSecondsHint: 'Default 60, at most 120.',
  maxSecondsUnit: 'seconds',
  maxToolCalls: 'Tool calls',
  maxToolCallsHint: 'Default 8, at most 20.',
  maxToolCallsUnit: 'calls',
  model: 'Model',
  modelGroup: 'Model and ceiling',
  modelGroupHint: 'Both are needed to switch the assistant on.',
  modelHint: 'Models that can use tools. One the gateway key may not use cannot be chosen.',
  noKeys: 'No department has an AI gateway key for this platform yet.',
  /** A model of the mirror without a residency within the chosen ceiling. */
  notAtCeiling: (ceiling: string) => `Not offered at ${ceiling}`,
  off: 'The assistant is off until a model and a ceiling are chosen.',
  switchOff: 'Switch off',
  switchOffHint: 'Clears the model and the ceiling. Save to switch the assistant off.',
  switchesOff: 'The assistant switches off for everyone',
  /** The save bar's consequence (admin §5.12 rule 7). */
  switchesOn: 'The Assistant button appears in the top bar',
  /** A limit outside its range (V30), as the server checks it. */
  wholeNumber: (max: number) => `Enter a whole number from 1 to ${max}.`,
  writes: 'Let the assistant propose changes',
  /** The *Writes* switch (admin design §18.11), shown while the assistant is on; off by default. */
  writesGroup: 'Changes',
  writesNote: 'The assistant can then propose changes; each one is shown first and runs only when the person confirms it, as that person.',
  writesSwitchOff: 'The assistant stops proposing changes',
  writesSwitchOn: 'The assistant can propose changes from the next question',
} as const

/**
 * The admin assistant's proposal card (admin design §18.13). The title, the change labels and the warnings are the
 * server's fixed texts; these are the card's own words around them.
 */
export const ADMIN_ASSISTANT_CARD = {
  added: 'Added:',
  after: 'After',
  /** The polite log's one announcement when a turn ends with a card; `title` is the server's (*Pause this source?*). */
  announced: (title: string) => `The assistant proposes a change: ${title} Review it in the conversation, then apply or reject it.`,
  applied: 'Applied.',
  apply: 'Apply',
  applying: 'Applying…',
  before: 'Before',
  changed: 'Changed by someone else since this was proposed. Nothing was changed.',
  /** The changes table's caption (read by screen readers) and its two column headers. */
  changes: 'Proposed changes',
  /** A value that is empty before or after the change. */
  empty: 'Not set',
  expired: 'Expired. Nothing was changed.',
  /** The quiet line while the card waits, from `expiresAt`. */
  expiresIn: (minutes: number) => (minutes <= 1 ? 'Expires within a minute' : `Expires in ${formatNumber(minutes)} minutes`),
  /** The caption, shown, of a card whose rows all keep their value. */
  noChanges: 'Nothing here would change. The values as they are now:',
  /** Before the refusal's sentence (messages.ts). */
  notApplied: 'Not applied.',
  previewAgain: 'Preview again',
  reject: 'Reject',
  rejected: 'Rejected. Nothing was changed.',
  rejecting: 'Rejecting…',
  /** A long text's diff: the sign before each line is shown, the word is read. */
  removed: 'Removed:',
  replaced: 'Replaced by a newer proposal. Nothing was changed.',
  showAll: (n: number) => `Show all ${formatNumber(n)} lines`,
  showFewer: 'Show fewer lines',
  /** Before the target's link. */
  target: 'Applies to',
  unchanged: (n: number) => (n === 1 ? '1 unchanged line' : `${formatNumber(n)} unchanged lines`),
  /** Read before each warning, which is never shown by its colour alone. */
  warning: 'Warning:',
} as const

/**
 * A detail page whose object the assistant changed while the page has unsaved edits (admin design §18.13): the page keeps
 * the edits and says so instead of loading over them.
 */
export const CHANGED_ELSEWHERE = {
  body: 'A change you applied through the assistant changed this page. Your unsaved changes are kept, but saving them will be refused until you reload.',
  reload: 'Discard my changes and reload',
  title: 'This was changed elsewhere',
} as const
