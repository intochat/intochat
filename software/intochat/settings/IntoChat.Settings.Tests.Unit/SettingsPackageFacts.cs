using System.Reflection;

namespace IntoChat.Settings.Tests.Unit;

public sealed class SettingsPackageFacts
{
    [Fact]
    public void PackageAssemblyAndContractsHostAreValid()
    {
        var contractsAsm = Assembly.Load("IntoChat.Settings.Contracts");
        var metadata = contractsAsm.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(static m => m.Key == "IntoChat.ContractsHost");
        Assert.Equal("true", metadata?.Value);
        Assert.NotNull(Assembly.Load("IntoChat.Settings"));
    }
}
