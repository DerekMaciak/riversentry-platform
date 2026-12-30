using System.Security.Claims;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using RiverSentry.Api.Security;

namespace RiverSentry.Api.Tests;

public class MfaPolicyTests
{
    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static MfaPolicy From(string environment, string? setting = null) => MfaPolicy.From(
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [MfaPolicy.Setting] = setting }).Build(),
        new Env(environment));

    [Theory]
    [InlineData("Production", true)]
    [InlineData("Staging", true)]
    [InlineData("Development", false)]
    [InlineData("Testing", false)]
    public void It_is_on_unless_a_developer_or_test_machine(string environment, bool required) =>
        Assert.Equal(required, From(environment).Required);

    [Fact]
    public void The_setting_decides_when_given()
    {
        Assert.False(From("Production", "false").Required);
        Assert.True(From("Testing", "true").Required);
    }

    [Theory]
    [InlineData("mfa", true)]
    [InlineData("ngcmfa", true)]
    [InlineData("pwd", false)]
    [InlineData("otp", false)]
    public void Only_a_completed_second_step_counts(string amr, bool satisfied) =>
        Assert.Equal(satisfied,
            From("Production").Satisfies(new ClaimsPrincipal(new ClaimsIdentity([new Claim("amr", amr)]))));
}
