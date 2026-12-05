using System.Diagnostics.CodeAnalysis;

// The library's public surface (#511): the types another worker project (a library above this one, the host
// Kalla.Worker, tests/Kalla.Benchmarks or tests/Kalla.ContractTests) uses, and the types their public members
// expose. CA1515 is on in the worker libraries (src/Kalla.Worker.Libraries.globalconfig), so every other type is
// internal; a type moves here only when the build outside the library needs it. Kalla.Worker.Tests sees internals.

[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Db",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.DailyRun",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.ExceptionSummary",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.GatewayRefusals",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.IGatewayModelPrices",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.IJobHandler",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.JobContext",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.JobMetrics",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.JobReaperService",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.JobResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.JobResult.Committed",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.JobResult.FatalError",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.JobResult.Success",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.JobResult.TransientError",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.JobUsage",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.PostgresGatewayModelPrices",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.RunningJob",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.RunningJobs",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.UsageOwner",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.UsageSink",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.WorkerIdentity",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.WorkerOptions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Jobs.WorkerOptionsValidator",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.MediaTypeSniffer",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.OoxmlMacro",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.ParseRoute",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.ProcessingMediaTypes",
    Justification = "Public surface (#511).")]
