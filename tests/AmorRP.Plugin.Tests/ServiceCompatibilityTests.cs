using AmorRP.Contracts.Common;
using AmorRP.Plugin.Services.Api;
using Xunit;

namespace AmorRP.Plugin.Tests;

public sealed class ServiceCompatibilityTests
{
    [Theory]
    [InlineData("2", "0.22.0.0", "0.22.0.0", false)]
    [InlineData("2", "0.22.0.2", "0.22.0.2", false)]
    [InlineData("2", "0.23.0.0", "0.23.0.0", false)]
    [InlineData("2", "0.23.0.2", "0.23.0.0", false)]
    [InlineData("2", "0.24.0.0", "0.24.0.0", false)]
    [InlineData("2", "0.24.0.1", "0.24.0.0", false)]
    [InlineData("2", "0.25.0.0", "0.24.0.0", false)]
    [InlineData("2", "0.25.0.3", "0.24.0.0", false)]
    [InlineData("2", "0.26.0.0", "0.24.0.0", false)]
    [InlineData("2", "0.26.1.0", "0.24.0.0", false)]
    [InlineData("2", "0.27.0.0", "0.24.0.0", false)]
    [InlineData("2", "0.28.0.0", "0.24.0.0", false)]
    [InlineData("2", "0.29.0.0", "0.24.0.0", false)]
    [InlineData("2", "0.30.0.0", "0.24.0.0", false)]
    [InlineData("2", "0.31.0.0", "0.24.0.0", false)]
    [InlineData("2", "0.32.0.0", "0.24.0.0", true)]
    [InlineData("1", "0.32.0.0", "0.24.0.0", false)]
    [InlineData("3", "0.32.0.0", "0.24.0.0", false)]
    [InlineData("2", "invalid", "0.24.0.0", false)]
    [InlineData("2", "0.32.0.0", "invalid", false)]
    [InlineData("2", "0.32.0.0", "0.24.0.1", false)]
    public void Maintenance_versions_share_one_protocol_floor_and_incompatible_services_fail_closed(string api, string server, string minimumClient, bool accepted)
    {
        var capabilities = new CapabilitiesResponse(api, server, minimumClient, false, "", [], [], [], null!);
        var error = Record.Exception(() => ServiceCompatibility.Require(capabilities, new Version(ApiProtocol.MinimumClientVersion)));
        if (accepted) Assert.Null(error);
        else Assert.IsType<InvalidOperationException>(error);
    }
}
