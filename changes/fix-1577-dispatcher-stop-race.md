- **A clean worker stop releases every job it was running** (#1577): a job that started, or was leased, just as the
  stop began could be left running for the reaper instead of going back to the queue without an attempt. The worker
  now waits for its dispatch loops before it collects the running jobs, and leases nothing more once stopping.
