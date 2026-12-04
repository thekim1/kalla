import { describe, expect, it } from 'vitest'
import type { RouteRecordRaw } from 'vue-router'
import generateRaw from '../../../../scripts/handbook/generate.py?raw'
import assistantViewRaw from '@/views/AssistantView.vue?raw'
import collectionViewRaw from '@/views/CollectionView.vue?raw'
import clientsViewRaw from '@/platform/ClientsView.vue?raw'
import skillViewRaw from '@/views/SkillView.vue?raw'
import type { HandbookFile } from '@/api/types'
import { resourceById } from '@/platform/resources'
import { routes } from '@/router'
import { ROUTES_WITHOUT_HELP, helpContents, helpImage, helpLocation, helpPagePath, helpTarget, pagePathOf, stripFrontMatter } from './help'

// The handbook's files as the repository holds them (admin design §19.2), by their bundle path: the page files Help
// links to. The manifest is written only into a bundle (#1324), so the spec reads the folder itself.
const HANDBOOK = '../../../../handbook/'
const bundled = new Set(Object.keys(import.meta.glob('../../../../handbook/**/*.md')).map((k) => k.slice(HANDBOOK.length)).filter((p) => p !== 'README.md'))

/** The tabs of each router route whose page has them, read from where the views take them, as generate.py's view_tabs does. */
const constTabs = (source: string) => [...(/const TABS: \[Tab, \.\.\.Tab\[\]\] = \[([^\]]*)\]/.exec(source)?.[1] ?? '').matchAll(/'([\w-]+)'/g)].map((m) => m[1]!)
const models = resourceById('gateway-models')!.tabs!
const TABS: Record<string, string[]> = {
  assistant: constTabs(assistantViewRaw),
  collection: constTabs(collectionViewRaw),
  skill: constTabs(skillViewRaw),
  'platform-clients': [...clientsViewRaw.matchAll(/\{ value: '([\w-]+)' as const/g)].map((m) => m[1]!),
  'platform-models': ['list', ...models.others.map((o) => o.id)],
}

/** The named routes whose Help link has no page in `files`, by route name and tab: the check `help.spec.ts` runs. */
function missingPages(records: readonly RouteRecordRaw[], files: ReadonlySet<string>): string[] {
  const missing: string[] = []
  for (const record of records) {
    if (typeof record.name !== 'string' || 'redirect' in record) continue
    for (const tab of TABS[record.name] ?? [undefined]) {
      const path = helpPagePath(record.name, tab)
      if (path !== null && !files.has(path)) missing.push(tab ? `${record.name}?tab=${tab}` : record.name)
    }
  }
  return missing
}

const file = (path: string, source = `handbook/${path}`, title: string | null = null): HandbookFile => ({ path, source, title })

describe('the Help link of every route (admin design §19.4)', () => {
  it('reads the tabs of the pages that have them', () => {
    expect(TABS.assistant).toEqual(['build', 'quality', 'versions', 'access', 'usage'])
    expect(TABS.collection).toContain('sharing')
    expect(TABS.skill).toEqual(['draft', 'versions', 'sharing'])
    expect(TABS['platform-clients']).toEqual(['apps', 'keys'])
    expect(TABS['platform-models']).toEqual(['list', 'embedding'])
  })

  it('opens an existing handbook page from every route and every tab', () => {
    const named = routes.filter((r) => typeof r.name === 'string')
    expect(named.length).toBeGreaterThan(15)
    expect(missingPages(routes, bundled)).toEqual([])
  })

  it('fails for a route or a tab whose page is missing', () => {
    const without = (path: string) => new Set([...bundled].filter((p) => p !== path))
    expect(missingPages(routes, without('pages/costs.md'))).toEqual(['costs'])
    expect(missingPages(routes, without('pages/assistant-usage.md'))).toEqual(['assistant?tab=usage'])
    const added: RouteRecordRaw = { path: '/new', name: 'new-page', component: () => Promise.resolve({}) }
    expect(missingPages([...routes, added], bundled)).toEqual(['new-page'])
  })

  it('leaves out the routes generate.py names as without a page, and Help itself', () => {
    const block = /ROUTES_WITHOUT_PAGE = \{([\s\S]*?)\n\}/.exec(generateRaw)?.[1] ?? ''
    const exempt = [...block.matchAll(/^ {4}"([\w-]+)":/gm)].map((m) => m[1]!)
    expect([...ROUTES_WITHOUT_HELP].sort()).toEqual(exempt.sort())
    expect(exempt).toContain('help')
    for (const name of exempt) expect(helpPagePath(name)).toBeNull()
    expect(helpPagePath('')).toBeNull()
  })

  it('names a page by the route and its tab, and addresses it in Help without .md', () => {
    expect(helpPagePath('costs')).toBe('pages/costs.md')
    expect(helpPagePath('assistant', 'quality')).toBe('pages/assistant-quality.md')
    expect(helpLocation('pages/assistant-quality.md', 'what-it-is-for')).toEqual({ name: 'help', params: { page: ['pages', 'assistant-quality'] }, hash: '#what-it-is-for' })
    expect(pagePathOf(['reference', 'error-codes'])).toBe('reference/error-codes.md')
    expect(pagePathOf([])).toBe('')
    expect(pagePathOf(undefined)).toBe('')
  })
})

describe('a handbook page\'s links and images', () => {
  const files = [
    file('pages/assistants.md'), file('reference/error-codes.md'), file('operations/runbook.md', 'docs/runbook.md'),
    file('images/map.png'), file('pages/notes.txt'),
  ]
  const page = files[0]!

  it('keeps links between handbook pages inside Help, operations pages by their docs/ source', () => {
    expect(helpTarget('../reference/error-codes.md#not_found', page, files)).toEqual({ t: 'page', to: helpLocation('reference/error-codes.md', 'not_found') })
    expect(helpTarget('../../docs/runbook.md', page, files)).toEqual({ t: 'page', to: helpLocation('operations/runbook.md') })
    expect(helpTarget('./assistants.md', page, files)).toEqual({ t: 'page', to: helpLocation('pages/assistants.md') })
    expect(helpTarget('#who-sees-it', page, files)).toEqual({ t: 'section', hash: 'who-sees-it' })
  })

  it('sends admin routes to the router and web addresses out, and shows anything else as text', () => {
    expect(helpTarget('/assistants', page, files)).toEqual({ t: 'admin', path: '/assistants' })
    expect(helpTarget('https://example.org/x', page, files)).toEqual({ t: 'web', href: 'https://example.org/x' })
    for (const href of ['//evil.example', 'javascript:alert(1)', 'mailto:a@b.se', 'data:text/html,x', '../../plans/admin/design.md', '../../../../etc/passwd',
      '../images/map.png', '../pages/notes.txt', '#', 'https:/\\evil.example', '..\\reference\\error-codes.md'])
      expect(helpTarget(href, page, files), href).toEqual({ t: 'text' })
  })

  it('shows only an image file the bundle lists', () => {
    expect(helpImage('../images/map.png', page, files)).toBe('/api/handbook/files/images/map.png')
    for (const src of ['https://evil.example/p.png', '/api/handbook/files/images/map.png', '../../../images/map.png', '../images/other.png', './notes.txt', 'data:image/png;base64,AA'])
      expect(helpImage(src, page, files), src).toBeNull()
  })

  it('strips the front matter and groups the contents by folder, by title', () => {
    expect(stripFrontMatter('---\ntitle: A\nkind: page\n---\n\n# A\n')).toBe('\n# A\n')
    expect(stripFrontMatter('# No front matter\n---\n')).toBe('# No front matter\n---\n')
    const groups = helpContents([file('reference/z.md', undefined, 'Zeta'), file('pages/b.md', undefined, 'Beta'), file('pages/a.md', undefined, 'Alpha'), file('images/x.png'), file('other/y.md')])
    expect(groups.map((g) => [g.group, g.files.map((f) => f.title)])).toEqual([['pages', ['Alpha', 'Beta']], ['reference', ['Zeta']]])
  })
})
