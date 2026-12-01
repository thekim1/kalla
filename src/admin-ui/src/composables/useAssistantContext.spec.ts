import { describe, expect, it } from 'vitest'
import { defineComponent, h, nextTick, ref, type PropType } from 'vue'
import { mount } from '@vue/test-utils'
import { createMemoryHistory, createRouter } from 'vue-router'
import { usePageObjectName, useAssistantContext } from './useAssistantContext'

const routes = [
  { path: '/', name: 'overview', component: {}, meta: { title: 'Home' } },
  { path: '/costs', name: 'costs', component: {}, meta: { title: 'Costs' } },
  { path: '/assistants/:id', name: 'assistant', component: {} },
  { path: '/collections/:id', name: 'collection', component: {} },
  { path: '/sources/:id', name: 'source', component: {} },
  { path: '/runs/:id', name: 'run', component: {} },
  { path: '/publications/:id', name: 'publication', component: {}, meta: { title: 'Publication' } },
]

/** Runs a composable in a component's setup. */
const Harness = defineComponent({
  props: { use: { type: Function as PropType<() => void>, required: true } },
  setup: (props) => {
    props.use()
    return () => h('div')
  },
})

async function contextAt(path: string) {
  const router = createRouter({ history: createMemoryHistory(), routes })
  await router.push(path)
  let result!: ReturnType<typeof useAssistantContext>
  const wrapper = mount(Harness, { props: { use: () => { result = useAssistantContext() } }, global: { plugins: [router] } })
  return { router, wrapper, result: () => result }
}

describe('useAssistantContext (admin design §18.2 pageContext, §18.9)', () => {
  it('names the object of an assistant, knowledge base, source or run page by type and id', async () => {
    for (const [path, entityType] of [['/assistants/a1', 'assistant'], ['/collections/a1', 'collection'], ['/sources/a1', 'source'], ['/runs/a1', 'run']] as const) {
      const { result } = await contextAt(path)
      expect(result().context.value).toEqual({ route: path, entityType, entityId: 'a1' })
    }
  })

  it('sends only the path elsewhere, and the chip names the page', async () => {
    const costs = await contextAt('/costs?period=30d')
    expect(costs.result().context.value).toEqual({ route: '/costs' })
    expect(costs.result().label.value).toBe('Context: Costs')
    const publication = await contextAt('/publications/p1')
    expect(publication.result().context.value).toEqual({ route: '/publications/p1' })
  })

  it('names the object once its page has loaded it, and only on that object\'s page', async () => {
    const { router, result } = await contextAt('/assistants/a1')
    expect(result().label.value).toBe('Context: this assistant')
    const name = ref<string | undefined>(undefined)
    const page = mount(Harness, { props: { use: () => usePageObjectName('assistant', () => 'a1', () => name.value) } })
    name.value = 'Support'
    await nextTick()
    expect(result().label.value).toBe('Context: Support (assistant)')
    await router.push('/assistants/a2')
    expect(result().label.value).toBe('Context: this assistant')
    await router.push('/collections/a1')
    expect(result().label.value).toBe('Context: this knowledge base')
    await router.push('/assistants/a1')
    page.unmount()
    expect(result().label.value).toBe('Context: this assistant')
  })
})
