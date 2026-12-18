using Kalla.TestKit;

[assembly: AssemblyFixture(typeof(Kalla.Api.Tests.ApiPostgres))]

namespace Kalla.Api.Tests;

/// <summary>
/// The one Postgres container of this test process. Each class fixture on it (<see cref="KnowledgeFixture"/>,
/// <see cref="SqlContractDatabase"/>) gets a migrated database of its own from the container's template, instead of a
/// container of its own: fifteen classes started fifteen containers and ran the migrations fifteen times (#1559). A test
/// that needs an empty database takes one the same way (<c>new RagDatabase(postgres)</c>). As an assembly fixture it starts
/// before any test of the process, so a run of a class that uses no database starts it too.
/// </summary>
public sealed class ApiPostgres() : RagDatabase(templates: true, sharedByManyClasses: true), IAsyncLifetime;
