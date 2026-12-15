using IntoChat.OS.Host.Surface;

namespace IntoChat.OS.Tests.Unit.Sandbox;

// The sandbox assembly admission policy moved out of IntoChat.OS.Contracts to the host layer, shared by the sandbox
// compiler boundary and the Kernel-side PE verifier. Its behavior is the same: module/component Contracts and safe
// BCL/DigitalBrain assemblies are admitted; module implementations, host, kernel and network/process assemblies are not.
public sealed class SandboxAdmittedReferencesFacts
{
    [Theory]
    [InlineData("IntoChat.OS", true)]
    [InlineData("IntoChat.OS.Contracts", true)]
    [InlineData("IntoChat.OS.UI", true)]
    [InlineData("IntoChat.OS.Modules.UI", true)]
    [InlineData("IntoChat.OS.Modules.AI.Contracts", true)]
    [InlineData("IntoChat.OS.Modules.Workspace.Contracts", true)]
    [InlineData("IntoChat.Mesh.Contracts", true)]
    [InlineData("DigitalBrain", true)]
    [InlineData("DigitalBrain.UI", true)]
    [InlineData("System.Runtime", true)]
    [InlineData("System.Collections", true)]
    [InlineData("Microsoft.Extensions.Logging.Abstractions", true)]
    [InlineData("netstandard", true)]
    [InlineData("mscorlib", true)]
    [InlineData("IntoChat.OS.Kernel", false)]
    [InlineData("IntoChat.OS.Host", false)]
    [InlineData("IntoChat.OS.Bootstrap", false)]
    [InlineData("IntoChat.OS.AppHost", false)]
    [InlineData("IntoChat.OS.Sandbox", false)]
    [InlineData("IntoChat.OS.Modules.AI", false)]
    [InlineData("IntoChat.OS.Modules.Workspace", false)]
    [InlineData("IntoChat.OS.Modules.Identity", false)]
    [InlineData("IntoChat.OS.Modules.Identity.Contracts", false)]
    [InlineData("IntoChat.OS.Modules.Infrastructure", false)]
    [InlineData("IntoChat.OS.Modules.Infrastructure.Contracts.Extra", false)]
    [InlineData("IntoChat.Mesh", false)]
    [InlineData("IntoChat.Mesh.Contracts.Extra", false)]
    [InlineData("DigitalBrain.Runtime.Orleans", false)]
    [InlineData("DigitalBrain.Identity", false)]
    [InlineData("System.Net.Http", false)]
    [InlineData("System.Diagnostics.Process", false)]
    [InlineData("System.Net.Sockets", false)]
    [InlineData("Microsoft.AspNetCore.Http", false)]
    [InlineData("Microsoft.CodeAnalysis.CSharp", false)]
    [InlineData("Microsoft.Build", false)]
    [InlineData("Something.Else", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TheAdmissionPolicyAdmitsContractsAndSafeAssembliesAndForbidsImplementationsAndHosts(string? assemblyName, bool admitted)
        => Assert.Equal(admitted, SandboxAdmittedReferences.IsAssemblyAllowed(assemblyName));

    [Fact]
    public void ForbiddenPrefixesCoverProcessNetworkHostAndIdentityImplementations()
    {
        Assert.Contains("System.Diagnostics.Process", SandboxAdmittedReferences.ForbiddenPrefixes);
        Assert.Contains("System.Net.Http", SandboxAdmittedReferences.ForbiddenPrefixes);
        Assert.Contains("IntoChat.OS.Modules.Identity", SandboxAdmittedReferences.ForbiddenPrefixes);
        Assert.Contains("IntoChat.OS.Host", SandboxAdmittedReferences.ForbiddenPrefixes);
        Assert.Contains("IntoChat.OS.Kernel", SandboxAdmittedReferences.ForbiddenPrefixes);
        Assert.All(SandboxAdmittedReferences.ForbiddenPrefixes, prefix => Assert.True(SandboxAdmittedReferences.IsForbidden(prefix)));
    }
}
