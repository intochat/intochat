using IntoChat.Sdk.Cloud.Mesh;
using Xunit;
using System.Reflection;

namespace IntoChat.Software.Mesh.Specs;

public sealed class MeshPackageFacts
{
    [Fact]
    public void PackageAssemblyAndContractsHostAreValid()
    {
        var asm = typeof(MeshSoftware).Assembly;
        var metadata = asm.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(static m => m.Key == "IntoChat.ContractsHost");
        Assert.Equal("true", metadata?.Value);
    }
}
