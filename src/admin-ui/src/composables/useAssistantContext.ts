import { computed, onBeforeUnmount, ref, shallowRef, watch, type Ref } from 'vue'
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

interface PageReloader {
  id: () => string
  changed: () => void
}

/** The open detail pages that reload when the assistant changes their object. */
const reloaders = new Set<PageReloader>()

/**
 * A detail page reloads its data when a change the user applied on an assistant's proposal card changed the object it
 * shows (admin design §18.13). With unsaved edits (`unsaved`) it does not load over them: `changedElsewhere` turns on, so
 * the page shows its notice, and `reloadNow` discards the edits by loading again. The notice goes when the page shows
 * another object.
 */
export function usePageObjectReload(
  id: () => string,
  reload: () => unknown,
  unsaved: () => boolean = () => false,
): { changedElsewhere: Ref<boolean>; reloadNow: () => void } {
  const changedElsewhere = ref(false)
  const reloadNow = () => {
    changedElsewhere.value = false
    void reload()
  }
  const mine: PageReloader = {
    id,
    changed: () => {
      if (unsaved()) changedElsewhere.value = true
      else reloadNow()
    },
  }
  reloaders.add(mine)
  watch(id, () => (changedElsewhere.value = false))
  onBeforeUnmount(() => reloaders.delete(mine))
  return { changedElsewhere, reloadNow }
}

/** Tells the open detail page of object `id`, if any, that a confirmed change of the assistant changed it. */
export function pageObjectChanged(id: string): void {
  const changed = id.toLowerCase()
  for (const page of reloaders) if (page.id().toLowerCase() === changed) page.changed()
}

/** A `tab` query value as the pages write one (`topics`, `test-panel`); anything else is not sent. */
const TAB = /^[a-z][a-z0-9-]{0,39}$/

/**
 * The page context from the router (admin design §18.2, §18.9): the path, the page's `tab` query value when it has one (no
 * other query value is sent), and on an assistant's, a knowledge base's, a source's or a run's page that object's type and
 * id; with the chip's text, which names the object once its page has loaded it. The tab is not in the chip.
 */
export function useAssistantContext() {
  const route = useRoute()

  const context = computed<AdminAssistantPageContext>(() => {
    const entityType = typeof route.name === 'string' ? ENTITY_ROUTES[route.name] : undefined
    const id = route.params.id
    const entityId = typeof id === 'string' && id ? id : undefined
    const query = route.query.tab
    const tab = typeof query === 'string' && TAB.test(query) ? query : undefined
    return {
      route: route.path,
      ...(tab ? { tab } : {}),
      ...(entityType && entityId ? { entityType, entityId } : {}),
    }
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
