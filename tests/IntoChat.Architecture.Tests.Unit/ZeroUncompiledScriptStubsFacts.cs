namespace IntoChat.Architecture.Tests.Unit;

/// <summary>
/// Monotonic burn-down ratchet for uncompiled <c>software/*/*/scripts/*.cs</c> app stubs.
/// Slice 01 locks the baseline at 5; Slice 08 burns down to 1; Slice 09 burns down to 0.
/// </summary>
public sealed class ZeroUncompiledScriptStubsFacts
{
    public const int UncompiledSoftwareScriptStubsCeiling = 0;

    [Fact]
    public void UncompiledSoftwareScriptStubsDoNotExceedRatchetCeiling()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        var softwareDir = Path.Combine(root, "software");
        var stubs = new List<string>();

        foreach (var ownerDir in Directory.EnumerateDirectories(softwareDir))
        {
            foreach (var pkgDir in Directory.EnumerateDirectories(ownerDir))
            {
                var scriptsDir = Path.Combine(pkgDir, "scripts");
                if (!Directory.Exists(scriptsDir))
                {
                    continue;
                }

                foreach (var scriptFile in Directory.EnumerateFiles(scriptsDir, "*.cs", SearchOption.AllDirectories))
                {
                    stubs.Add(Path.GetRelativePath(root, scriptFile).Replace('\\', '/'));
                }
            }
        }

        Assert.True(
            stubs.Count <= UncompiledSoftwareScriptStubsCeiling,
            $"Uncompiled software/*/*/scripts/*.cs stubs ({stubs.Count}) exceeded ceiling ({UncompiledSoftwareScriptStubsCeiling}):\n"
            + string.Join('\n', stubs));
    }
}
