using System.Diagnostics.CodeAnalysis;

// The library's public surface (#511): the types another worker project (a library above this one, the host
// Kalla.Worker, tests/Kalla.Benchmarks or tests/Kalla.ContractTests) uses, and the types their public members
// expose. CA1515 is on in the worker libraries (src/Kalla.Worker.Libraries.globalconfig), so every other type is
// internal; a type moves here only when the build outside the library needs it. Kalla.Worker.Tests sees internals.

[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Completeness",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.ConnectorCheckpoint",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.ConnectorExtensions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.ConnectorMetrics",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.AdmitResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.AppliedSiteProfile",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CanonicalFold",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CanonicalFoldKind",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CompletenessSection",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CrawlCheckpoint",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CrawlConnector",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CrawlFetchResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CrawlFetchResult.Done",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CrawlFetchResult.NotReached",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CrawlFetchResult.Requeue",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CrawlFreshness",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CrawlPage",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CrawlReportSections",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CrawlRunContext",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CrawlRunKey",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CrawlRunRecord",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CrawlScope",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CrawlSource",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.CrawlTraversal",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.FrontierReleaser",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.FrontierAdmission",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.FrontierDone",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.FrontierFacts",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.FrontierKey",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.FrontierRow",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.FrontierState",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.HostCrawlRules",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.HostLoad",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.HostPause",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.ICrawlFrontierStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.ICrawlRunStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.ISiteProfileReader",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.LastmodReliability",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.OpenClaim",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.IReleaseRuns",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.ReleaseOutlook",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.OrphanedClaim",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.ReleaseRun",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.ReleasedClaim",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.ReleaserLoad",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.RunHostLoad",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.PageLinks",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.RemovalResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.RemovalSection",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.RequestLeaseResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.ScopeDecision",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.SiteProfileCanonicalRules",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.StoredResponse",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Crawl.TrapStat",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.CompletenessRule",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.DeletionCandidate",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.DeletionCandidates",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.DeletionGuard",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.DeletionProposal",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.DeletionProposalLifecycle",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.DeletionReasons",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.DocumentLifecycle",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.GuardDecision",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.GuardRule",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.GuardSettings",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.ProposalDecisions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.ProposalOutcome",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.SettingsCandidates",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.SourceDocument",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.TraversalHistoryEntry",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Deletion.TraversalVerdict",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Egress.CrawlOptions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Egress.EgressPurpose",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.FailedItem",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.FetchContext",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.FetchFacts",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.FetchOutcome",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.FetchOutcome.Content",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.FetchOutcome.Failed",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.FetchOutcome.Gone",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.FetchOutcome.NotModified",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.FetchOutcome.Quarantined",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.FetchOutcome.Refused",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.FetchOutcome.Skipped",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.FetchOutcome.Transient",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.BackoffLimits",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.BreakerRule",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.CrawlHostState",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.CrawlPolicy",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.HostBudget",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.HostKind",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.HostLease",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.HostResponse",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.HostResponseKind",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.HostSlot",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.HostSlot.Granted",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.HostSlot.Later",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.HostSlot.Refused",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.HostVerdict",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.ICrawlHostStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.ICrawlPolicySource",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.PageLatency",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.PolitenessProfile",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.PolitenessReportEntry",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Hosts.SlotTake",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.FetchedBody",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.FetchOutcomes",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.HttpFetcher",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.HttpFetchRequest",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.HttpFetchResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.HttpFetchResult.Ok",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.HttpFetchResult.Refused",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.HttpFetchResult.Skipped",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.HttpFetchResult.Status",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.MediaTypes",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.PageFetcher",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.PageKind",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.PageRequest",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.PageResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.PageSettings",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.SignInPage",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Http.SignInWall",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.IConnector",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.IdentityKind",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.IRetryFailedConnector",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.ListingContext",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.ListingEvent.Checkpoint",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.ListingEvent.Done",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.ListingEvent.Failure",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.ListingEvent.Item",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.ListingEvent`1",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Malware.ClamAvOptions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Malware.ClamAvVersion",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Malware.IMalwareScanner",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Malware.QuarantineRecord",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Malware.ScanResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Malware.SignatureState",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Malware.SignatureStatus",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Persistence.HostReservationSource",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Persistence.CheckpointKind",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Persistence.CrawlSql",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Persistence.IConnectorCheckpointStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Persistence.IDeletionProposalStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Persistence.IQuarantineStore",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Persistence.IUploadSlotWriter",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.RawContentRef",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.IRenderer",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.IRenderFetcher",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderFetcher",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderFetchers",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderLease",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderLimits",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderMetrics",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderOptions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderPage",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderReasons",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderRequest",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderResponse",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderResponseKind",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderResult",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderSlot",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderSlot.Granted",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderSlot.Refused",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderSlots",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderStats",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Render.RenderSubrequest",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Robots.RobotsCache",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Robots.RobotsEntry",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Robots.RobotsStatus",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Robots.RobotsTxt",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.RunItemOutcome",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.UploadHint",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Uploads.IUploadSlotReader",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Uploads.UploadBatchPlan",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Uploads.UploadCheckpoint",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Uploads.UploadConnector",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Uploads.AttachmentIntake",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Uploads.UploadSkip",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Uploads.UploadSlot",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Uploads.UploadState",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.UrlList.UrlListCheckpoint",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.UrlList.UrlListConnector",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.UrlList.UrlListSettings",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Urls.CanonicalizerOptions",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Urls.CanonicalUrl",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Urls.HostCanonicalRules",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Urls.IdentityRule",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Urls.PathIdentityRule",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Urls.SiteProfileHost",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Urls.UrlCanonicalizer",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.Validators",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.WorkHints",
    Justification = "Public surface (#511).")]
[assembly: SuppressMessage("Maintainability", "CA1515", Scope = "type", Target = "~T:Kalla.Worker.Connectors.WorkItem",
    Justification = "Public surface (#511).")]
