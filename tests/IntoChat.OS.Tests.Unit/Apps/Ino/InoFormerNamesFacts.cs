using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Kernel;
using IntoChat.OS.Kernel.Composition.Kernel;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Tests.Unit.Apps.Ino;

public sealed class InoFormerNamesFacts
{
    private static readonly IContractAssemblySource Assemblies = new ModuleInventory(OperatingSystemModules.Modules);

    [Fact]
    public void AFormerFullNameFindsTheRenamedContract() =>
        Assert.Equal(typeof(IFiles), LoadedContracts.Find("IntoChat.OS.Modules.Apps.IInoFiles", Assemblies));

    [Fact]
    public void AFormerWireAliasFindsTheRenamedContract() =>
        Assert.Equal(typeof(IFiles), KernelInvocationSink.ContractOf("ino.files"));
}
