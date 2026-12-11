using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Tests.Unit.Controls;

// The selectors that were stateful Kit data nodes (such as Creator's graph-mode selector) are control.tabStrip children
// with a controlled selection: a select sent through the screen reaches the child, the screen stores the id and draws it back as the
// child's selectedId prop. An id the props do not list is refused by the parent before the child runs.
public sealed class SelectionChildrenFacts
{
    private static JsonElement Select(string id) => JsonSerializer.SerializeToElement(new { id });

    // The props of the child whose neuron id ends with "/{key}", anywhere in the view.
    private static JsonElement? ChildProps(JsonElement node, string key)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            if (node.TryGetProperty("kind", out var kind) && kind.GetString() == "neuronRef"
                && node.TryGetProperty("refKind", out var refKind) && refKind.GetString() == "child"
                && node.GetProperty("neuronUri").GetString()!.EndsWith("/" + key, StringComparison.Ordinal))
            {
                return node.GetProperty("props");
            }
            foreach (var property in node.EnumerateObject())
            {
                if (ChildProps(property.Value, key) is { } found) { return found; }
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in node.EnumerateArray())
            {
                if (ChildProps(item, key) is { } found) { return found; }
            }
        }
        return null;
    }

    private static async Task<JsonElement> PropsOf(IScreen screen, string key)
    {
        var view = await screen.Read() ?? throw new InvalidOperationException("The screen has no view.");
        return ChildProps(view.View, key) ?? throw new InvalidOperationException($"The view has no child '{key}'.");
    }

    [Fact]
    public async Task A_screen_tab_strip_round_trips_through_its_control_child()
    {
        using var person = Edge.AsPerson();
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(CreatorApp).Assembly).Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
        var creator = await os.Install<CreatorApp>();
        await creator.Request("open", new CreatorOpen());
        await os.Idle();

        Assert.Equal("code", creator.App.State.SkillTab);
        Assert.Equal("code", (await PropsOf(creator.Screen, CreatorView.SkillTabsKey)).GetProperty("selectedId").GetString());

        await creator.Screen.Dispatch(new Command(CreatorView.SkillTabsKey, "control.select", Select("spec")));
        await os.Idle();

        Assert.Equal("spec", creator.App.State.SkillTab);
        Assert.Equal("spec", (await PropsOf(creator.Screen, CreatorView.SkillTabsKey)).GetProperty("selectedId").GetString());
    }
}
