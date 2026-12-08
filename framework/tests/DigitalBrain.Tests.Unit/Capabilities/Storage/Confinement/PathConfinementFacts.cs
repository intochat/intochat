using DigitalBrain.Capabilities.Storage.Confinement;

namespace DigitalBrain.Capabilities.Storage.Tests.Unit.Confinement;

public sealed class PathConfinementFacts
{
    private static readonly string[] UnixRoots = ["/data/work"];
    private static readonly string[] WindowsRoots = [@"C:\Work"];

    [Fact]
    public void UnixAndWindowsConfinement_ResolvesInsideRootsAndDeniesEscapesAndUnsafeNames()
    {
        Assert.Equal("/data/work/notes/a.txt", PathConfinement.Resolve(UnixRoots, "notes/a.txt", PathFlavor.Unix));
        Assert.Equal(ConfinementReason.Outside, Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve(UnixRoots, "../../etc/passwd", PathFlavor.Unix)).Reason);
        Assert.Equal(ConfinementReason.Outside, Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve(UnixRoots, "/data/other/a.txt", PathFlavor.Unix)).Reason);

        var hardDenied = Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve(UnixRoots, ".ssh/id_rsa", PathFlavor.Unix));
        Assert.Equal(ConfinementReason.HardDeny, hardDenied.Reason);
        Assert.Equal(ConfinementDenied.FixedMessage, hardDenied.Message);
        Assert.Equal(ConfinementReason.HardDeny, Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve(UnixRoots, "state/x", PathFlavor.Unix, osStateDir: "/data/work/state", secretsDir: null)).Reason);
        Assert.Equal(ConfinementReason.Empty, Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve(UnixRoots, " ", PathFlavor.Unix)).Reason);
        Assert.Equal(ConfinementReason.Control, Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve(UnixRoots, "a\u0001b", PathFlavor.Unix)).Reason);

        foreach (var (input, reason) in new[]
        {
            (@"\\?\C:\Work\a", ConfinementReason.Device),
            (@"C:\Work\a.txt:stream", ConfinementReason.Ads),
            (@"C:\Work\PROGRA~1", ConfinementReason.Name),
            (@"C:\Work\..\Windows", ConfinementReason.Outside),
        })
        {
            Assert.Equal(reason, Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve(WindowsRoots, input, PathFlavor.Windows)).Reason);
        }

        Assert.Equal(@"C:\Work\sub\a.txt", PathConfinement.Resolve(WindowsRoots, "sub/a.txt", PathFlavor.Windows));
        Assert.Equal("/data/work/deep", PathConfinement.Containing(["/data/work", "/data/work/deep"], "/data/work/deep/x", PathFlavor.Unix));
        Assert.Equal(ConfinementReason.Name, Assert.Throws<ConfinementDenied>(() => PathConfinement.ResolveForCreate(UnixRoots, ".", "a/b", PathFlavor.Unix)).Reason);
        Assert.Equal("/data/work/sub/new.txt", PathConfinement.ResolveForCreate(UnixRoots, "sub", "new.txt", PathFlavor.Unix));
        Assert.Contains("/etc", HardDenyList.For(PathFlavor.Unix, null, null));
        Assert.Contains(@"C:\Windows", HardDenyList.For(PathFlavor.Windows, null, null));
        Assert.Contains(".ssh", HardDenyList.Segments);

        Assert.False(PathConfinement.IsInside("/data/workX/a.txt", "/data/work", PathFlavor.Unix));
        Assert.False(PathConfinement.IsInside(@"C:\WorkX\a.txt", @"C:\Work", PathFlavor.Windows));
        Assert.True(PathConfinement.IsInside("/data/work/a.txt", "/data/work", PathFlavor.Unix));
        Assert.False(PathConfinement.IsInside("/data/Work/a.txt", "/data/work", PathFlavor.Unix));
        Assert.True(PathConfinement.IsInside(@"C:\WORK\a.txt", @"C:\Work", PathFlavor.Windows));
    }

    [Fact]
    public void ResolveUnder_EnforcesStrictContainmentAndSymlinkRules()
    {
        var root = Scratch();
        try
        {
            Assert.Equal(Path.Combine(root, "sub", "a.txt"), PathConfinement.ResolveUnder(root, "sub/a.txt", refuseLinks: true));
            Assert.Equal(ConfinementReason.Outside, Assert.Throws<ConfinementDenied>(() => PathConfinement.ResolveUnder(root, "..", refuseLinks: false)).Reason);
            Assert.Equal(ConfinementReason.Outside, Assert.Throws<ConfinementDenied>(() => PathConfinement.ResolveUnder(root, ".", refuseLinks: false)).Reason);
            Assert.Equal(ConfinementReason.Outside, Assert.Throws<ConfinementDenied>(() => PathConfinement.ResolveUnder(root, "../" + Path.GetFileName(root) + "X/a", refuseLinks: false)).Reason);
            Assert.Equal(ConfinementReason.Outside, Assert.Throws<ConfinementDenied>(() => PathConfinement.ResolveUnder(root, Path.GetTempPath(), refuseLinks: false)).Reason);
            Assert.Equal(ConfinementReason.Control, Assert.Throws<ConfinementDenied>(() => PathConfinement.ResolveUnder(root, "a\u0001b", refuseLinks: false)).Reason);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ResolveUnder_RefusesEscapingAndDanglingLinksWhileTrustingLinkedRoot()
    {
        var root = Scratch();
        var outside = Scratch();
        var real = Scratch();
        var parent = Scratch();
        try
        {
            File.WriteAllText(Path.Combine(outside, "secret.txt"), "s");
            LinkOrSkip(() => Directory.CreateSymbolicLink(Path.Combine(root, "jump"), outside));
            Assert.Equal(ConfinementReason.LinkEscape, Assert.Throws<ConfinementDenied>(() => PathConfinement.ResolveUnder(root, "jump/secret.txt", refuseLinks: true)).Reason);
            Assert.Equal(Path.Combine(root, "jump", "secret.txt"), PathConfinement.ResolveUnder(root, "jump/secret.txt", refuseLinks: false));

            var linkedRoot = Path.Combine(parent, "root");
            LinkOrSkip(() => Directory.CreateSymbolicLink(linkedRoot, real));
            Directory.CreateDirectory(Path.Combine(real, "sub"));
            Assert.Equal(Path.Combine(linkedRoot, "sub", "a.txt"), PathConfinement.ResolveUnder(linkedRoot, "sub/a.txt", refuseLinks: true));

            LinkOrSkip(() => File.CreateSymbolicLink(Path.Combine(root, "dangling.txt"), Path.Combine(root, "missing.txt")));
            Assert.Equal(ConfinementReason.LinkEscape, Assert.Throws<ConfinementDenied>(() => PathConfinement.RequireNoLinksBelow(root, Path.Combine(root, "dangling.txt"))).Reason);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
            Directory.Delete(parent, recursive: true);
            Directory.Delete(real, recursive: true);
        }
    }

    private static string Scratch()
    {
        var path = Path.Combine(Path.GetTempPath(), "db-confine-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static void LinkOrSkip(Action create)
    {
        try { create(); }
        catch (IOException ex) { Assert.Skip($"links are not available: {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { Assert.Skip($"links are not available: {ex.Message}"); }
    }
}
