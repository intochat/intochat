namespace IntoChat.Architecture.Tests.Unit;

/// <summary>Only SovereignHome turns settings into a home folder; everything else takes the registered one.</summary>
public sealed class OneHomeFolderRatchetFacts
{
    private static readonly string[] ProductFolders = ["framework", "sdk", "os", "software", "tools"];

    private static readonly string[] MayReadTheLauncherVariable =
    [
        "sdk/IntoChat.Sdk.Sandbox/Hosting/SovereignHome.cs",
        "os/IntoChat.OS/Boot/IntoChatLauncher.cs",
        // Deleted with the bundled database.
        "software/postgres/postgres/Internal/LocalPostgresHost.cs",
    ];

    private static readonly string[] MayNameTheDefaultFolder =
    [
        "sdk/IntoChat.Sdk.Sandbox/Hosting/SovereignHome.cs",
        // Deny lists and path-segment checks: they refuse the folder, they do not build a path to it.
        "os/IntoChat.OS/Custody/Host/Configuration/IntoChatOSHostConventions.cs",
        "software/artcraft/suite/Internal/ArtCraftWebEndpoints.cs",
        "software/artcraft/suite/Internal/ArtCraftStudio.cs",
        "software/intochat/files/",
    ];

    [Fact]
    public void OnlyTheLauncherAndTheResolverReadTheLauncherVariable()
        => Assert.Empty(FilesWith("INTOCHAT_HOME", MayReadTheLauncherVariable));

    [Fact]
    public void OnlyTheResolverBuildsAPathFromTheDefaultFolder()
        => Assert.Empty(FilesWith("\".intochat\"", MayNameTheDefaultFolder));

    private static IEnumerable<string> FilesWith(string literal, string[] allowed)
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        return ArchitectureSourceScanner.EnumerateHandwrittenCs(root, ProductFolders)
            .Where(file => File.ReadAllText(file).Contains(literal, StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(file => !allowed.Any(prefix => file.StartsWith(prefix, StringComparison.Ordinal)))
            .Order(StringComparer.Ordinal);
    }
}
