using IntoChat.Host.Surface;

namespace IntoChat.Tests.Unit.Sandbox;

// The sandbox assembly admission policy moved out of IntoChat.Contracts to the host layer, shared by the sandbox
// compiler boundary and the Kernel-side PE verifier. Its behavior is the same: module/component Contracts and safe
// BCL/DigitalBrain assemblies are admitted; module implementations, host, kernel and network/process assemblies are not.
public sealed class SandboxAdmittedReferencesFacts
{
    [Theory]
    [InlineData("IntoChat", true)]
    [InlineData("IntoChat.Contracts", true)]
    [InlineData("IntoChat.UI", true)]
    [InlineData("IntoChat.Modules.UI", true)]
    [InlineData("IntoChat.Modules.AI.Contracts", true)]
    [InlineData("IntoChat.Modules.Workspace.Contracts", true)]
    [InlineData("IntoChat.Mesh.Contracts", true)]
    [InlineData("DigitalBrain", true)]
    [InlineData("System.Runtime", true)]
    [InlineData("System.Collections", true)]
    [InlineData("Microsoft.Extensions.Logging.Abstractions", true)]
    [InlineData("netstandard", true)]
    [InlineData("mscorlib", true)]
    [InlineData("IntoChat.Kernel", false)]
    [InlineData("IntoChat.Host", false)]
    [InlineData("IntoChat.Boot.Contracts", false)]
    [InlineData("IntoChat.Core", false)]
    [InlineData("IntoChat.AppHost", false)]
    [InlineData("IntoChat.Sandbox", false)]
    [InlineData("IntoChat.Modules.AI", false)]
    [InlineData("IntoChat.Modules.Workspace", false)]
    [InlineData("IntoChat.Modules.Identity.Contracts", false)]
    [InlineData("IntoChat.Modules.Infrastructure", false)]
    [InlineData("IntoChat.Modules.Infrastructure.Contracts.Extra", false)]
    [InlineData("IntoChat.Mesh", false)]
    [InlineData("IntoChat.Mesh.Contracts.Extra", false)]
    [InlineData("DigitalBrain.Runtime.Orleans", false)]
    [InlineData("IntoChat.Identity", false)]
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
        Assert.Contains("IntoChat.Core", SandboxAdmittedReferences.ForbiddenPrefixes);
        Assert.Contains("IntoChat.Host", SandboxAdmittedReferences.ForbiddenPrefixes);
        Assert.Contains("IntoChat.Kernel", SandboxAdmittedReferences.ForbiddenPrefixes);
        Assert.All(SandboxAdmittedReferences.ForbiddenPrefixes, prefix => Assert.True(SandboxAdmittedReferences.IsForbidden(prefix)));
    }
}
