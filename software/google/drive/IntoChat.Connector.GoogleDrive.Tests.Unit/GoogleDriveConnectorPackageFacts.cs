using System.Reflection;

namespace IntoChat.Connector.GoogleDrive.Tests.Unit;

public sealed class GoogleDriveConnectorPackageFacts
{
    [Fact]
    public void PackageAssemblyAndContractsHostAreValid()
    {
        var contractsAsm = Assembly.Load("IntoChat.Connector.GoogleDrive.Contracts");
        var metadata = contractsAsm.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(static m => m.Key == "IntoChat.ContractsHost");
        Assert.Equal("true", metadata?.Value);
        Assert.NotNull(Assembly.Load("IntoChat.Connector.GoogleDrive"));
    }
}
