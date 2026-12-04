// Everything the website says that is not a Markdown page. The documentation pages themselves are the Markdown files
// listed in DOCS; the build renders them, so the repository and the website never disagree. The build and the styles
// are the gateway's site (github.com/thekim1/fors, site/), adapted.

export const GH = 'https://github.com/thekim1/kalla'
export const GATEWAY_SITE = 'https://thekim1.github.io/fors/'

/**
 * Documentation sidebar, grouped by reader as docs/README.md is (its Overview is Get started here, its Install is
 * Deploy), with the changelog under Reference. `source` is relative to the repository root; `slug` is the page's URL
 * under /docs/.
 */
export const DOCS = [
  { group: 'Get started', items: [
    { slug: '', title: 'Introduction', source: 'docs/introduction.md', lead: 'What Källa does, the services a deployment runs, where the project stands and where to go next.' },
    { slug: 'how-it-works', title: 'How it fits together', source: 'docs/how-it-works.md', lead: 'Knowledge bases, assistants, skills and tools, apps and keys, gateway keys and sign-in, MCP, and where the data is kept.' },
  ] },
  { group: 'Deploy', items: [
    { slug: 'compose-quick-start', title: 'Quick start with Compose', source: 'docs/compose-quick-start.md', lead: 'From an empty Linux host to a first knowledge base: the gateway and Källa on one machine.' },
    { slug: 'production-setup', title: 'Production setup', source: 'docs/production-setup.md', lead: 'The Compose reference: prerequisites, sizing, every install option, gateway keys, backups, internal TLS and the reverse proxy.' },
    { slug: 'portainer', title: 'Portainer', source: 'docs/portainer.md', lead: 'Källa and the gateway as one Portainer stack: a first deploy and each upgrade in one update.' },
    { slug: 'kubernetes', title: 'Kubernetes', source: 'docs/kubernetes.md', lead: 'Kustomize manifests with the same services, settings and secrets as the Compose setup.' },
    { slug: 'keycloak', title: 'Sign-in', source: 'docs/keycloak.md', lead: 'Sign-in with Keycloak, Entra ID or AD FS: the clients, the setup wizard, roles from groups, MCP clients and the tool identity.' },
    { slug: 'optional-components', title: 'Optional components', source: 'docs/optional-components.md', lead: 'The malware scan, the renderer, rerank, telemetry and Open WebUI, each switched on for Compose, Portainer and Kubernetes.' },
    { slug: 'network-and-ports', title: 'Network and ports', source: 'docs/network-and-ports.md', lead: 'Every listener, outbound destination and internal port per setup, for the firewall and proxy teams.' },
  ] },
  { group: 'Run it', items: [
    { slug: 'runbook', title: 'Runbook', source: 'docs/runbook.md', lead: 'Day-to-day operation: daily checks, updates and restarts, crawl politeness, new departments and incidents.' },
    { slug: 'backup-and-restore', title: 'Backup and restore', source: 'docs/backup-and-restore.md', lead: 'Backups, the point-in-time restore and its drill, key escrow and the upload copy.' },
    { slug: 'secrets-and-certificates', title: 'Secrets and certificates', source: 'docs/secrets-and-certificates.md', lead: 'What expires, what may be rotated and how, and what must never be regenerated.' },
    { slug: 'upgrade-guide', title: 'Upgrade guide', source: 'docs/upgrade-guide.md', lead: 'The upgrade procedure every release uses, image pins, superuser steps and rolling back, then what each release adds.' },
    { slug: 'zero-downtime-updates', title: 'Updates without downtime', source: 'docs/zero-downtime-updates.md', lead: 'Two instances behind a load balancer, replaced one at a time.' },
  ] },
  { group: 'Admin and compliance', items: [
    { slug: 'admin-assistant', title: 'Admin assistant', source: 'docs/admin-assistant.md', lead: 'The admin UI\'s chat assistant: what it can do, what it sends to the model, switching it on and operating it.' },
    { slug: 'tools', title: 'Tools', source: 'docs/tools.md', lead: 'Hosted MCP servers and the platform\'s own /mcp: deploying, registering, approving, granting and operating them.' },
    { slug: 'costs', title: 'Costs', source: 'docs/costs.md', lead: "Källa's cost figures beside the gateway's, why they differ, and gateway keys and budgets." },
    { slug: 'public-records', title: 'Public-records requests', source: 'docs/public-records.md', lead: 'How a request for a conversation is handled today, and what Open WebUI allows.' },
    { slug: 'security-events', title: 'Security events', source: 'docs/security-events.md', lead: 'The events the services log for a SIEM, with stable ids and what to do about each.' },
    { slug: 'accessibility-statement', title: 'Accessibility statement', source: 'docs/accessibility-statement.md', lead: 'A draft for the pilot: automated evidence and outstanding manual checks.' },
  ] },
  { group: 'Develop', items: [
    { slug: 'local-development', title: 'Local development', source: 'docs/develop/local-development.md', lead: 'Run the full stack with Aspire, demo data, the fake gateway and the test users, and run the tests.' },
    { slug: 'ci-runner', title: 'CI runner', source: 'docs/develop/ci-runner.md', lead: 'The machine that runs the CI workflows, and working with the workflows.' },
  ] },
  { group: 'Reference', items: [
    { slug: 'changelog', title: 'Changelog', source: 'CHANGELOG.md', lead: 'Changes per release.' },
  ] },
]

/**
 * The handbook (admin design §19.4: the website publishes the same files as Help), one sidebar group per folder of
 * handbook/, each page titled by its front matter, under /docs/handbook/<folder>/<name>/. A folder without pages is left
 * out. Its operations pages are the DOCS pages above (handbook/README.md), so a handbook link to docs/<name>.md opens them.
 */
export const HANDBOOK = {
  dir: 'handbook',
  groups: [
    { folder: 'pages', group: 'Handbook: pages' },
    { folder: 'tasks', group: 'Handbook: tasks' },
    { folder: 'concepts', group: 'Handbook: concepts' },
    { folder: 'troubleshooting', group: 'Handbook: troubleshooting' },
    { folder: 'reference', group: 'Handbook: reference' },
  ],
}

/** Folders copied as they are, so Markdown can link to them. */
export const DOC_ASSETS = []

export const SDK = [
  { id: 'python', label: 'Python', code: `import os
from openai import OpenAI

client = OpenAI(
    base_url="https://rag.example.se/v1",
    api_key=os.environ["KALLA_KEY"],   # an app key from the admin UI
)

reply = client.chat.completions.create(
    model="bygglov",                     # an assistant, by its slug
    messages=[{"role": "user", "content": "Behöver jag bygglov för en altan?"}],
    extra_body={"kalla": {"related_documents": 5, "follow_ups": 3}},
)
print(reply.choices[0].message.content)  # cited: … [1]` },
  { id: 'node', label: 'Node.js', code: `import OpenAI from "openai";

const client = new OpenAI({
  baseURL: "https://rag.example.se/v1",
  apiKey: process.env.KALLA_KEY,
});

const stream = await client.chat.completions.create({
  model: "bygglov",
  stream: true,
  messages: [{ role: "user", content: "Behöver jag bygglov för en altan?" }],
});
for await (const chunk of stream) {
  process.stdout.write(chunk.choices[0]?.delta?.content ?? "");
  if (chunk.kalla) console.log(chunk.kalla);  // outcome, sources, follow-ups
}` },
  { id: 'curl', label: 'curl', code: `curl https://rag.example.se/v1/retrieve \\
  -H "Authorization: Bearer $KALLA_KEY" \\
  -H "Content-Type: application/json" \\
  -d '{"query":"bygglov altan","collections":["bygg-och-miljo"]}'

# Hybrid search without an answer: chunks, scores, the
# heading path and each document's modified and checked dates` },
]

export const ENDPOINTS = ['/v1/chat/completions', '/v1/models', '/v1/feedback', '/v1/retrieve', '/v1/collections', '/v1/documents/{id}']

export const PROOF = [
  { value: 'Every', label: 'answer cited', sub: 'Numbered sources, each with its date and when it was last checked' },
  { value: '1', label: 'way to a model', sub: 'Every model call goes through Fors, under a residency ceiling' },
  { value: '14 days', label: 'to roll back', sub: 'A published knowledge base can go back to its previous version' },
  { value: 'Nightly', label: 'evaluation', sub: 'Test questions run every night, with an alert when recall@10 drops' },
]

export const PILLARS = [
  { icon: 'format_quote', tone: 'ok', title: 'Answers you can check', body: 'Every claim points to a numbered source, with the page\'s date and when it was last checked. When the sources have no answer, the assistant says so and names who to contact.', points: ['Citations and related documents', '"Not found" instead of a guess', 'A hand-off to support with a short summary'] },
  { icon: 'travel_explore', tone: 'accent', title: 'Knowledge that keeps up', body: 'Crawls follow robots.txt and sitemaps, check pages for changes and removals, and render JavaScript pages when needed. Uploaded files are virus-scanned before they are read.', points: ['Web pages, PDF, Office, images and scans (OCR)', 'Personal data found and flagged', 'Preview, evaluate, then publish'] },
  { icon: 'shield_lock', tone: 'warn', title: 'Built for a municipality', body: 'Runs on your own servers, behind your own login. Each department owns its knowledge bases and assistants, and pays for its model use through its own gateway key.', points: ['Residency ceilings: on-prem, EU', 'Sign-in with Keycloak, Entra ID or AD FS', 'Audit log and security events for your SIEM'] },
]

/** Screenshots from a local stack with demo content (site/public/screenshots, each in light, dark and Lumen). */
export const UI_SHOTS = [
  { file: 'knowledge-base', alt: 'A knowledge base\'s overview: its contact, the assistants that use it, documents, last fetch, quality and cost', title: 'Knowledge bases', body: 'Sources, fetches, test questions and quality, then publish, with what it costs.' },
  { file: 'assistant', alt: 'An assistant\'s draft: its instructions in Swedish and the knowledge base it searches', title: 'Assistants', body: 'Instructions, knowledge bases and answer settings, with a test panel and versions.' },
  { file: 'map', alt: 'The map: each department\'s knowledge bases, the assistants that use them, the channel and who is responsible', title: 'Map', body: 'Who owns what: from a knowledge base to the assistant and the channel that offers it.' },
]

export const DEPLOYS = [
  { icon: 'deployed_code', title: 'Docker Compose', body: 'One service file and one bootstrap. The gateway and Källa on one host, from two downloads and two setup wizards.', meta: 'deploy/compose.rag.yaml', href: 'docs/compose-quick-start/' },
  { icon: 'web', title: 'Portainer', body: 'Källa and the gateway as one stack, every image pinned by digest. A new stack needs one typed value.', meta: 'compose.portainer.yaml', href: 'docs/portainer/' },
  { icon: 'hub', title: 'Kubernetes', body: 'Kustomize manifests with the same services, settings and secrets, and the same bootstrap.', meta: 'deploy/kubernetes', href: 'docs/kubernetes/' },
]

export const PATHS = [
  { id: 'local', title: 'Try it locally', body: 'Docker and Aspire. Demo data, a fake gateway and test users.', icon: 'laptop_mac',
    prereqs: ['.NET SDK 10.0', 'Aspire 13.6', 'Docker 28+', 'Node 22+', 'uv'],
    steps: [
      { title: 'Clone the repository', body: 'Install the admin UI packages once, and enable the pre-commit hook.', shell: 'bash', code: `git clone ${GH}.git
cd kalla-platform
(cd src/admin-ui && npm ci)
git config core.hooksPath .githooks` },
      { title: 'Start the stack', body: 'Aspire starts Postgres, Keycloak, the fake gateway, the parser, ClamAV, the renderer, the services, the admin UI and Open WebUI. Demo data is on by default.', shell: 'PowerShell', code: `.\\scripts\\Start-Dev.ps1          # with demo data
.\\scripts\\Start-Dev.ps1 -Empty   # empty database, only the test users`, note: 'Or run aspire run (or dotnet run --project src/Kalla.AppHost). The Aspire dashboard is at https://localhost:17470.' },
      { title: 'Sign in to the admin UI', body: 'Open https://localhost:5174 and sign in as one of the Keycloak test users. Their password is the dev-user-password parameter in the AppHost\'s user secrets; the dashboard shows it.' },
      { title: 'Ask a question', body: 'Open WebUI is at http://localhost:7410, with the demo assistants as models. The fake gateway answers instantly, so you see the whole path: search, citations and the answer.' },
    ] },
  { id: 'production', title: 'Deploy a release', body: 'A Linux Docker host, Fors and your own login provider.', icon: 'dns',
    prereqs: ['Linux + Docker 28+', 'Compose 2.33.1+', '8 cores, 20 GB RAM (with the gateway)', 'An OIDC provider', 'Fors'],
    steps: [
      { title: 'Set up the gateway', body: 'Källa calls every model through Fors, the LLM gateway. Install its release first and finish its setup wizard.', shell: 'bash', code: `curl -fsSLO https://github.com/thekim1/fors/releases/download/vX.Y.Z/fors-X.Y.Z.tar.gz
tar -xzf fors-X.Y.Z.tar.gz && cd fors-X.Y.Z
sudo ./deploy/init-deployment.sh --gateway-host <host> --admin-host <host> --bind 0.0.0.0 --yes
sudo docker compose -f deploy/compose.prod.yaml --env-file deploy/.env up -d --wait` },
      { title: 'Download Källa and let the gateway create its keys', body: 'The release ships a manifest that the gateway applies: an integration Kalla with the three credential keys rag-api, rag-admin and rag-worker, which kalla-api, kalla-admin and kalla-worker call it with.', shell: 'bash', code: `curl -fsSLO ${GH}/releases/download/vX.Y.Z/kalla-X.Y.Z.tar.gz
tar -xzf kalla-X.Y.Z.tar.gz
sudo install -m 644 kalla-X.Y.Z/deploy/portainer/integration-manifest.json \\
  fors-X.Y.Z/deploy/integration-manifests/kalla.json`, note: 'Källa\'s images on ghcr.io are public: no docker login is needed.' },
      { title: 'Start Källa', body: 'The script writes deploy/.env; the first start creates the certificates and secrets and lists what is still missing.', shell: 'bash', code: `cd kalla-X.Y.Z
sudo ./deploy/init-deployment.sh --api-host <host> --admin-host <host> \\
  --gateway-url https://<host>:8443 --gateway-ca-file ../fors-X.Y.Z/deploy/certs/ca.pem \\
  --gateway-secrets-dir ../fors-X.Y.Z/deploy/integration-secrets --backup-target local
sudo docker compose --env-file deploy/.env up -d --wait` },
      { title: 'Finish the setup wizard, then add content', body: 'Read the setup code from kalla-admin\'s log, open https://<host>:9543/setup and set sign-in with a test sign-in. Then follow Get started on the admin UI\'s Home: a knowledge base, a source, the first fetch, test questions, publish, an assistant.' },
    ] },
]

export const GLOSSARY = [
  ['Knowledge base', 'A collection of sources (websites, URL lists, uploaded files) that is fetched, processed, evaluated and published together.'],
  ['Source', 'Where a knowledge base\'s documents come from: a crawl of a site, a list of URLs or uploads.'],
  ['Assistant', 'What a user chats with: instructions, the knowledge bases it may search and its answer settings. Clients ask for it by its slug as the model.'],
  ['Publish', 'Makes a knowledge base\'s or an assistant\'s new version the one that answers; the previous version can come back within 14 days.'],
  ['Citation', 'A numbered reference in the answer to the chunk it came from, with the document\'s date and when it was last checked.'],
  ['Residency ceiling', 'The furthest a model call may go: on-prem or EU. The gateway refuses any route above it.'],
  ['Embedding profile', 'The embedding model and vector size a knowledge base is indexed with.'],
]
