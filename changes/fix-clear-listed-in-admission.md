- **A removal check's admission clears the claim's `Listed` itself** (#1545): the separate update that cleared it after
  the removal checks were admitted is gone, so no statement that writes a run's claims alone runs beside the frontier
  releaser's, and the two can't deadlock on the same claims.
