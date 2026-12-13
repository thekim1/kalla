import { describe, expect, it } from 'vitest'
import { reactive } from 'vue'
import { flushPromises, mount } from '@vue/test-utils'
import { createMemoryHistory } from 'vue-router'
import { createAppRouter } from '@/router'
import type { AnswerMessage } from '@/stores/assistant'
import { formatDecimal, formatNumber } from '@/utils/format'
import AssistantMessage from './AssistantMessage.vue'
import { LIST_PAGES, adminRoute, linkGiven, linkPath, parseMarkdown } from './markdown'

const router = createAppRouter(createMemoryHistory())

function answer(text: string, extra: Partial<AnswerMessage> = {}): AnswerMessage {
  return { id: 2, role: 'assistant', question: 'q', text, activity: null, tools: [], done: null, error: null, stopped: false, streaming: false, ...extra }
}

const render = (message: AnswerMessage, routes: ReadonlySet<string> = new Set()) => mount(AssistantMessage, { props: { message, routes }, global: { plugins: [router] } })
const answerLinks = (wrapper: ReturnType<typeof render>) => wrapper.findAll('[data-test=assistant-text] a').map((a) => [a.text(), a.attributes('href')])

describe('the answer\'s Markdown subset (admin design §18.9)', () => {
  it('renders bold, italic, inline code, lists and tables', () => {
    const wrapper = render(answer([
      'A **bold** and *italic* word, `code_name` and snake_case_name.',
      '',
      '- one',
      '- two',
      '  1. nested',
      '',
      '3. three',
      '',
      '| Source | Failed |',
      '|---|--:|',
      '| Web | 2 |',
    ].join('\n')))
    const text = wrapper.get('[data-test=assistant-text]')
    expect(text.get('strong').text()).toBe('bold')
    expect(text.get('em').text()).toBe('italic')
    expect(text.get('code').text()).toBe('code_name')
    expect(text.text()).toContain('snake_case_name')
    expect(text.findAll('ul > li').map((li) => li.text())).toEqual(['one', 'twonested'])
    expect(text.get('ul ol li').text()).toBe('nested')
    expect(text.get('ol[start="3"] li').text()).toBe('three')
    expect(text.findAll('th').map((th) => th.text())).toEqual(['Source', 'Failed'])
    expect(text.findAll('td').map((td) => td.text())).toEqual(['Web', '2'])
    expect(text.findAll('td')[1]!.classes()).toContain('text-right')
  })

  it('links an admin route with the router, and nothing else', () => {
    const wrapper = render(answer([
      'See [Support](/assistants/a1) and [the costs](/costs?period=30d).',
      'Not [external](https://evil.example/x), [script](javascript:alert(1)), [protocol-relative](//evil.example),',
      '[mail](mailto:a@b.se), [data](data:text/html,x), [backslash](/\\evil.example), [unknown](/no-such-page)',
      'and ![a picture](https://evil.example/p.png) or ![local](/assistants/a1).',
    ].join('\n')), new Set(['/assistants/a1']))
    const links = wrapper.findAll('a')
    expect(links.map((a) => [a.text(), a.attributes('href')])).toEqual([['Support', '/assistants/a1'], ['the costs', '/costs?period=30d']])
    expect(wrapper.find('img').exists()).toBe(false)
    const text = wrapper.text()
    for (const shown of ['external (https://evil.example/x)', 'script (javascript:alert(1)', 'protocol-relative (//evil.example)',
      'mail (mailto:a@b.se)', 'data (data:text/html,x)', 'unknown (/no-such-page)', 'a picture (https://evil.example/p.png)', 'local (/assistants/a1)']) {
      expect(text).toContain(shown)
    }
  })

  it('shows raw HTML as text', () => {
    const wrapper = render(answer('<img src=x onerror="alert(1)"> <script>alert(2)</script> <a href="https://evil.example">x</a>'))
    expect(wrapper.find('img').exists()).toBe(false)
    expect(wrapper.find('script').exists()).toBe(false)
    expect(wrapper.find('a').exists()).toBe(false)
    expect(wrapper.get('[data-test=assistant-text]').text()).toContain('<script>alert(2)</script>')
  })

  it('shows half-received Markdown as text while it streams, and holds back a table row until it is complete', () => {
    expect(() => parseMarkdown('**unclosed and `code and [link](/assi', true)).not.toThrow()
    const wrapper = render(answer('Some **bold', { streaming: true }))
    expect(wrapper.find('strong').exists()).toBe(false)
    expect(wrapper.get('[data-test=assistant-text]').text()).toBe('Some **bold')
    expect(parseMarkdown('Intro\n| a | b |', true)).toEqual([{ t: 'paragraph', lines: [[{ t: 'text', v: 'Intro' }]] }])
    expect(parseMarkdown('Intro\n| a | b |\n', true)).toEqual([{ t: 'paragraph', lines: [[{ t: 'text', v: 'Intro' }]] }])
    const table = parseMarkdown('| a | b |\n|---|---|\n| 1 | 2 |\n| 3 |', true)
    expect(table).toHaveLength(1)
    expect(table[0]).toMatchObject({ t: 'table', rows: [[[{ t: 'text', v: '1' }], [{ t: 'text', v: '2' }]]] })
  })

  it('links only the admin routes the conversation was given, and the list pages, with or without a query', () => {
    const id = '3f2a9c1e-5b7d-4e2f-9a1c-6d8e0b4f2a71'
    const typo = '3f2a9c1e-5b7d-4e2f-9a1c-6d8e0b4f2a72'
    const wrapper = render(answer([
      `[Support](/assistants/${id}), [its access](/assistants/${id}?tab=access), [its sources](/assistants/${id}#sources),`,
      `[a typo](/assistants/${typo}), [a trailing slash](/assistants/${id}/), [another case](/Assistants/${id}),`,
      '[knowledge bases](/collections), [costs](/costs?period=30d) and [outside](https://example.org/x).',
    ].join('\n')), new Set([`/assistants/${id}`]))
    expect(answerLinks(wrapper)).toEqual([
      ['Support', `/assistants/${id}`], ['its access', `/assistants/${id}?tab=access`], ['its sources', `/assistants/${id}#sources`],
      ['knowledge bases', '/collections'], ['costs', '/costs?period=30d'],
    ])
    const text = wrapper.get('[data-test=assistant-text]').text()
    // An admin path no tool gave is its label alone; an outside URL keeps its target in text, as before.
    expect(text).toContain('a typo, a trailing slash')
    expect(text).not.toContain(typo)
    expect(text).toContain('outside (https://example.org/x)')
  })

  it('links a route once a tool result gives it, while the answer streams', async () => {
    const routes = reactive(new Set<string>())
    const wrapper = render(answer('See [Support](/assistants/a1)', { streaming: true }), routes)
    expect(answerLinks(wrapper)).toEqual([])
    routes.add('/assistants/a1')
    await flushPromises()
    expect(answerLinks(wrapper)).toEqual([['Support', '/assistants/a1']])
  })

  it('guards by the path alone, exactly, as a pure function of the given set', () => {
    const given = new Set(['/runs/r1'])
    expect(linkGiven('/runs/r1?x=1#y', given)).toBe(true)
    for (const target of ['/runs/r2', '/runs/r1/', '/Runs/r1', '/runs', '/assistants/a1']) expect(linkGiven(target, given), target).toBe(false)
    for (const page of LIST_PAGES) expect(linkGiven(`${page}?tab=x`, new Set()), page).toBe(true)
  })

  it('links a handbook section search_handbook gave, at its anchor (admin design §19.3)', () => {
    // A router with Help's route (/help/:page(.*)*, B-118), so the router check passes as it will in the admin.
    const withHelp = createAppRouter(createMemoryHistory())
    withHelp.addRoute({ path: '/help/:page(.*)*', name: 'help', component: { render: () => null } })
    const section = '/help/pages/assistant-build#why-is-publish-greyed-out'
    // The store keeps a tool result's route without its hash (linkPath), so the section's page is what the guard compares.
    const given = new Set([linkPath(section)])
    expect(linkGiven(section, given)).toBe(true)
    expect(linkGiven('/help/pages/assistant-access#why', given)).toBe(false)
    const wrapper = mount(AssistantMessage, {
      props: { message: answer(`See [Publish](${section}) and [another](/help/pages/costs#x).`), routes: given },
      global: { plugins: [withHelp] },
    })
    expect(answerLinks(wrapper)).toEqual([['Publish', section]])
    expect(wrapper.get('[data-test=assistant-text]').text()).toContain('another')
  })

  it('links Help\'s first page without a tool result, but not a Help page or the settings route (#1403)', () => {
    const withHelp = createAppRouter(createMemoryHistory())
    withHelp.addRoute({ path: '/help/:page(.*)*', name: 'help', component: { render: () => null } })
    const wrapper = mount(AssistantMessage, {
      props: {
        message: answer('Read [Help](/help), [a page](/help/pages/costs) and [the settings](/plattform/settings/admin-assistant).'),
        routes: new Set<string>(),
      },
      global: { plugins: [withHelp] },
    })
    expect(answerLinks(wrapper)).toEqual([['Help', '/help']])
    const text = wrapper.get('[data-test=assistant-text]').text()
    expect(text).toContain('a page and the settings')
    expect(text).not.toContain('/plattform/settings')
  })

  it('accepts only same-origin paths the router knows', () => {
    expect(adminRoute(router, '/assistants/a1')).toBe('/assistants/a1')
    for (const target of ['https://x.se/assistants', '//x.se/assistants', '/\\x.se', 'javascript:alert(1)', '/no-such-page', '/setup', 'assistants/a1', '/assistants/a1 x'])
      expect(adminRoute(router, target), target).toBeNull()
  })
})

describe('an answer\'s activity, tools and caption (admin design §18.9)', () => {
  it('shows the activity line while it streams, then the tools it ran and the caption', async () => {
    const tools = [{ callId: '1', tool: 'get_assistant', summary: 'Read the assistant', links: [{ name: 'Support', route: '/assistants/a1' }, { name: 'Gone', route: 'https://x.se' }], routes: ['/assistants/a1'] }]
    const wrapper = render(answer('', { streaming: true, activity: 'Checking knowledge bases…', tools }))
    expect(wrapper.get('[data-test=assistant-activity]').text()).toBe('progress_activityChecking knowledge bases…')
    expect(wrapper.find('[data-test=assistant-tools]').exists()).toBe(false)
    await wrapper.setProps({ message: answer('Done.', {
      tools,
      done: { conversationId: 'c', turnId: 't', outcome: 'answered', model: 'gpt-x', residency: 'OnPrem', ceiling: 'OnPrem', inputTokens: 1200, outputTokens: 34, costUsd: 0.00001, costEstimated: true },
    }) })
    expect(wrapper.find('[data-test=assistant-activity]').exists()).toBe(false)
    const disclosure = wrapper.get('[data-test=assistant-tools]')
    expect(disclosure.get('summary').text()).toContain('Checked 1 item')
    expect(disclosure.findAll('a').map((a) => a.attributes('href'))).toEqual(['/assistants/a1'])
    expect(disclosure.text()).toContain('Gone')
    expect(wrapper.findAll('[data-test=assistant-caption] p').map((p) => p.text()))
      .toEqual([`gpt-x · On-prem · ${formatNumber(1234)} tokens`, `Cost: < ${formatDecimal(0.0001, 4, 4)} USD (estimated)`])
  })

  it('keeps the partial answer beside an error and offers to ask again', async () => {
    const wrapper = render(answer('Half', { error: 'The AI gateway could not be reached. Ask again in a moment.' }))
    expect(wrapper.get('[data-test=assistant-text]').text()).toBe('Half')
    expect(wrapper.get('[role=alert]').text()).toContain('could not be reached')
    await wrapper.get('[data-test=assistant-ask-again]').trigger('click')
    expect(wrapper.emitted('ask-again')).toEqual([['q']])
  })
})
