using System.Reflection;

namespace IntoChat.Connector.GitHub.Tests.Unit;

public sealed class GitHubConnectorPackageFacts
{
    [Fact]
    public void PackageAssemblyAndContractsHostAreValid()
    {
        var contractsAsm = Assembly.Load("IntoChat.Connector.GitHub.Contracts");
        var metadata = contractsAsm.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(static m => m.Key == "IntoChat.ContractsHost");
        Assert.Equal("true", metadata?.Value);
        Assert.NotNull(Assembly.Load("IntoChat.Connector.GitHub"));
    }
}
