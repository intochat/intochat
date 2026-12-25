using System.Reflection;

namespace IntoChat.Qdrant.Tests.Unit;

public sealed class QdrantPackageFacts
{
    [Fact]
    public void PackageAssemblyAndContractsHostAreValid()
    {
        var contractsAsm = Assembly.Load("IntoChat.Qdrant.Contracts");
        var metadata = contractsAsm.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(static m => m.Key == "IntoChat.ContractsHost");
        Assert.Equal("true", metadata?.Value);
        Assert.NotNull(Assembly.Load("IntoChat.Qdrant"));
    }
}
