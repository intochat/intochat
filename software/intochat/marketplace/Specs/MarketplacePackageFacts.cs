using Xunit;
using System.Reflection;

namespace IntoChat.Software.Marketplace.Specs;

public sealed class MarketplacePackageFacts
{
    [Fact]
    public void PackageAssemblyAndContractsHostAreValid()
    {
        var asm = typeof(MarketplacePackage).Assembly;
        var metadata = asm.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(static m => m.Key == "IntoChat.ContractsHost");
        Assert.Equal("true", metadata?.Value);
    }
}
