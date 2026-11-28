using DigitalBrain.Capabilities.Storage.Confinement;

namespace DigitalBrain.Capabilities.Storage.Tests.Unit.Confinement;

public sealed class PathConfinementFacts
{
    private static readonly string[] UnixRoots = ["/data/work"];
    private static readonly string[] WindowsRoots = [@"C:\Work"];

    [Fact]
    public void Relative_path_resolves_inside_the_root()
        => Assert.Equal("/data/work/notes/a.txt", PathConfinement.Resolve(UnixRoots, "notes/a.txt", PathFlavor.Unix));

    [Fact]
    public void Dotdot_escape_is_denied_as_outside()
    {
        var denied = Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve(UnixRoots, "../../etc/passwd", PathFlavor.Unix));
        Assert.Equal(ConfinementReason.Outside, denied.Reason);
    }

    [Fact]
    public void Absolute_path_outside_the_roots_is_denied()
    {
        var denied = Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve(UnixRoots, "/data/other/a.txt", PathFlavor.Unix));
        Assert.Equal(ConfinementReason.Outside, denied.Reason);
    }

    [Fact]
    public void Hard_denied_segment_inside_a_root_is_denied_with_the_fixed_message()
    {
        var denied = Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve(UnixRoots, ".ssh/id_rsa", PathFlavor.Unix));
        Assert.Equal(ConfinementReason.HardDeny, denied.Reason);
        Assert.Equal(ConfinementDenied.FixedMessage, denied.Message);
    }

    [Fact]
    public void State_directory_given_by_the_host_is_denied()
    {
        var denied = Assert.Throws<ConfinementDenied>(() =>
            PathConfinement.Resolve(UnixRoots, "state/x", PathFlavor.Unix, osStateDir: "/data/work/state", secretsDir: null));
        Assert.Equal(ConfinementReason.HardDeny, denied.Reason);
    }

    [Fact]
    public void Empty_and_control_characters_are_denied()
    {
        Assert.Equal(ConfinementReason.Empty, Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve(UnixRoots, " ", PathFlavor.Unix)).Reason);
        Assert.Equal(ConfinementReason.Control, Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve(UnixRoots, "a\u0001b", PathFlavor.Unix)).Reason);
    }

    [Theory]
    [InlineData(@"\\?\C:\Work\a", ConfinementReason.Device)]
    [InlineData(@"C:\Work\a.txt:stream", ConfinementReason.Ads)]
    [InlineData(@"C:\Work\PROGRA~1", ConfinementReason.Name)]
    [InlineData(@"C:\Work\..\Windows", ConfinementReason.Outside)]
    public void Windows_flavor_denies_unsafe_names(string input, ConfinementReason reason)
        => Assert.Equal(reason, Assert.Throws<ConfinementDenied>(() => PathConfinement.Resolve(WindowsRoots, input, PathFlavor.Windows)).Reason);

    [Fact]
    public void Windows_flavor_resolves_inside_the_root_case_insensitively()
        => Assert.Equal(@"C:\Work\sub\a.txt", PathConfinement.Resolve(WindowsRoots, "sub/a.txt", PathFlavor.Windows));

    [Fact]
    public void Containing_returns_the_longest_matching_root()
        => Assert.Equal("/data/work/deep", PathConfinement.Containing(["/data/work", "/data/work/deep"], "/data/work/deep/x", PathFlavor.Unix));

    [Fact]
    public void ResolveForCreate_rejects_names_with_separators()
        => Assert.Equal(ConfinementReason.Name, Assert.Throws<ConfinementDenied>(() => PathConfinement.ResolveForCreate(UnixRoots, ".", "a/b", PathFlavor.Unix)).Reason);

    [Fact]
    public void ResolveForCreate_places_the_leaf_under_the_parent()
        => Assert.Equal("/data/work/sub/new.txt", PathConfinement.ResolveForCreate(UnixRoots, "sub", "new.txt", PathFlavor.Unix));

    [Fact]
    public void HardDenyList_names_the_platform_system_directories()
    {
        Assert.Contains("/etc", HardDenyList.For(PathFlavor.Unix, null, null));
        Assert.Contains(@"C:\Windows", HardDenyList.For(PathFlavor.Windows, null, null));
        Assert.Contains(".ssh", HardDenyList.Segments);
    }
    [Fact]
    public void A_sibling_that_shares_the_root_prefix_is_not_inside()
    {
        Assert.False(PathConfinement.IsInside("/data/workX/a.txt", "/data/work", PathFlavor.Unix));
        Assert.False(PathConfinement.IsInside(@"C:\WorkX\a.txt", @"C:\Work", PathFlavor.Windows));
        Assert.True(PathConfinement.IsInside("/data/work/a.txt", "/data/work", PathFlavor.Unix));
    }

    [Fact]
    public void Unix_flavor_compares_case_sensitively_and_windows_does_not()
    {
        Assert.False(PathConfinement.IsInside("/data/Work/a.txt", "/data/work", PathFlavor.Unix));
        Assert.True(PathConfinement.IsInside(@"C:\WORK\a.txt", @"C:\Work", PathFlavor.Windows));
    }

    [Fact]
    public void ResolveUnder_places_a_relative_path_strictly_below_the_root()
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
    public void ResolveUnder_refuses_a_link_below_the_root_that_escapes_it()
    {
        var root = Scratch();
        var outside = Scratch();
        try
        {
            File.WriteAllText(Path.Combine(outside, "secret.txt"), "s");
            LinkOrSkip(() => Directory.CreateSymbolicLink(Path.Combine(root, "jump"), outside));
            var denied = Assert.Throws<ConfinementDenied>(() => PathConfinement.ResolveUnder(root, "jump/secret.txt", refuseLinks: true));
            Assert.Equal(ConfinementReason.LinkEscape, denied.Reason);
            Assert.Equal(Path.Combine(root, "jump", "secret.txt"), PathConfinement.ResolveUnder(root, "jump/secret.txt", refuseLinks: false));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void ResolveUnder_trusts_a_linked_root_itself()
    {
        var real = Scratch();
        var parent = Scratch();
        try
        {
            var linkedRoot = Path.Combine(parent, "root");
            LinkOrSkip(() => Directory.CreateSymbolicLink(linkedRoot, real));
            Directory.CreateDirectory(Path.Combine(real, "sub"));
            Assert.Equal(Path.Combine(linkedRoot, "sub", "a.txt"), PathConfinement.ResolveUnder(linkedRoot, "sub/a.txt", refuseLinks: true));
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
            Directory.Delete(real, recursive: true);
        }
    }

    [Fact]
    public void RequireNoLinksBelow_refuses_a_dangling_link()
    {
        var root = Scratch();
        try
        {
            LinkOrSkip(() => File.CreateSymbolicLink(Path.Combine(root, "dangling.txt"), Path.Combine(root, "missing.txt")));
            Assert.Equal(ConfinementReason.LinkEscape,
                Assert.Throws<ConfinementDenied>(() => PathConfinement.RequireNoLinksBelow(root, Path.Combine(root, "dangling.txt"))).Reason);
        }
        finally { Directory.Delete(root, recursive: true); }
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
