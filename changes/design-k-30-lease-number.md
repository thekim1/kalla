- **Plans: the job lease number** (#1434): a `LeaseNumber` on each job, raised by every dequeue and reclaim and
  checked with the lease owner by the heartbeat, complete, fail, release and the two lease reads (engine design §7.5,
  §9.4; data-model §4.1, §4.2). K-30 is ready.
