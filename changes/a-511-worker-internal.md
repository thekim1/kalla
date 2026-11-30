- **The worker libraries' types are internal unless another project uses them** (#511, step 6, the last): CA1515 is on
  in `Kalla.Worker.Core`, `.Processing`, `.Connectors`, `.Engine` and `.Evaluation`
  (`src/Kalla.Worker.Libraries.globalconfig`), so a new public type there fails the build. 195 types became internal;
  the ones the host, a library above, `Kalla.Benchmarks` or `Kalla.ContractTests` uses, or a public member exposes,
  stay public and are listed in each library's `PublicSurface.cs`. No behaviour changes; nothing to do for operators.
