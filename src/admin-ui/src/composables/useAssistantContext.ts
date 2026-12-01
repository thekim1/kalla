import { computed, onBeforeUnmount, shallowRef, watch } from 'vue'
import { useRoute } from 'vue-router'
import type { AdminAssistantEntityType, AdminAssistantPageContext } from '@/api/types'
import { ADMIN_ASSISTANT } from '@/utils/labels'

/** The detail pages whose object the assistant is told about (admin design §18.2 `pageContext`), by route name. */
const ENTITY_ROUTES: Readonly<Record<string, AdminAssistantEntityType>> = {
  assistant: 'assistant',
  collection: 'collection',
  source: 'source',
  run: 'run',
}

interface PageObject {
  type: AdminAssistantEntityType
  id: string
  name: string
}

/** The name the open detail page shows for its object, as that page published it (`usePageObjectName`). */
const published = shallowRef<PageObject | null>(null)

/**
 * A detail page names its object for the assistant's context chip with the name it has already loaded, so the chip
 * needs no request of its own. The name is used only while the route is that object's page.
 */
export function usePageObjectName(type: AdminAssistantEntityType, id: () => string, name: () => string | null | undefined): void {
  let mine: PageObject | null = null
  watch([id, name], ([objectId, objectName]) => {
    mine = objectName ? { type, id: objectId, name: objectName } : null
    published.value = mine
  }, { immediate: true })
  onBeforeUnmount(() => {
    if (published.value === mine) published.value = null
  })
}

/**
 * The page context from the router (admin design §18.9): the path, and on an assistant's, a knowledge base's, a source's
 * or a run's page that object's type and id; with the chip's text, which names the object once its page has loaded it.
 */
export function useAssistantContext() {
  const route = useRoute()

  const context = computed<AdminAssistantPageContext>(() => {
    const entityType = typeof route.name === 'string' ? ENTITY_ROUTES[route.name] : undefined
    const id = route.params.id
    const entityId = typeof id === 'string' && id ? id : undefined
    return entityType && entityId ? { route: route.path, entityType, entityId } : { route: route.path }
  })

  const label = computed(() => {
    const { entityType, entityId } = context.value
    if (entityType) {
      const type = ADMIN_ASSISTANT.contextTypes[entityType]
      const object = published.value
      return object && object.type === entityType && object.id === entityId
        ? ADMIN_ASSISTANT.contextObject(object.name, type)
        : ADMIN_ASSISTANT.contextUnnamed(type)
    }
    return route.meta.title ? ADMIN_ASSISTANT.contextPage(route.meta.title) : ADMIN_ASSISTANT.contextThisPage
  })

  return { context, label }
}
