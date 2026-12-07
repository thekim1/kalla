using System.Reflection;

namespace Kalla.AdminApi.Common;

/// <summary>
/// The version of the running Källa release: kalla-admin's informational version without its commit (<c>+sha</c>), as the
/// release sets it (<c>-p:Version=X.Y.Z</c>, release.yml); <c>0.0.0-local</c> in a local build. Every image of a release
/// carries the same version.
/// </summary>
public static class KallaVersion
{
    public static string Current { get; } =
        (typeof(KallaVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];
}
