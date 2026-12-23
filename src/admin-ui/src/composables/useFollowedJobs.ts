import { getCurrentScope, onScopeDispose } from 'vue'
import { api } from '@/api'
import type { Job } from '@/api/types'
import { FINISHED_STATES } from './useJobPoll'
import { usePoll } from './usePoll'

/** Requests in a row that may fail before the job's outcome counts as not known. */
const MAX_MISSES = 5

/**
 * Follows any number of jobs beside each other (`GET /api/jobs/{id}`, §4.7 delays): `follow(id)` answers with the finished
 * job, or with null when its state could not be read several times in a row, so one lost request ends nothing. Stops, and
 * answers nothing more, on `stop` and when the component unmounts.
 */
export function useFollowedJobs() {
  const stops = new Set<() => void>()

  function follow(id: string, ended: (job: Job | null) => void): void {
    let misses = 0
    const end = (job: Job | null) => {
      stops.delete(poll.stop)
      ended(job)
    }
    const poll = usePoll(async (current) => {
      let job: Job
      try {
        job = await api.jobs.get(id)
      } catch {
        if (current() && ++misses >= MAX_MISSES) end(null)
        return misses >= MAX_MISSES
      }
      if (!current()) return true
      misses = 0
      if (!FINISHED_STATES.has(job.state)) return false
      end(job)
      return true
    })
    stops.add(poll.stop)
    poll.start()
  }

  function stop(): void {
    for (const s of stops) s()
    stops.clear()
  }

  if (getCurrentScope()) onScopeDispose(stop)
  return { follow, stop }
}
