using DotNet.Testcontainers.Builders;

namespace Kalla.TestKit;

/// <summary>What every Keycloak container a test starts has in common.</summary>
public static class TestKeycloak
{
    /// <summary>
    /// The JVM settings of a test Keycloak, in place of the image's heap default (<c>JAVA_OPTS_KC_HEAP</c>, read by its
    /// <c>kc.sh</c>). In a container without a memory limit that default is a share of the host's memory (initial 50 %,
    /// maximum 70 %), and six test Keycloaks at once held about 5 GiB of a CI host with 11 GB (#1559). The heap is the
    /// image's own default outside a container; the JIT stops at its first tier (C1) with a smaller code cache, which a
    /// short-lived test server doesn't miss. Measured side by side on one image (start-dev, then five admin requests):
    /// 850 MiB and 79 s of CPU with the default, 732 MiB and 81 s with the heap alone, 448 MiB and 37 s with these.
    /// </summary>
    public const string JavaOptions = "-Xms64m -Xmx512m -XX:TieredStopAtLevel=1 -XX:ReservedCodeCacheSize=64m";

    /// <summary>Sets <see cref="JavaOptions"/> as <c>JAVA_OPTS_KC_HEAP</c>, which the image appends to its own options.</summary>
    public static ContainerBuilder WithTestJvm(this ContainerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithEnvironment("JAVA_OPTS_KC_HEAP", JavaOptions);
    }
}
