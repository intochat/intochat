using IntoChat.Sdk.Tools;
using Microsoft.Software.Aspire.Contracts;
using Microsoft.Software.Aspire.Internal;
using Xunit;

namespace Microsoft.Software.Aspire.Specs;

public sealed class AspireSoftwareFacts
{
    [Fact]
    public void DescriptorDeclaresOfficialAspireMcpAndMonitorNeuron()
    {
        Assert.Equal("microsoft/aspire", AspireSoftware.Descriptor.Id.FullName);
        Assert.Contains(typeof(AspireMonitor), AspireSoftware.Descriptor.NeuronTypes);
        Assert.NotNull(AspireSoftware.Descriptor.Mcp);
        Assert.Equal("aspire", AspireSoftware.Descriptor.Mcp!.CommandOrEndpoint);
        Assert.Equal(["mcp", "start", "--non-interactive"], AspireSoftware.Descriptor.Mcp.Arguments);
        Assert.Equal("IntoChatOS:AppHostDirectory", AspireSoftware.Descriptor.Mcp.WorkingDirectoryConfigurationKey);
    }

    [Fact]
    public void ParserExtractsExceptionsAndUnhealthyResourcesFromJsonAndText()
    {
        const string jsonLogs = """{"logs":[{"resource":"os-a","severity":"Error","message":"NullReferenceException in TurnPipeline","traceId":"abc123"}]}""";
        var exceptions = AspireMcpOutputParser.ParseExceptions(jsonLogs);
        var ex = Assert.Single(exceptions);
        Assert.Equal("os-a", ex.Resource);
        Assert.Equal("Error", ex.Severity);
        Assert.Equal("abc123", ex.TraceId);

        const string jsonResources = """{"resources":[{"name":"os-a","state":"Running","health":"Healthy"},{"name":"postgres","state":"FailedToStart","health":"Unhealthy"}]}""";
        var resources = AspireMcpOutputParser.ParseResources(jsonResources);
        Assert.Equal(2, resources.Count);
        Assert.False(AspireMcpOutputParser.IsUnhealthy(resources[0].State, resources[0].Health));
        Assert.True(AspireMcpOutputParser.IsUnhealthy(resources[1].State, resources[1].Health));
    }

    [Fact]
    public void OptionsValidatorRejectsOutOfRangePollInterval()
    {
        var validator = new AspireOptionsValidator();
        Assert.True(validator.Validate(null, new AspireOptions { PollIntervalSeconds = 15 }).Succeeded);
        Assert.True(validator.Validate(null, new AspireOptions { PollIntervalSeconds = 1 }).Failed);
    }
}
