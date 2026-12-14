- **A job reclaimed from a live worker runs once** (#1434): each job carries a lease number that every dequeue and
  every reclaim raises, and the heartbeat, complete, fail and release, and a fetch's lease reads, match it with the
  lease owner. When the reaper takes a running job back from a worker that is still alive and the same worker leases
  it again, the first execution is cancelled at its next heartbeat, its claims and outcome are refused, and its model
  calls are not counted; the second execution finishes the job. A new migration adds the column.
- **A page's failure counts once** (#1505): a known document's persistent-failure count now goes up in the same
  commit as the fetch job's outcome, so an execution that loses its lease, or a job that runs again, does not count
  the failure twice.
