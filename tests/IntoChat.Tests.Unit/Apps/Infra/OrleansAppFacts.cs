using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using IntoChat.Invocation;
using IntoChat.Testing;
using IntoChat.UI;
using IntoChat.Apps.DevUI;
using IntoChat.Modules.AI.Agents.Context;
using IntoChat.Modules.Apps;
using IntoChat.Modules.UI;

namespace IntoChat.Apps.Tests.Unit.Infra;

// Unified DevUI Operator Console (app.devui) consolidating /devui/ Runtime Console and /orleans Grain Dashboard.
public sealed class OrleansAppFacts
{
    private static readonly BrainId TestBrain = new("infra-test");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IDisposable EnterPerson()
        => IntoChat.Tests.TestEdge.Authority.Enter(
            IntoChat.Tests.TestEdge.Authority.Person("owner", "owner", TestBrain));

    [Fact]
    public void DevUiApp_HasZeroMutableInstanceFields_And_RegisteredInNativeCatalog()
    {
        var devUiFields = typeof(DevUiApp)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(static f => !f.IsDefined(typeof(CompilerGeneratedAttribute), false))
            .ToArray();
        Assert.Empty(devUiFields);

        var screen = IntoChat.BrainHost.BrainHostModule.Descriptor.Screens.Single(s => s.NeuronType == "app.devui");
        Assert.Equal("Developer", screen.Category);
    }

    [Fact]
    public void DevUiAppState_EnforcesRuleGuards_AndRendersFullBleedWebBrowser()
    {
        var initial = new DevUiAppState();
        foreach (var section in DevUiAppState.SupportedSections)
        {
            var next = initial.SelectSection(section);
            Assert.True(next.IsAccepted);
            Assert.Equal(section, next.Next.Section);
        }

        var filtered = initial.FilterByGrain("AgentNeuron");
        Assert.True(filtered.IsAccepted);
        Assert.Equal("grains", filtered.Next.Section);
        Assert.Equal("AgentNeuron", filtered.Next.GrainFilter);

        var badSection = initial.SelectSection("invalid-tab");
        Assert.True(badSection.IsRefused);
        Assert.Contains("invalid_section", badSection.Rejection.Rules, StringComparer.Ordinal);

        var badGrain = initial.FilterByGrain("bad/grain?filter");
        Assert.True(badGrain.IsRefused);
        Assert.Contains("invalid_grain_filter", badGrain.Rejection.Rules, StringComparer.Ordinal);

        var preview = IntoChat.Tests.Support.ScreenPreview.Render<DevUiApp, DevUiAppState>(initial);
        var shell = Assert.IsType<AppShellNode>(preview);
        Assert.Equal("devui-shell", shell.Key);
        Assert.Null(shell.Sidebar);
        Assert.Null(shell.Inspector);

        var browser = Assert.IsType<WebBrowser>(shell.Body);
        Assert.Equal("devui-browser", browser.Key);
        Assert.Equal(920, browser.Height);
        Assert.Equal("/devui/", browser.Url);

        var wire = JsonSerializer.Serialize(preview, RuntimeProtocol.OptionsFor(typeof(Node)));
        Assert.DoesNotContain("\"mono\":true", wire, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DevUiApp_SupportsINavigatedToGrainDeepLinks_SectionSwitching_AndINavigatedFromGuards()
    {
        using var person = EnterPerson();
        await using var os = TestHost.Local();
        os.RegisterCatalog();
        os.Register(typeof(DevUiApp).Assembly);

        var screen = os.Get<IScreen>(new NeuronId(TestBrain, "app.devui", "default"));
        var opened = await screen.Open();
        Assert.NotNull(opened);
        Assert.Contains("/devui/", opened!.View.GetRawText(), StringComparison.Ordinal);

        await screen.Click("devui:section:silos");
        await os.Idle();
        var silosView = await screen.Open();
        Assert.Contains("/orleans#/silos", silosView!.View.GetRawText(), StringComparison.Ordinal);

        await screen.Request(new DevUiOpen(GrainFilter: "IntoChat.Neurons.AgentNeuron"));
        await os.Idle();

        var grainView = await screen.Open();
        var grainWire = grainView!.View.GetRawText();
        Assert.Contains("/orleans#/grains/IntoChat.Neurons.AgentNeuron", grainWire, StringComparison.Ordinal);
        Assert.Contains("Grain: IntoChat.Neurons.AgentNeuron", grainWire, StringComparison.Ordinal);

        await screen.Request(new DevUiOpen(GrainFilter: "../bad?inject=1"));
        await os.Idle();
        var badGrainWire = (await screen.Open())!.View.GetRawText();
        Assert.Contains("invalid_grain_filter", badGrainWire, StringComparison.Ordinal);
        Assert.Contains("/orleans#/grains/IntoChat.Neurons.AgentNeuron", badGrainWire, StringComparison.Ordinal);

        await screen.Click("devui:clear-filter");
        await os.Idle();
        var clearedWire = (await screen.Open())!.View.GetRawText();
        Assert.Contains("/orleans#/grains", clearedWire, StringComparison.Ordinal);
        Assert.DoesNotContain("/orleans#/grains/IntoChat.Neurons.AgentNeuron", clearedWire, StringComparison.Ordinal);

        await screen.Request(new DevUiOpen(Input: "/orleans#/reminders"));
        await os.Idle();
        Assert.Contains("/orleans#/reminders", (await screen.Open())!.View.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CrossWindowOpenAppIntents_PlainInputs_DeepLinkDevUi()
    {
        using var person = EnterPerson();
        await using var os = TestHost.Local();
        os.RegisterCatalog();
        os.Register(typeof(DevUiApp).Assembly);

        var devui = os.Get<IScreen>(new NeuronId(TestBrain, "app.devui", "default"));
        _ = await devui.Open();

        var plainIntent = AppSignals.OpenApp("orleans", "EngineerFlow");
        var plainQuery = ParseQuery(new Uri(plainIntent.Arg!).Query);
        await devui.Request(new DevUiOpen(Input: plainQuery["input"]));
        await os.Idle();
        var wire = (await devui.Open())!.View.GetRawText();
        Assert.Contains("/orleans#/grains/EngineerFlow", wire, StringComparison.Ordinal);
        Assert.Contains("Grain: EngineerFlow", wire, StringComparison.Ordinal);

        await devui.Request(new DevUiOpen(GrainFilter: "AgentNeuron"));
        await os.Idle();
        var typedWire = (await devui.Open())!.View.GetRawText();
        Assert.Contains("/orleans#/grains/AgentNeuron", typedWire, StringComparison.Ordinal);
    }

    private static Dictionary<string, string> ParseQuery(string rawQuery)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in rawQuery.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0)
            {
                result[Uri.UnescapeDataString(pair[..eq])] = Uri.UnescapeDataString(pair[(eq + 1)..]);
            }
        }

        return result;
    }
}
