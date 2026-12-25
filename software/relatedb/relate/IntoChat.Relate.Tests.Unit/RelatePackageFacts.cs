using System.Reflection;

namespace IntoChat.Relate.Tests.Unit;

public sealed class RelatePackageFacts
{
    [Fact]
    public void PackageAssemblyAndContractsHostAreValid()
    {
        var contractsAsm = Assembly.Load("IntoChat.Relate.Contracts");
        var metadata = contractsAsm.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(static m => m.Key == "IntoChat.ContractsHost");
        Assert.Equal("true", metadata?.Value);
        Assert.NotNull(Assembly.Load("IntoChat.Relate"));
    }
}
