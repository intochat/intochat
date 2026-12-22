using IntoChat.Software;

namespace IntoChat.Software.IntoChat.RoslynCompiler;

[SoftwarePackage("intochat", "roslyn-compiler", "1.0.0")]
public sealed class RoslynCompilerPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "roslyn-compiler"), "1.0.0")
    {
        Title = "Ephemeral Roslyn Compiler",
        Description = "On-demand networkless Roslyn .pe script compiler and BDD verifier that exits immediately after compilation.",
        Isolation = SoftwareIsolation.OsNativeSandbox,
        AllowOsNativeFallback = true,
        ProvidesNeuronAliases = ["IScriptCompiler"],
    };
}
