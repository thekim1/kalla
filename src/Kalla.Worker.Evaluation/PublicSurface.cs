using System.Diagnostics.CodeAnalysis;

// The library's public surface (#511): the types another worker project (a library above this one, the host
// Kalla.Worker, tests/Kalla.Benchmarks or tests/Kalla.ContractTests) uses, and the types their public members
// expose. CA1515 is on in the worker libraries (src/Kalla.Worker.Libraries.globalconfig), so every other type is
// internal; a type moves here only when the build outside the library needs it. Kalla.Worker.Tests sees internals.

[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Evaluation.EvaluationExtensions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Evaluation.Generation.EvalSetsExtensions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Preview.PreviewExtensions",
    Justification = "Public surface (#511).")]
