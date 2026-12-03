import type { RouteLocationRaw } from 'vue-router'
import type { HandbookFile } from '@/api/types'

/**
 * Help (admin design §19.4): which handbook page belongs to an admin route, the address of a page, and where a link or an
 * image in a page leads. A page's address is its path in the bundle without `.md`: `/help/pages/assistant-build`,
 * `/help/reference/error-codes#not_found`, `/help/operations/runbook`.
 */

export const HELP_ROUTE = 'help'

/**
 * The router's routes without a handbook page: `scripts/handbook/generate.py`'s ROUTES_WITHOUT_PAGE (each with its reason
 * there), Help itself among them. Every other route has one; `help.spec.ts` fails for a route whose page is missing.
 */
export const ROUTES_WITHOUT_HELP: readonly string[] = ['forbidden', 'not-found', 'setup', HELP_ROUTE]

/**
 * The handbook page of a route, by its name and the tab it shows, as the handbook names its page files (handbook/README.md,
 * "Where does a page file come from?"): `pages/<route>.md`, or `pages/<route>-<tab>.md` on a page with tabs. Null for a
 * route without one.
 */
export function helpPagePath(routeName: string, tab?: string): string | null {
  if (!routeName || ROUTES_WITHOUT_HELP.includes(routeName)) return null
  return tab ? `pages/${routeName}-${tab}.md` : `pages/${routeName}.md`
}

/** The Help address of a bundle file (`pages/assistants.md`), at a section when `hash` names one. */
export function helpLocation(path: string, hash?: string): RouteLocationRaw {
  return { name: HELP_ROUTE, params: { page: path.replace(/\.md$/i, '').split('/') }, hash: hash ? `#${hash}` : undefined }
}

/** The bundle path a Help address names (`page` is the route's repeatable parameter): `pages/assistants.md`, or '' for the contents. */
export function pagePathOf(page: string | string[] | undefined): string {
  const id = Array.isArray(page) ? page.join('/') : (page ?? '')
  return id ? `${id}.md` : ''
}

/** A page's text without its front matter (the lines from a first `---` line to the next). */
export function stripFrontMatter(text: string): string {
  const lines = text.replace(/\r\n?/g, '\n').split('\n')
  if (lines[0] !== '---') return lines.join('\n')
  const end = lines.indexOf('---', 1)
  return end < 0 ? lines.join('\n') : lines.slice(end + 1).join('\n')
}

const IMAGE = /\.(png|jpe?g|gif|webp|svg)$/

/** The address the admin API serves a listed bundle file at. */
export function handbookFileUrl(path: string): string {
  return `/api/handbook/files/${path.split('/').map(encodeURIComponent).join('/')}`
}

/**
 * A relative target resolved against a file's repository path (`handbook/pages/a.md` + `../reference/b.md`); null when it
 * climbs out of the repository.
 */
function resolveRelative(from: string, target: string): string | null {
  const parts = from.split('/').slice(0, -1)
  for (const part of target.split('/')) {
    if (part === '..') {
      if (!parts.length) return null
      parts.pop()
    } else if (part && part !== '.') parts.push(part)
  }
  return parts.join('/')
}

function decoded(text: string): string | null {
  try {
    return decodeURIComponent(text)
  } catch {
    return null
  }
}

/** The bundle file a relative target in `file` names: links are written to the repository's paths (handbook/README.md, rule 9). */
function listedTarget(target: string, file: HandbookFile, files: readonly HandbookFile[]): HandbookFile | null {
  const path = decoded(target)
  if (path === null || /^[a-z][a-z0-9+.-]*:/i.test(path) || path.startsWith('/') || path.includes('\\')) return null
  const source = resolveRelative(file.source, path)
  return source === null ? null : (files.find((f) => f.source === source) ?? null)
}

/** Where a link in a handbook page leads: another page of the handbook, a section of this one, an admin route, a web page, or nowhere. */
export type HelpTarget =
  | { t: 'page'; to: RouteLocationRaw }
  | { t: 'section'; hash: string }
  | { t: 'admin'; path: string }
  | { t: 'web'; href: string }
  | { t: 'text' }

/**
 * A link's target in `file`: a relative link to a page the bundle lists stays inside Help (`/help/…`, its section kept), a
 * `#section` is this page's, a `/…` path is an admin route (the renderer checks it with the router), an `https:` or `http:`
 * address is a web page. Anything else (another scheme, a file the bundle does not list, an image) is shown as text.
 */
export function helpTarget(href: string, file: HandbookFile, files: readonly HandbookFile[]): HelpTarget {
  if (href.startsWith('#')) return href.length > 1 ? { t: 'section', hash: href.slice(1) } : { t: 'text' }
  if (/^https?:\/\/[^/\\]/i.test(href)) return { t: 'web', href }
  if (href.startsWith('/')) return href.startsWith('//') ? { t: 'text' } : { t: 'admin', path: href }
  const at = href.indexOf('#')
  const target = listedTarget(at < 0 ? href : href.slice(0, at), file, files)
  const hash = at < 0 ? undefined : href.slice(at + 1) || undefined
  return target && target.path.endsWith('.md') ? { t: 'page', to: helpLocation(target.path, hash) } : { t: 'text' }
}

/** The address of an image a page shows: only an image file the bundle lists, written as a relative path; null for any other. */
export function helpImage(src: string, file: HandbookFile, files: readonly HandbookFile[]): string | null {
  const target = listedTarget(src.replace(/[?#].*$/s, ''), file, files)
  return target && IMAGE.test(target.path) ? handbookFileUrl(target.path) : null
}

/** The groups of Help's contents, in the order they are shown: a bundle path's first folder. */
export const HELP_GROUPS = ['pages', 'tasks', 'concepts', 'troubleshooting', 'reference', 'operations'] as const
export type HelpGroup = (typeof HELP_GROUPS)[number]

/** The bundle's pages by group (`.md` files only, images left out), each group by title; a folder Help does not know is left out. */
export function helpContents(files: readonly HandbookFile[]): { group: HelpGroup; files: HandbookFile[] }[] {
  return HELP_GROUPS.map((group) => ({
    group,
    files: files.filter((f) => f.path.startsWith(`${group}/`) && f.path.endsWith('.md'))
      .sort((a, b) => (a.title ?? a.path).localeCompare(b.title ?? b.path, 'en')),
  })).filter((g) => g.files.length)
}
