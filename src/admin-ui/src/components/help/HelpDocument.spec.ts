import { describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import { createMemoryHistory } from 'vue-router'
import type { HandbookFile } from '@/api/types'
import { headingSlug, parseDocument, parseMarkdown } from '@/components/assistant/markdown'
import { createAppRouter } from '@/router'
import HelpDocument from './HelpDocument.vue'

const router = createAppRouter(createMemoryHistory())
const files: HandbookFile[] = [
  { path: 'pages/assistants.md', source: 'handbook/pages/assistants.md', title: 'Assistants' },
  { path: 'reference/error-codes.md', source: 'handbook/reference/error-codes.md', title: 'Error codes' },
  { path: 'operations/runbook.md', source: 'docs/runbook.md', title: 'Runbook' },
  { path: 'images/map.png', source: 'handbook/images/map.png', title: null },
]
const render = (text: string) => mount(HelpDocument, { props: { blocks: parseDocument(text), file: files[0]!, files }, global: { plugins: [router] } })
const links = (wrapper: ReturnType<typeof render>) => wrapper.findAll('a').map((a) => [a.text(), a.attributes('href')])

describe('a handbook page in Help (admin design §19.4)', () => {
  it('renders headings with the anchors the handbook\'s checks give them, a repeated one numbered', () => {
    const wrapper = render([
      '## What it is for', 'Text.', '', '### Why is *Publish draft* greyed out?', '', '### `not_found`', '',
      '## Related', '', '## Related', '', '#### Fourth level', '', '# A second title',
    ].join('\n'))
    expect(wrapper.findAll('h2, h3, h4').map((h) => [h.element.tagName, h.attributes('id'), h.text()])).toEqual([
      ['H2', 'what-it-is-for', 'What it is for'],
      ['H3', 'why-is-publish-draft-greyed-out', 'Why is Publish draft greyed out?'],
      ['H3', 'not_found', 'not_found'],
      ['H2', 'related', 'Related'],
      ['H2', 'related-1', 'Related'],
      ['H4', 'fourth-level', 'Fourth level'],
      // The page header is the page's one h1: another # heading in the body is an h2.
      ['H2', 'a-second-title', 'A second title'],
    ])
    expect(wrapper.find('h1').exists()).toBe(false)
  })

  it('makes anchors as sources.py slug() does, letters of any language kept', () => {
    expect(headingSlug('What can I do here?')).toBe('what-can-i-do-here')
    expect(headingSlug('Ämne: `kunskapsbas` and [a link](x.md)')).toBe('ämne-kunskapsbas-and-a-link')
    expect(headingSlug('client_disabled')).toBe('client_disabled')
    expect(headingSlug('  Spaces  twice ')).toBe('spaces--twice')
  })

  it('keeps code blocks as preformatted text that the keyboard can scroll', () => {
    const wrapper = render(['Run:', '', '```bash', 'python3 -I scripts/handbook/check.py   # **not bold**', '```'].join('\n'))
    const pre = wrapper.get('pre')
    expect(pre.text()).toBe('python3 -I scripts/handbook/check.py   # **not bold**')
    expect(pre.attributes('tabindex')).toBe('0')
    expect(pre.find('strong').exists()).toBe(false)
  })

  it('shows an image only when the bundle lists it, and its text otherwise', () => {
    const wrapper = render([
      '![The map](../images/map.png)', '', '![outside](https://evil.example/p.png) ![climbing](../../../../etc/x.png)',
      '![absolute](/api/handbook/files/images/map.png) ![unlisted](../images/other.png)',
    ].join('\n'))
    const images = wrapper.findAll('img')
    expect(images.map((i) => [i.attributes('src'), i.attributes('alt')])).toEqual([['/api/handbook/files/images/map.png', 'The map']])
    for (const alt of ['outside', 'climbing', 'absolute', 'unlisted']) expect(wrapper.text()).toContain(alt)
  })

  it('shows raw HTML as text', () => {
    const wrapper = render('<img src=x onerror="alert(1)"> <script>alert(2)</script> <a href="https://evil.example">x</a>\n\n## <b>Bold</b> heading')
    expect(wrapper.find('img').exists()).toBe(false)
    expect(wrapper.find('script').exists()).toBe(false)
    expect(wrapper.find('a').exists()).toBe(false)
    expect(wrapper.find('b').exists()).toBe(false)
    expect(wrapper.text()).toContain('<script>alert(2)</script>')
    expect(wrapper.get('h2').text()).toBe('<b>Bold</b> heading')
  })

  it('keeps links between handbook pages inside Help, links admin routes and web pages, and shows the rest as text', () => {
    const wrapper = render([
      'See [error codes](../reference/error-codes.md#not_found), [the runbook](../../docs/runbook.md), [who sees it](#who-sees-it),',
      '[the assistants](/assistants), [the web](https://example.org/x) and [`code` label](../reference/error-codes.md).',
      'Not [a design](../../plans/admin/design.md), [an unknown route](/no-such-page), [script](javascript:alert(1)) or [setup](/setup).',
    ].join('\n'))
    expect(links(wrapper)).toEqual([
      ['error codes', '/help/reference/error-codes#not_found'],
      ['the runbook', '/help/operations/runbook'],
      ['who sees it', '/help/pages/assistants#who-sees-it'],
      ['the assistants', '/assistants'],
      ['the web', 'https://example.org/x'],
      ['code label', '/help/reference/error-codes'],
    ])
    expect(wrapper.get('a[href="https://example.org/x"]').attributes('rel')).toBe('noopener noreferrer')
    expect(wrapper.get('a[href="/help/reference/error-codes"] code').text()).toBe('code')
    for (const shown of ['a design', 'an unknown route', 'script', 'setup']) expect(wrapper.text()).toContain(shown)
    expect(wrapper.text()).not.toContain('javascript:')
  })

  it('joins a paragraph\'s lines with a space and renders lists, tables, quotes and rules', () => {
    const wrapper = render(['One line', 'and the next.', '', '1. First', '2. Second', '', '| A | B |', '|---|---|', '| 1 | 2 |', '', '> Quoted *text*', '', '---'].join('\n'))
    expect(wrapper.get('p').text()).toBe('One line and the next.')
    expect(wrapper.findAll('ol li').map((li) => li.text())).toEqual(['First', 'Second'])
    expect(wrapper.findAll('td').map((td) => td.text())).toEqual(['1', '2'])
    expect(wrapper.get('blockquote em').text()).toBe('text')
    expect(wrapper.find('hr').exists()).toBe(true)
  })

  it('leaves the assistant\'s answers as they were: a heading is bold text, a quote and a rule are text', () => {
    expect(parseMarkdown('# Title')).toEqual([{ t: 'paragraph', lines: [[{ t: 'strong', c: [{ t: 'text', v: 'Title' }] }]] }])
    expect(parseMarkdown('> quoted')).toEqual([{ t: 'paragraph', lines: [[{ t: 'text', v: '> quoted' }]] }])
    expect(parseMarkdown('---')).toEqual([{ t: 'paragraph', lines: [[{ t: 'text', v: '---' }]] }])
  })
})
