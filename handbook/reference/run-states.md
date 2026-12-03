---
title: Run states
kind: reference
policy: read
topics: [runs, sources]
also: [fetch, sync, körning, hämtning, status, tillstånd, körningsstatus, pågår, klar, misslyckad, avbruten]
since: 0.13.0
generated: true
sources: [src/Kalla.Domain/Entities/IngestionEntities.cs, src/admin-ui/src/utils/labels.ts]
---

# Run states

The states a run of a source can be in, in the admin UI's words.

## What are a run's states?

A run is one fetch or reprocessing of a source. It starts running and ends in one of the other states listed here; the admin UI shows each state in its own words on the source and on the run.

## Running

The run state *Running* is `running` in the API and the logs.

## Done

The run state *Done* is `succeeded` in the API and the logs.

## Done with remarks

The run state *Done with remarks* is `degraded` in the API and the logs.

## Failed

The run state *Failed* is `failed` in the API and the logs.

## Waiting for a deletion decision

The run state *Waiting for a deletion decision* is `awaiting-deletion-confirmation` in the API and the logs.

## Cancelled

The run state *Cancelled* is `cancelled` in the API and the logs.
