import { vi } from 'vitest'

/** Waits until `check` no longer throws: Vitest's own wait, which gives up after a second, too soon on a busy machine. */
export const eventually = (check: () => void) => vi.waitFor(check, { timeout: 10_000 })
