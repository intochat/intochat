using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.UI;
using IntoChat.Software.Calls.Internal;
using Xunit;

namespace IntoChat.Tests.Unit.Calls;

public sealed class CallsScreenDockAndStageFacts
{
    private static string SerializeView(View view)
        => JsonSerializer.Serialize(view, RuntimeProtocol.OptionsFor(typeof(View)));

    [Fact]
    public async Task MicButtonTogglesMuteInOneClickWithoutOpeningDevicePicker()
    {
        var state = new InMemoryPersistentState<CallsScreenState> { State = new CallsScreenState() };
        var screen = new CallsScreen(state);

        await screen.On(new CallsScreenJoinRoom("design-sync"));
        var initialJson = SerializeView(screen.Render());

        using var doc = JsonDocument.Parse(initialJson);
        var dock = FindNodeByKey(doc.RootElement, "dock:calls");
        Assert.NotNull(dock);

        var actions = dock!.Value.GetProperty("actions").EnumerateArray().ToArray();
        Assert.Equal(6, actions.Length);

        var micAction = Assert.Single(actions, a => a.GetProperty("key").GetString() == "btn:mic");
        Assert.Equal("calls.screen.toggle-mute", micAction.GetProperty("command").GetProperty("signal").GetString());
        Assert.Equal("mic", micAction.GetProperty("icon").GetString());

        var devicesAction = Assert.Single(actions, a => a.GetProperty("key").GetString() == "btn:audio-devices");
        Assert.Equal("calls.screen.toggle-device-picker", devicesAction.GetProperty("command").GetProperty("signal").GetString());

        Assert.DoesNotContain(actions, a => a.GetProperty("key").GetString() == "btn:record");

        await screen.On(new CallsToggleMute());
        Assert.True(state.State.MicMuted);
        Assert.False(state.State.DevicePickerOpen);

        var mutedJson = SerializeView(screen.Render());
        Assert.Contains("\"icon\":\"mic-off\"", mutedJson, StringComparison.Ordinal);
        Assert.Contains("\"tone\":\"danger\"", mutedJson, StringComparison.Ordinal);
        Assert.Contains("Muted", mutedJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AudioDevicesPopoverRendersSelectorsWithoutRedundantMuteButton()
    {
        var state = new InMemoryPersistentState<CallsScreenState> { State = new CallsScreenState() };
        var screen = new CallsScreen(state);

        await screen.On(new CallsScreenJoinRoom("design-sync"));
        await screen.On(new CallsToggleDevicePicker());
        Assert.True(state.State.DevicePickerOpen);

        var json = SerializeView(screen.Render());
        Assert.Contains("popover:audio-devices", json, StringComparison.Ordinal);
        Assert.Contains("select:audio-mic", json, StringComparison.Ordinal);
        Assert.Contains("select:audio-speaker", json, StringComparison.Ordinal);
        Assert.DoesNotContain("btn:toggle-mute", json, StringComparison.Ordinal);
        Assert.Contains("toggle:live-transcription", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CopyLinkActionCarriesCopyIntentAndShowsConfirmationPill()
    {
        var state = new InMemoryPersistentState<CallsScreenState> { State = new CallsScreenState() };
        var screen = new CallsScreen(state);

        await screen.On(new CallsScreenJoinRoom("design-sync"));
        var json = SerializeView(screen.Render());

        using var doc = JsonDocument.Parse(json);
        var dock = FindNodeByKey(doc.RootElement, "dock:calls");
        Assert.NotNull(dock);

        var copyAction = Assert.Single(
            dock!.Value.GetProperty("actions").EnumerateArray(),
            a => a.GetProperty("key").GetString() == "btn:copy-link");

        Assert.Equal("calls.screen.copy-link", copyAction.GetProperty("command").GetProperty("signal").GetString());
        Assert.Equal("Copy", copyAction.GetProperty("intent").GetProperty("intentKind").GetString());
        Assert.Equal("intochat://call/design-sync", copyAction.GetProperty("intent").GetProperty("arg").GetString());

        await screen.On(new CallsCopyLink());
        Assert.Equal("Invite link copied", state.State.StatusBanner);
        var copiedJson = SerializeView(screen.Render());
        Assert.Contains("Invite link copied", copiedJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ScreenShareAddsDedicatedStageTileAndRevertsWhenDisabled()
    {
        var state = new InMemoryPersistentState<CallsScreenState> { State = new CallsScreenState() };
        var screen = new CallsScreen(state);

        await screen.On(new CallsScreenJoinRoom("design-sync"));
        Assert.DoesNotContain("tile:screen:you", SerializeView(screen.Render()), StringComparison.Ordinal);

        await screen.On(new CallsToggleScreenShare());
        Assert.Contains("tile:screen:you", SerializeView(screen.Render()), StringComparison.Ordinal);

        await screen.On(new CallsToggleScreenShare());
        Assert.DoesNotContain("tile:screen:you", SerializeView(screen.Render()), StringComparison.Ordinal);
    }

    private static JsonElement? FindNodeByKey(JsonElement element, string key)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String && k.GetString() == key)
            {
                return element;
            }

            foreach (var prop in element.EnumerateObject())
            {
                var found = FindNodeByKey(prop.Value, key);
                if (found.HasValue) { return found; }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var found = FindNodeByKey(item, key);
                if (found.HasValue) { return found; }
            }
        }

        return null;
    }
}
