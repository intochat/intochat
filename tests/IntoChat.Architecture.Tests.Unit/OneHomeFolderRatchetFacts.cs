using System.Text.RegularExpressions;

namespace IntoChat.Architecture.Tests.Unit;

/// <summary>Only SovereignHome turns settings into a home folder; everything else takes the registered one.</summary>
public sealed partial class OneHomeFolderRatchetFacts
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
        // A label on the screen; no file is opened with it.
        "software/intochat/settings/Internal/Panes/AiProvidersScreen.cs",
    ];

    [Fact]
    public void OnlyTheLauncherAndTheResolverReadTheLauncherVariable()
        => Assert.Empty(FilesWith(LauncherVariable(), MayReadTheLauncherVariable));

    [Fact]
    public void OnlyTheResolverBuildsAPathFromTheDefaultFolder()
        => Assert.Empty(FilesWith(DefaultFolderPath(), MayNameTheDefaultFolder));

    [Theory]
    [InlineData("""Path.Combine(profile, ".intochat", "state")""", true)]
    [InlineData("""Path.Combine(profile, ".intochat/state")""", true)]
    [InlineData("""Path.Combine(profile, @".intochat\state")""", true)]
    [InlineData("""Expand("~/.intochat")""", true)]
    [InlineData("""Open($"{profile}/.intochat/state")""", true)]
    [InlineData("""Open(profile + "/.intochat")""", true)]
    [InlineData("""Path.Combine(profile, ".intochat-aspire")""", false)]
    [InlineData("""new Text("Stored privately in ~/.intochat with rollback")""", false)]
    [InlineData("""Path.ChangeExtension(file, ".intochatskill")""", false)]
    public void APathFromTheDefaultFolderIsRecognised(string code, bool isPath)
        => Assert.Equal(isPath, DefaultFolderPath().IsMatch(code));

    [GeneratedRegex("INTOCHAT_HOME", RegexOptions.CultureInvariant)]
    private static partial Regex LauncherVariable();

    // A text that is, or starts with, the folder: ".intochat", ".intochat/x", "~/.intochat", $"{home}/.intochat/x".
    // A sentence that only names the folder does not match.
    [GeneratedRegex("""["}](?:~?[/\\]+)?\.intochat["/\\{]""", RegexOptions.CultureInvariant)]
    private static partial Regex DefaultFolderPath();

    private static IEnumerable<string> FilesWith(Regex pattern, string[] allowed)
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        return ArchitectureSourceScanner.EnumerateHandwrittenCs(root, ProductFolders)
            .Where(file => pattern.IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(file => !allowed.Any(prefix => file.StartsWith(prefix, StringComparison.Ordinal)))
            .Order(StringComparer.Ordinal);
    }
}
