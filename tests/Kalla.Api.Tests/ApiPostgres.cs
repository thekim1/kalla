using Kalla.TestKit;

[assembly: AssemblyFixture(typeof(Kalla.Api.Tests.ApiPostgres))]

namespace Kalla.Api.Tests;

/// <summary>
/// The one Postgres container of this test process. Each class fixture on it (<see cref="KnowledgeFixture"/>,
/// <see cref="SqlContractDatabase"/>) gets a migrated database of its own from the container's template, instead of a
/// container of its own: fifteen classes started fifteen containers and ran the migrations fifteen times (#1559).
/// </summary>
public sealed class ApiPostgres() : RagDatabase(templates: true, sharedByManyClasses: true), IAsyncLifetime;
