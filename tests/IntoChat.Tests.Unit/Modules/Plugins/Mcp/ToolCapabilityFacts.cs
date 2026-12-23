using System.Reflection;
using IntoChat.Contracts;

namespace IntoChat.Capabilities.Tools.Tests.Unit;

public sealed class ToolCapabilityFacts
{
    [Fact]
    public void CapabilityIdsParse()
    {
        Assert.Equal(CapabilityId.Parse("tool@1"), Capability.Tools.V1);
        Assert.Equal("tool@1", Capability.Tools.V1Id);
        Assert.Equal(Capability.Tools.V1, typeof(ITool).GetCustomAttribute<CapabilityAttribute>()!.Id);
        Assert.Equal("tool", typeof(ITool).GetCustomAttribute<NeuronAliasAttribute>()!.Alias);
    }

    [Fact]
    public void ListIsReadOnly()
    {
        Assert.NotNull(typeof(ITool).GetMethod(nameof(ITool.List))!.GetCustomAttribute<Orleans.Concurrency.ReadOnlyAttribute>());
        Assert.Null(typeof(ITool).GetMethod(nameof(ITool.Run))!.GetCustomAttribute<Orleans.Concurrency.ReadOnlyAttribute>());
    }
}
