using Xunit;
using System.Reflection;

namespace IntoChat.UI.Host.Specs;

public sealed class UiHostPackageFacts
{
    [Fact]
    public void PackageAssemblyAndContractsHostAreValid()
    {
        var asm = typeof(UiHostPackage).Assembly;
        var metadata = asm.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(static m => m.Key == "IntoChat.ContractsHost");
        Assert.Equal("true", metadata?.Value);
    }
}
