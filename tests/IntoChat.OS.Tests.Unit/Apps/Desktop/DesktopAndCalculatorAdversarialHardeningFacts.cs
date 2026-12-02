using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Desktop;
using IntoChat.OS.Modules.Apps;
using Xunit;

namespace IntoChat.OS.Apps.Tests.Unit.Desktop;

[Collection(nameof(RecordingApp))]
public sealed class DesktopAndCalculatorAdversarialHardeningFacts
{
    [Fact]
    public async Task DesktopApp_WindowLimit_CapsAt8Windows_RejectsNinthWindow()
    {
        using var person = Edge.AsPerson();
        await using var os = TestOS.Local();
        os.Register<DesktopRecordsNeuron>();
        os.Register<TestViewportNeuron>();
        os.Register<TestWorkspaceNeuron>();
        os.RegisterCatalog();
        os.Register(typeof(DesktopApp).Assembly).Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);

        var desktop = await os.Install<DesktopApp>();

        string[] appsToOpen =
        [
            "ino", "usage", "creator", "tasks", "gallery", "markdraw", "friends", "settings"
        ];

        foreach (var app in appsToOpen)
        {
            await desktop.Request("open", new DesktopOpen(app));
            await os.Idle();
        }

        Assert.Equal(8, desktop.App.State.Windows.Length);

        await desktop.Request("open", new DesktopOpen("photocraft"));
        await os.Idle();

        Assert.Equal(8, desktop.App.State.Windows.Length);
        Assert.DoesNotContain(desktop.App.State.Windows, w => w.Tabs.Any(t => t.Id == "photocraft"));
    }

    [Fact]
    public async Task DesktopApp_TabLimit_CapsAt8TabsPerWindow_RejectsNinthTab()
    {
        using var person = Edge.AsPerson();
        await using var os = TestOS.Local();
        os.Register<DesktopRecordsNeuron>();
        os.Register<TestViewportNeuron>();
        os.Register<TestWorkspaceNeuron>();
        os.RegisterCatalog();
        os.Register(typeof(DesktopApp).Assembly).Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);

        var desktop = await os.Install<DesktopApp>();

        await desktop.Request("open", new DesktopOpen("usage"));
        await os.Idle();

        var win = desktop.App.State.Windows.First(w => w.Tabs.Any(t => t.Id == "usage"));
        var winId = win.Id;

        for (var i = 0; i < 7; i++)
        {
            await desktop.Request("newtab", new DesktopNewTab(winId));
            await os.Idle();
        }

        var fullWin = desktop.App.State.Windows.First(w => w.Id == winId);
        Assert.Equal(8, fullWin.Tabs.Length);

        await desktop.Request("newtab", new DesktopNewTab(winId));
        await os.Idle();

        var cappedWin = desktop.App.State.Windows.First(w => w.Id == winId);
        Assert.Equal(8, cappedWin.Tabs.Length);
    }

    [Fact]
    public async Task DesktopApp_PinInvariant_InoAndDesktop_CannotBeUnpinned()
    {
        using var person = Edge.AsPerson();
        await using var os = TestOS.Local();
        os.Register<DesktopRecordsNeuron>();
        os.Register<TestViewportNeuron>();
        os.Register<TestWorkspaceNeuron>();
        os.RegisterCatalog();
        os.Register(typeof(DesktopApp).Assembly).Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);

        var desktop = await os.Install<DesktopApp>();

        Assert.Contains("ino", desktop.App.State.PinnedApps, StringComparer.OrdinalIgnoreCase);

        await desktop.Request("unpin", new DesktopUnpinApp("ino"));
        await os.Idle();

        Assert.Contains("ino", desktop.App.State.PinnedApps, StringComparer.OrdinalIgnoreCase);

        await desktop.Request("unpin", new DesktopUnpinApp("desktop"));
        await os.Idle();

        Assert.DoesNotContain("desktop", desktop.App.State.PinnedApps, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DesktopApp_Close_NonExistentWindow_ExecutesIdempotentlyWithoutException()
    {
        using var person = Edge.AsPerson();
        await using var os = TestOS.Local();
        os.Register<DesktopRecordsNeuron>();
        os.Register<TestViewportNeuron>();
        os.Register<TestWorkspaceNeuron>();
        os.RegisterCatalog();
        os.Register(typeof(DesktopApp).Assembly).Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);

        var desktop = await os.Install<DesktopApp>();

        await desktop.Request("open", new DesktopOpen("usage"));
        await os.Idle();
        var winCount = desktop.App.State.Windows.Length;

        await desktop.Request("close", new DesktopClose("non-existent-win-999"));
        await os.Idle();

        Assert.Equal(winCount, desktop.App.State.Windows.Length);
    }
}
