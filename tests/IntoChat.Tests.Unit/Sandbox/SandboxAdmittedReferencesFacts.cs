using IntoChat.Sandbox;
using IntoChat.Sdk.Sandbox;

namespace IntoChat.Tests.Unit.Sandbox;

public sealed class SandboxAdmittedReferencesFacts
{
    [Theory]
    [InlineData("IntoChat", true)]
    [InlineData("IntoChat.Sdk.Orleans", true)]
    [InlineData("IntoChat.Sdk.Secrets", true)]
    [InlineData("IntoChat.Sdk.Connectors", true)]
    [InlineData("IntoChat.Sdk.Settings", true)]
    [InlineData("IntoChat.Sdk.Identity", true)]
    [InlineData("IntoChat.Sdk.Cloud", true)]
    [InlineData("IntoChat.Sdk.UI", true)]
    [InlineData("IntoChat.Sdk.AI", true)]
    [InlineData("IntoChat.Sdk.Storage", true)]
    [InlineData("IntoChat.Sdk.Tools", true)]
    [InlineData("IntoChat.Sdk.Sandbox", true)]
    [InlineData("IntoChat.Sdk.Wire", false)]
    [InlineData("DigitalBrain", true)]
    [InlineData("Orleans.Core.Abstractions", true)]
    [InlineData("System.Runtime", true)]
    [InlineData("System.Collections", true)]
    [InlineData("Microsoft.Extensions.Logging.Abstractions", true)]
    [InlineData("netstandard", true)]
    [InlineData("mscorlib", true)]
    [InlineData("IntoChat.OS", false)]
    [InlineData("IntoChat.Software", false)]
    [InlineData("IntoChat.Runtime", false)]
    [InlineData("IntoChat.Custody", false)]
    [InlineData("IntoChat.Worker", false)]
    [InlineData("IntoChat.Provisioning", false)]
    [InlineData("IntoChat.BrainHost", false)]
    [InlineData("DigitalBrain.Runtime.Orleans", false)]
    [InlineData("System.Net.Http", false)]
    [InlineData("System.Diagnostics.Process", false)]
    [InlineData("System.Net.Sockets", false)]
    [InlineData("Microsoft.AspNetCore.Http", false)]
    [InlineData("Microsoft.CodeAnalysis.CSharp", false)]
    [InlineData("Microsoft.Build", false)]
    [InlineData("Something.Else", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    public void TheAdmissionPolicyAdmitsContractsAndSafeAssembliesAndForbidsImplementationsAndHosts(string? assemblyName, bool admitted)
    {
        Assert.Equal(admitted, PeAssemblyVerifier.IsAssemblyAllowed(assemblyName));
        Assert.Equal(admitted, BehaviorAlc.IsAssemblyAdmitted(assemblyName));
    }
}
