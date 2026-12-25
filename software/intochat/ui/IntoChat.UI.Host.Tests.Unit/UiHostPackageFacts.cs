using System.Reflection;

namespace IntoChat.UI.Host.Tests.Unit;

public sealed class UiHostPackageFacts
{
    [Fact]
    public void PackageAssemblyAndContractsHostAreValid()
    {
        var contractsAsm = Assembly.Load("IntoChat.UI.Host.Contracts");
        var metadata = contractsAsm.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(static m => m.Key == "IntoChat.ContractsHost");
        Assert.Equal("true", metadata?.Value);
        Assert.NotNull(Assembly.Load("IntoChat.UI.Host"));
    }
}
