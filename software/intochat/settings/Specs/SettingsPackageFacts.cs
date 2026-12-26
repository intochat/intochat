using Xunit;
using System.Reflection;

namespace IntoChat.Software.Settings.Specs;

public sealed class SettingsPackageFacts
{
    [Fact]
    public void PackageAssemblyAndContractsHostAreValid()
    {
        var asm = typeof(SettingsPackage).Assembly;
        var metadata = asm.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(static m => m.Key == "IntoChat.ContractsHost");
        Assert.Equal("true", metadata?.Value);
    }
}
