using DigitalBrain.Testing;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Viewport;
using IntoChat.OS.Modules.Flutter.Workspace;
using IntoChat.OS.Runtime;
using TestOS = DigitalBrain.Testing.TestOS;
using Xunit;

namespace IntoChat.OS.Modules.Flutter;

public sealed class WorkspaceWindowsFacts
{

    [Fact]
    public void WorkspaceWindows_Derive_PlacesUpTo24Windows()
    {
        var views = Enumerable.Range(1, 24)
            .Select(i => new WorkspaceViewRef($"v-{i}", $"owner/apps/app-{i}", "full", ""))
            .ToArray();

        var windows = WorkspaceWindows.Derive(views, "v-1");

        Assert.Equal(24, windows.Length);
        for (var i = 0; i < 24; i++)
        {
            Assert.Single(windows[i].Tabs);
            Assert.Equal($"v-{i + 1}", windows[i].Tabs[0].Id);
            Assert.Equal($"v-{i + 1}", windows[i].ActiveTabId);
        }
    }

    [Fact]
    public void WorkspaceWindows_Derive_Exceeding24Windows_PlacesIntoExistingWindows()
    {
        // 26 views: 24 windows; Place adds overflow views 25 and 26 to the first window with room (w-1 -> 3 tabs).
        var views = Enumerable.Range(1, 26)
            .Select(i => new WorkspaceViewRef($"v-{i}", $"owner/apps/app-{i}", "full", ""))
            .ToArray();

        var windows = WorkspaceWindows.Derive(views, "v-1");

        Assert.Equal(24, windows.Length);
        Assert.Equal(3, windows[0].Tabs.Length);
        Assert.Single(windows[1].Tabs);
        Assert.Equal("v-1", windows[0].ActiveTabId);
    }

    [Fact]
    public void WorkspaceWindows_Reconcile_CapsTabsAt8_EvictsOldestUnfocusedTab()
    {
        // A single window holding 9 tabs, with v-9 focused: caps w-1 at 8 tabs and places evicted v-2 into w-2.
        var tabs = Enumerable.Range(1, 9)
            .Select(i => new WorkspaceViewRef($"v-{i}", $"owner/apps/app-{i}", "full", ""))
            .ToArray();

        var window = new WorkspaceWindow("w-1", tabs, "v-1");
        var reconciled = WorkspaceWindows.Reconcile([window], tabs, "v-9");

        Assert.Equal(2, reconciled.Length);
        Assert.Equal(8, reconciled[0].Tabs.Length);
        Assert.Contains(reconciled[0].Tabs, t => t.Id == "v-9");
        Assert.Equal("v-9", reconciled[0].ActiveTabId);
        Assert.Single(reconciled[1].Tabs);
        Assert.Equal("v-2", reconciled[1].Tabs[0].Id);
    }

    [Fact]
    public void WorkspaceWindows_Reconcile_CapsWindowsAt24_EvictsOldestUnfocusedWindow()
    {
        // 25 windows, each with 1 tab. Window 25 has focused view v-25.
        var views = Enumerable.Range(1, 25)
            .Select(i => new WorkspaceViewRef($"v-{i}", $"owner/apps/app-{i}", "full", ""))
            .ToArray();

        var twentyFiveWindows = Enumerable.Range(1, 25)
            .Select(i => new WorkspaceWindow($"w-{i}", [views[i - 1]], $"v-{i}"))
            .ToArray();

        var reconciled = WorkspaceWindows.Reconcile(twentyFiveWindows, views, "v-25");

        Assert.Equal(24, reconciled.Length);
        // The window containing focused view v-25 is preserved
        Assert.Contains(reconciled, w => w.Tabs.Any(t => t.Id == "v-25"));
        // Oldest unfocused window w-1 was evicted
        Assert.DoesNotContain(reconciled, w => w.Id == "w-1");
    }

    [Fact]
    public void WorkspaceWindows_Derive_Exceeding192Views_EvictsOldestUnfocusedTab()
    {
        // 193 views with v-50 focused. The first 192 fill the 24x8 grid (w-1: v-1, v-25..v-31; ...),
        // so v-193 evicts from w-1: its oldest tab that is neither focused nor active (v-25, since v-1 is active).
        var views = Enumerable.Range(1, 193)
            .Select(i => new WorkspaceViewRef($"v-{i}", $"owner/apps/app-{i}", "full", ""))
            .ToArray();

        var windows = WorkspaceWindows.Derive(views, "v-50");

        Assert.Equal(24, windows.Length);
        var totalTabs = windows.Sum(w => w.Tabs.Length);
        Assert.Equal(192, totalTabs);
        // Every window has at most 8 tabs
        Assert.All(windows, w => Assert.InRange(w.Tabs.Length, 1, 8));
        // Focused view v-50 is preserved, and its window keeps it active
        var focusedWindow = Assert.Single(windows, w => w.Tabs.Any(t => t.Id == "v-50"));
        Assert.Equal("v-50", focusedWindow.ActiveTabId);

        // The victim is exactly w-1's oldest unfocused, non-active tab: v-25
        Assert.DoesNotContain(windows.SelectMany(w => w.Tabs), t => t.Id == "v-25");
        var firstWindow = Assert.Single(windows, w => w.Id == "w-1");
        Assert.Equal(8, firstWindow.Tabs.Length);
        // w-1's active tab survived and is still active
        Assert.Contains(firstWindow.Tabs, t => t.Id == "v-1");
        Assert.Equal("v-1", firstWindow.ActiveTabId);
        // The inbound 193rd view took the vacated slot in that window
        Assert.Contains(firstWindow.Tabs, t => t.Id == "v-193");
    }

    [Fact]
    public async Task WorkspaceNeuron_OpenWindow_OpensAndFocusesBuiltInStudios()
    {
        using var person = Edge.AsPerson("owner");
        await using var os = TestOS.Local().Register(typeof(FlutterModule).Assembly);

        var ws = os.Get<IWorkspace>(DigitalBrain.Contracts.PlainNeuronContracts.IdOf(typeof(IWorkspace), IWorkspace.Key("owner")));

        var figcraftState = await ws.OpenWindow("figcraft");
        Assert.Contains(figcraftState.Windows, w => w.Tabs.Any(t => t.Id == "figcraft"));
        Assert.Equal("figcraft", figcraftState.FocusedViewId);

        var filmcraftState = await ws.OpenWindow("filmcraft");
        Assert.Contains(filmcraftState.Windows, w => w.Tabs.Any(t => t.Id == "figcraft"));
        Assert.Contains(filmcraftState.Windows, w => w.Tabs.Any(t => t.Id == "filmcraft"));
        Assert.Equal("filmcraft", filmcraftState.FocusedViewId);
    }

    [Fact]
    public async Task WorkspaceNeuron_Close_RemovesAppAndMaintainsFocusedViewId()
    {
        using var person = Edge.AsPerson("owner");
        await using var os = TestOS.Local().Register(typeof(FlutterModule).Assembly);

        var ws = os.Get<IWorkspace>(DigitalBrain.Contracts.PlainNeuronContracts.IdOf(typeof(IWorkspace), IWorkspace.Key("owner")));
        var initial = await ws.Read();
        Assert.NotNull(initial);

        // Show calculator
        await ws.Show("owner/apps/calculator", "op-1", initial.Revision);
        var afterShow = await ws.Read();
        Assert.Contains("owner/apps/calculator", afterShow.Open);
        Assert.Contains(afterShow.OpenViews, v => v.App == "owner/apps/calculator");
        Assert.Equal("calculator", afterShow.FocusedViewId);

        // Close calculator
        await ws.Close("owner/apps/calculator", "op-2", afterShow.Revision);
        var afterClose = await ws.Read();
        Assert.DoesNotContain("owner/apps/calculator", afterClose.Open);
        Assert.DoesNotContain(afterClose.OpenViews, v => v.App == "owner/apps/calculator");
        // FocusedViewId should be maintained or null/fallback
        Assert.NotEqual("calculator", afterClose.FocusedViewId);
    }

    [Fact]
    public async Task WorkspaceNeuron_Show_AddsViewAndSetsFocus()
    {
        using var person = Edge.AsPerson("owner");
        await using var os = TestOS.Local().Register(typeof(FlutterModule).Assembly);

        var ws = os.Get<IWorkspace>(DigitalBrain.Contracts.PlainNeuronContracts.IdOf(typeof(IWorkspace), IWorkspace.Key("owner")));
        var initial = await ws.Read();

        var state = await ws.Show("owner/apps/creator", "op-show", initial.Revision);
        Assert.Contains("owner/apps/creator", state.Open);
        Assert.Contains(state.OpenViews, v => v.App == "owner/apps/creator");
        Assert.Equal("creator", state.FocusedViewId);
    }

    [Fact]
    public async Task WorkspaceNeuron_RefusesDirectPersonAndForeignAppApplyCalls()
    {
        var brain = new BrainId("owner");
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", brain));
        await using var os = TestOS.Local().Register(typeof(FlutterModule).Assembly);

        var ws = os.Get<IWorkspace>(DigitalBrain.Contracts.PlainNeuronContracts.IdOf(typeof(IWorkspace), IWorkspace.Key("owner")));
        var initial = await ws.Read();

        using (os.Edge.Enter(os.Edge.Person("alice", "acct", brain)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                ws.Apply(new WorkspaceUpdate([], null, []), "direct-person", initial.Revision));
        }

        var foreignKey = IntoChat.OS.Host.Primitives.AppRef.Of(brain, "other").Key;
        using (os.Edge.Enter(os.Edge.App(foreignKey, new DigitalBrain.Access.Actor.Person("alice", "acct"), brain)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                ws.Apply(new WorkspaceUpdate([], null, []), "foreign-app", initial.Revision));
        }
    }
}
