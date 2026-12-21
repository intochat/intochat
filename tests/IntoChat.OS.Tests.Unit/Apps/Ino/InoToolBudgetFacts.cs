using DigitalBrain.Contracts;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Tests.Unit.Apps.Ino;

public sealed class InoToolBudgetFacts(ITestOutputHelper output)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static Task<ToolSchema[]> InoToolsAsync(CancellationToken ct = default) => AgentSurfaceProbe.OwnerAgentToolSchemasAsync(ct);

    [Fact]
    public async Task EveryInoContractHasTools()
    {
        var contracts = await AgentSurfaceProbe.OwnerAgentContractsAsync(ct: Ct);
        Assert.All(contracts, c => Assert.NotEmpty(ToolSchemas.Of(c)));
    }

    [Fact]
    public async Task InoToolNamesAreUniqueAndShort()
    {
        var tools = await InoToolsAsync(Ct);
        Assert.All(
            tools.GroupBy(static t => t.Name, StringComparer.Ordinal),
            g =>
            {
                Assert.Single(g);
                Assert.True(g.Key.Length <= 64, g.Key);
            });
    }

    [Fact]
    public async Task InoToolBudgetIsRecorded()
    {
        var tools = await InoToolsAsync(Ct);
        var bytes = tools.Sum(static t => t.Name.Length + t.Description.Length + t.ParametersJson.Length);
        output.WriteLine($"{tools.Length} tools, {bytes} bytes");
        Assert.InRange(tools.Length, 70, 1000);
    }

    [Fact]
    public void RenamedContractsKeepTheirStoredNeuronType()
    {
        Assert.Equal("ino.files", PlainNeuronContracts.TypeOf(typeof(IFiles)));
        Assert.Equal("ino.focus", PlainNeuronContracts.TypeOf(typeof(IFocus)));
        Assert.Equal("ino.data", PlainNeuronContracts.TypeOf(typeof(IData)));
    }

    [Fact]
    public async Task FocusPointIsATool()
    {
        var tools = await InoToolsAsync(Ct);
        Assert.Contains(tools, static t => t.Name == "focus_point" && t.DefaultKey == "ino/focus");
    }
}
