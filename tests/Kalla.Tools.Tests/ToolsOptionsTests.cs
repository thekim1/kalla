using System.ComponentModel.DataAnnotations;

namespace Kalla.Tools.Tests;

public sealed class ToolsOptionsTests
{
    [Fact]
    public void The_defaults_are_the_designs()
    {
        var options = new ToolsOptions();

        options.ClientId.ShouldBe("kalla-tools");
        options.CertificatePath.ShouldBe("/run/certs/kalla-tools-entra.pfx");
        options.MaxPooledClients.ShouldBe(50);
        options.PooledClientIdleTimeout.ShouldBe(TimeSpan.FromMinutes(10));
        options.VerifyInterval.ShouldBe(TimeSpan.FromMinutes(5));
        options.HostedNetworks.ShouldBeEmpty();
        options.ParsedHostedNetworks().ShouldBeEmpty();
        Validate(options).ShouldBeEmpty();
    }

    [Fact]
    public void Hosted_networks_are_cidr_or_single_addresses()
    {
        var options = new ToolsOptions { HostedNetworks = ["172.30.9.0/24", "127.0.0.1"] };
        Validate(options).ShouldBeEmpty();
        options.ParsedHostedNetworks().Select(n => n.ToString()).ShouldBe(["172.30.9.0/24", "127.0.0.1/32"]);

        Validate(new ToolsOptions { HostedNetworks = ["mcp"] }).ShouldHaveSingleItem().MemberNames.ShouldBe(["HostedNetworks"]);
        Validate(new ToolsOptions { HostedNetworks = ["172.30.9.1/24"] }).ShouldHaveSingleItem();
    }

    private static List<ValidationResult> Validate(ToolsOptions options)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);
        return results;
    }
}
