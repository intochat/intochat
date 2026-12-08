using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Modules.Apps.Tests;

// A share names one folder or file of the workspace mount. Every request under a share is resolved here, segment by
// segment, so no spelling of a path reaches anything outside it.
public sealed class SharePathFacts
{
    [Fact]
    public void NormalizeAndResolveEnforceWorkspaceShareBoundaries()
    {
        foreach (var (raw, expected) in new[] { ("/work/trip", "/work/trip"), ("work/trip/", "/work/trip"), ("\\work\\trip", "/work/trip"), ("/work/a/b.md", "/work/a/b.md") })
        {
            Assert.Equal(expected, SharePath.Normalize(raw));
        }

        foreach (var bad in new[] { "", "   ", "/", "/work", "/work/", "/Work/trip", "/local/trip", "/drive/trip", "/work/../local/x", "/work/a/./b", "/work/./a", "/work//a", "C:/x", "/work/C:/x", "/work/a\0b" })
        {
            Assert.Throws<ArgumentException>(() => SharePath.Normalize(bad));
        }

        foreach (var (share, folder, relative, expected) in new (string, bool, string?, string)[]
        {
            ("/work/trip", true, "", "/work/trip"), ("/work/trip", true, null, "/work/trip"),
            ("/work/trip", true, "day1/a.jpg", "/work/trip/day1/a.jpg"), ("/work/trip", true, "day1\\a.jpg", "/work/trip/day1/a.jpg"),
            ("/work/trip", true, "day1/", "/work/trip/day1"), ("/work/a.md", false, "", "/work/a.md"),
        })
        {
            Assert.Equal(expected, SharePath.Resolve(share, folder, relative));
        }

        foreach (var (share, folder, relative) in new[]
        {
            ("/work/trip", true, ".."), ("/work/trip", true, "../other"), ("/work/trip", true, "/work/other"),
            ("/work/trip", true, "/work/trip/day1"), ("/work/trip", true, "day1/../../other"), ("/work/trip", true, "./day1"),
            ("/work/trip", true, "day1//a"), ("/work/a", true, "../ab/x"), ("/work/trip", true, "/local/x"),
            ("/work/trip", true, "C:/x"), ("/work/trip", true, "a\0b"), ("/work/a.md", false, "x"),
        })
        {
            Assert.Throws<ArgumentException>(() => SharePath.Resolve(share, folder, relative));
        }
    }

    [Fact]
    public void A_sibling_whose_name_starts_with_the_shares_name_is_not_inside_it()
    {
        Assert.False(SharePath.IsInside("/work/a", "/work/ab/x"));
        Assert.True(SharePath.IsInside("/work/a", "/work/a/x"));
        Assert.True(SharePath.IsInside("/work/a", "/work/a"));
        Assert.False(SharePath.IsInside("/work/a/x", "/work/a"));
    }
}
