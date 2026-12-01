import { computed, onBeforeUnmount, ref, watch, type Ref } from 'vue'
import { DOCKED_QUERY, useAdminAssistantStore } from '@/stores/assistant'
import { useMedia } from './useMedia'

/**
 * Whether the page has the room of a viewport at least `min` px wide: the viewport less the admin assistant's panel while
 * it is docked beside <main> (admin design §18.9). A layout that puts two columns side by side from a breakpoint asks
 * this instead of the viewport, so it folds when the docked panel takes the room. Follows resizing, and the panel
 * opening, closing and being resized. Without a docked panel it is `(min-width: {min}px)` exactly.
 */
export function usePageWide(min: number): Ref<boolean> {
  const assistant = useAdminAssistantStore()
  const docks = useMedia(DOCKED_QUERY)
  const panel = computed(() => (assistant.enabled && assistant.open && docks.value ? assistant.dockedWidth : 0))
  const query = computed(() => `(min-width: ${min + panel.value}px)`)

  const matches = ref(false)
  let list: MediaQueryList | null = null
  const onChange = (e: MediaQueryListEvent) => (matches.value = e.matches)
  watch(query, (q) => {
    list?.removeEventListener?.('change', onChange)
    list = typeof window !== 'undefined' && window.matchMedia ? window.matchMedia(q) : null
    matches.value = list?.matches ?? false
    list?.addEventListener?.('change', onChange)
  }, { immediate: true })
  onBeforeUnmount(() => list?.removeEventListener?.('change', onChange))
  return matches
}
