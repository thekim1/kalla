- **Tool definitions, approvals and drift observations are ordered by the database's clock** (#1578): a new definition is
  stamped after the tool's newest one, and an observation after the tool's newest approval. Before this, a newer
  definition could be refused as older than the approved one, and a drift observation ignored, when two replicas' clocks
  differed or a clock stepped back.
