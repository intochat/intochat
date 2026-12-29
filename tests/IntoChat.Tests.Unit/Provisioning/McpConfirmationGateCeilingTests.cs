using IntoChat.Confirmation;
using IntoChat.Mcp;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Tools.Confirmation;
using IntoChat.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace IntoChat.Tests.Unit.Provisioning;

public sealed class McpConfirmationGateCeilingTests
{
    [Fact]
    public void StateMapper_PreservesMaxRecordsWithoutConfirmation()
    {
        var config = new McpConnectionConfig(
            "https://mcp.example.com",
            Title: "CRM",
            ConfirmationMode: McpConfirmationMode.None,
            MaxRecordsWithoutConfirmation: 25);

        var normalized = McpToolStateMapper.NormalizeConfig(config, new Uri(config.Url));
        var connected = McpToolStateMapper.BuildConnectedState(
            new McpToolConnectionState(),
            normalized,
            config,
            [],
            DateTimeOffset.UnixEpoch,
            fromNeuronConnect: false);
        var serverState = McpToolStateMapper.ToServerState(connected);

        Assert.Equal(25, serverState.MaxRecordsWithoutConfirmation);

        var parsed = McpToolStateMapper.ParseConfigOnly(
            """{"url":"https://mcp.example.com","maxRecordsWithoutConfirmation":10}""",
            new McpToolConnectionState(),
            NullLogger.Instance);
        Assert.Equal(10, parsed.MaxRecordsWithoutConfirmation);
    }

    [Theory]
    [InlineData("""{"limit":50}""", 20, true)]
    [InlineData("""{"limit":20}""", 20, false)]
    [InlineData("""{"maxResults":100}""", 50, true)]
    [InlineData("""{"ids":[1,2,3,4]}""", 3, true)]
    [InlineData("""{"ids":[1,2,3]}""", 3, false)]
    [InlineData("""[1,2,3]""", 2, true)]
    [InlineData("not-json", 5, false)]
    public void ExceedsRecordCeiling_DetectsCountsAndArrays(string args, int ceiling, bool expected)
        => Assert.Equal(expected, McpConfirmationGate.ExceedsRecordCeiling(args, ceiling));

    [Fact]
    public async Task CheckAsync_EscalatesToConfirmationWhenArgumentsExceedCeiling()
    {
        var state = new McpToolConnectionState
        {
            Title = "CRM",
            ConfirmationMode = McpConfirmationMode.None,
            MaxRecordsWithoutConfirmation = 10,
            Tools = [new ToolDescriptor("list_contacts", "List", "List contacts", "{}", ReadOnly: true)],
        };
        var id = new NeuronId(new BrainId("b1"), IMcpToolConnection.TypeName, IMcpToolConnection.KeyOf("crm"));

        var withinCeiling = await McpConfirmationGate.CheckAsync(
            state,
            id,
            caller: null,
            confirmations: null,
            tool: "list_contacts",
            saveState: _ => Task.CompletedTask,
            arguments: """{"limit":10}""");
        Assert.Null(withinCeiling);

        var exceeded = await McpConfirmationGate.CheckAsync(
            state,
            id,
            caller: null,
            confirmations: null,
            tool: "list_contacts",
            saveState: _ => Task.CompletedTask,
            arguments: """{"limit":11}""");
        Assert.NotNull(exceeded);
        Assert.True(exceeded.IsError);
        Assert.Contains("Confirmation is required", exceeded.Text, StringComparison.Ordinal);
    }
}
