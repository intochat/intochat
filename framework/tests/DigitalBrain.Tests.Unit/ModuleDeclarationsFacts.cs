using DigitalBrain.Modules;
using DigitalBrain.Capabilities;

namespace DigitalBrain.Tests.Unit;

// 09-03 (T-09-08): privileged grants and secret declarations come from the manifest and fail closed.
public sealed class ModuleDeclarationsFacts
{
    private static ModuleManifest Manifest(string id, IReadOnlyList<PrivilegedGrant> privileged, params string[] secrets)
        => new ModuleManifest([], [], [], [], [.. secrets.Select(Secret.Named)]) { Id = id, Privileged = privileged };

    [Fact]
    public void PrivilegedGrantsAndDeclaredSecretsFailClosed()
    {
        Assert.Empty(new ModuleManifest([], [], [], [], []).Privileged);

        var declarations = new ModuleDeclarations([Manifest("auth", [new(Capability.Identity.V1, "Issue")]), Manifest("notes", [])]);
        Assert.True(declarations.IsPrivileged("auth", Capability.Identity.V1, "Issue"));
        Assert.False(declarations.IsPrivileged("auth", Capability.Identity.V1, "End"));
        Assert.False(declarations.IsPrivileged("auth", Capability.Secrets.V1, "Issue"));

        foreach (var moduleId in new string?[] { null, "", "notes", "unknown" })
        {
            Assert.False(declarations.IsPrivileged(moduleId, Capability.Identity.V1, "Issue"));
            var denied = Assert.Throws<PrivilegeDenied>(() => declarations.RequirePrivileged(moduleId, Capability.Identity.V1, "Issue"));
            Assert.IsAssignableFrom<UnauthorizedAccessException>(denied);
            Assert.Equal("Issue", denied.Member);
            Assert.Equal(Capability.Identity.V1, denied.Capability);
        }

        Assert.False(ModuleDeclarations.None.IsPrivileged("auth", Capability.Identity.V1, "Issue"));
        Assert.False(ModuleDeclarations.None.DeclaresSecret("auth", "signin-issuer"));

        var secretsDecl = new ModuleDeclarations([Manifest("auth", [], "signin-issuer")]);
        foreach (var (name, declared) in new[]
        {
            ("signin-issuer", true),
            ("signin-issuer:SigningKey", true),
            ("acs-email:ConnectionString", false),
            ("signin", false),
            (":SigningKey", false),
        })
        {
            Assert.Equal(declared, secretsDecl.DeclaresSecret("auth", name));
            Assert.False(secretsDecl.DeclaresSecret("notes", name));
            Assert.False(secretsDecl.DeclaresSecret(null, name));
        }
    }
}
