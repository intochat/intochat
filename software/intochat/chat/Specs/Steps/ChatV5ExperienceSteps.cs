using System.Diagnostics.Metrics;
using System.Text.Json;
using System.Text.Json.Nodes;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Software.Chat.Internal;
using IntoChat.Telemetry;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Chat.Specs.Steps;

[Binding]
public sealed class ChatV5ExperienceSteps(ChatWorld world) : IDisposable
{
    private ChatScreen? _screen;
    private IScreen? _workspaceScreen;
    private Exception? _refusal;
    private string _viewJson = string.Empty;
    private MeterListener? _listener;
    private long _messagesSent;
    private long _cardsRendered;

    [Given("a fresh chat workspace for the owner")]
    public Task GivenAFreshChatWorkspaceForTheOwner() => world.BootAsync();

    [Given("a live ChatScreen is opened for the owner")]
    public async Task GivenALiveChatScreenIsOpened()
    {
        _screen = new ChatScreen(new InMemoryNeuronState<ChatScreenState>());
        await _screen.OnActivateAsync(CancellationToken.None);
        var pub = await _screen.Open();
        Assert.NotNull(pub);
        _viewJson = pub!.View.GetRawText();
    }

    [Then("the ChatScreen sidebar contains {string} and {string} without studio clutter")]
    public void ThenTheChatScreenSidebarContainsCleanFooter(string cmdKey, string ownerKey)
    {
        Assert.Contains(cmdKey, _viewJson, StringComparison.Ordinal);
        Assert.Contains(ownerKey, _viewJson, StringComparison.Ordinal);
        Assert.DoesNotContain("GridCraft Studio", _viewJson, StringComparison.Ordinal);
        Assert.DoesNotContain("FigCraft Studio", _viewJson, StringComparison.Ordinal);
        Assert.False(ViewValidation.TryFindEmojiTofu(_viewJson, out _));
    }

    [When("the owner opens the Provider Router popover in ChatScreen")]
    public async Task WhenTheOwnerOpensTheProviderRouterPopover()
    {
        Assert.NotNull(_screen);
        await _screen!.Dispatch(new Command(".", "chat.screen.toggle-router"));
        var pub = await _screen.Read();
        Assert.NotNull(pub);
        _viewJson = pub!.View.GetRawText();
    }

    [Then("the ChatScreen popover shows {string} and the ProviderModelPicker")]
    public void ThenTheChatScreenPopoverShowsAutoAndOrderedProviders(string autoLabel)
    {
        Assert.Contains(autoLabel, _viewJson, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"providerModelPicker\"", _viewJson, StringComparison.Ordinal);
        Assert.Contains("picker:models", _viewJson, StringComparison.Ordinal);
    }

    [Given("the owner opens the chat screen of that workspace")]
    public async Task GivenTheOwnerOpensTheChatScreenOfThatWorkspace()
    {
        _workspaceScreen = world.Screen;
        Assert.NotNull(await _workspaceScreen.Open());
    }

    [Given("the owner opens the model picker in that chat screen")]
    public async Task GivenTheOwnerOpensTheModelPickerInThatChatScreen()
    {
        await _workspaceScreen!.Dispatch(new Command(".", "chat.screen.toggle-router"));
        Assert.True((await ReadComposerAsync()).GetProperty("popoverOpen").GetBoolean());
    }

    [When("the owner presses Manage AI Providers in the model picker")]
    public async Task WhenTheOwnerPressesManageAiProviders()
    {
        var picker = (await ReadComposerAsync()).GetProperty("popoverContent");
        Assert.Equal("picker:models", picker.GetProperty("key").GetString());
        var manage = picker.GetProperty("onManageProviders");
        var command = new Command(
            manage.GetProperty("target").GetString()!,
            manage.GetProperty("signal").GetString()!,
            manage.TryGetProperty("args", out var args) && args.ValueKind == JsonValueKind.Object ? args.Clone() : null);
        _refusal = await Record.ExceptionAsync(() => _workspaceScreen!.Dispatch(command));
    }

    [Then("the chat screen accepts the action and closes the model picker")]
    public async Task ThenTheChatScreenAcceptsTheActionAndClosesTheModelPicker()
    {
        Assert.Null(_refusal);
        var composer = await ReadComposerAsync();
        Assert.False(composer.TryGetProperty("popoverOpen", out var open) && open.GetBoolean());
    }

    [Then("the owner's shell is asked once to open {string}")]
    public void ThenTheOwnersShellIsAskedOnceToOpen(string target)
    {
        var published = Assert.Single(world.SignalSink.Published, static p => p.Signal is WindowOpenRequested);
        Assert.Equal(new WindowOpenRequested(target), published.Signal);
        Assert.Equal(world.OwnerBrain, published.Source.Brain);
        Assert.True(published.Ephemeral);
    }

    [When("the desktop hands the dictated words {string} to the chat screen")]
    public Task WhenTheDesktopHandsTheDictatedWordsToTheChatScreen(string words) =>
        _workspaceScreen!.Dispatch(new Command(".", "chat.screen.append-draft", ValueArgs(words)));

    [Then("the chat composer holds {string} at draft revision {int}")]
    public async Task ThenTheChatComposerHoldsAtDraftRevision(string lines, int revision)
    {
        var composer = await ReadComposerAsync();
        Assert.Equal(Lines(lines), composer.GetProperty("value").GetString());
        Assert.Equal(revision, composer.GetProperty("draftRevision").GetInt32());
    }

    [Then("the chat has no message and no assistant turn")]
    public async Task ThenTheChatHasNoMessageAndNoAssistantTurn()
    {
        var page = await world.Conversation(ActiveChatScreenThread).ReadPageAsync();
        Assert.Empty(page.Messages);
        Assert.Empty(world.Dispatcher.Dispatched);
        var view = await _workspaceScreen!.Read();
        Assert.DoesNotContain("msg:pending:", view!.View.GetRawText(), StringComparison.Ordinal);
    }

    [When("the owner sends the text in the chat composer")]
    public async Task WhenTheOwnerSendsTheTextInTheChatComposer()
    {
        var composer = await ReadComposerAsync();
        var submit = composer.GetProperty("onSubmit");
        var args = ValueArgs(composer.GetProperty("value").GetString()!);
        await _workspaceScreen!.Dispatch(new Command(submit.GetProperty("target").GetString()!, submit.GetProperty("signal").GetString()!, args));
    }

    [Then("the chat has the one message {string}")]
    public async Task ThenTheChatHasTheOneMessage(string lines)
    {
        var page = await world.Conversation(ActiveChatScreenThread).ReadPageAsync();
        Assert.Equal(Lines(lines), Assert.Single(page.Messages, static m => m.Role == "user").Text);
        Assert.Single(world.Dispatcher.Dispatched);
    }

    [Then("the chat composer is empty")]
    public async Task ThenTheChatComposerIsEmpty()
    {
        var composer = await ReadComposerAsync();
        Assert.False(composer.TryGetProperty("value", out var value) && value.ValueKind != JsonValueKind.Null);
    }

    private static string ActiveChatScreenThread => new ChatScreenState().ActiveThreadId;

    private static JsonElement ValueArgs(string value)
    {
        using var doc = JsonDocument.Parse(new JsonObject { ["value"] = value }.ToJsonString());
        return doc.RootElement.Clone();
    }

    private static string Lines(string text) => text.Replace(" / ", "\n", StringComparison.Ordinal);

    private async Task<JsonElement> ReadComposerAsync()
    {
        var view = await _workspaceScreen!.Read();
        Assert.NotNull(view);
        return ViewValidation.Find(view!.View, "composer:chat") ?? throw new InvalidOperationException("The chat view has no composer.");
    }

    [When("an assistant reply streams TaskProgressUpdated and completes with a GridCraft hyperlink and ChartCard")]
    public async Task WhenAnAssistantReplyStreamsProgressAndCards()
    {
        _messagesSent = 0;
        _cardsRendered = 0;
        _listener = new MeterListener
        {
            InstrumentPublished = static (instrument, meterListener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName)
                {
                    meterListener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "intochat.chat.messages.sent")
            {
                Interlocked.Add(ref _messagesSent, measurement);
            }
            else if (instrument.Name == "intochat.chat.cards.rendered")
            {
                Interlocked.Add(ref _cardsRendered, measurement);
            }
        });
        _listener.Start();

        var thread = await world.History.CreateAssistantThreadAsync("Book1.xlsx Q4 Forecast", "ino");
        world.ActiveThread = thread;
        var conv = world.Conversation(thread.Id);

        _ = await conv.PostUserMessageAsync(new PostMessageCommand("Open Book1.xlsx in GridCraft and compute SUM(B2:B12)"));
        var replyId = await conv.BeginReplyAsync("ino");
        await conv.StreamEventAsync(new AgentTurnStreamEvent(
            replyId,
            AgentTurnEventKind.TaskProgressUpdated,
            Progress: new AgentTaskProgressDto(
                "Live Task Progress · Step 2 of 2",
                [
                    new AgentTaskProgressStepDto("Verified Book1.xlsx", "done"),
                    new AgentTaskProgressStepDto("Computed SUM(B2:B12) = 4820", "done"),
                ])));
        await conv.StreamDeltaAsync(replyId, "Computed SUM(B2:B12) = 4820 and saved back to Book1.xlsx.");
        await conv.CompleteReplyAsync(
            replyId,
            cards:
            [
                new UiCardPayload("hyperlink", "@Book1.xlsx", "{\"brandAsset\":\"assets/brands/artcraft/gridcraft.png\",\"path\":\"Book1.xlsx\"}"),
                new UiCardPayload("chart", "Q4 Revenue vs Target", "{\"Oct\":\"1420\",\"Nov\":\"1680\",\"Dec\":\"1720\"}"),
            ],
            modelId: "openrouter/auto");
    }

    [Then("the conversation page contains the TaskProgressCard, {string} hyperlink with {string}, and the ChartCard")]
    public async Task ThenTheConversationPageContainsProgressHyperlinkAndChart(string linkLabel, string brandAssetFragment)
    {
        Assert.NotNull(world.ActiveThread);
        var page = await world.Conversation(world.ActiveThread!.Id).ReadPageAsync();
        var assistant = Assert.Single(page.Messages, static m => m.Role == "assistant");
        Assert.NotNull(assistant.Progress);
        Assert.Equal(2, assistant.Progress!.Steps.Length);
        Assert.NotNull(assistant.Hyperlinks);
        Assert.Contains(assistant.Hyperlinks!, h => h.Label == linkLabel && (h.BrandAsset?.Contains(brandAssetFragment, StringComparison.OrdinalIgnoreCase) ?? false));
        Assert.NotNull(assistant.Cards);
        Assert.Contains(assistant.Cards!, c => c.Kind == "chart" && c.Title == "Q4 Revenue vs Target");
    }

    [Then("Chat telemetry counters {string} and {string} are recorded")]
    public void ThenChatTelemetryCountersAreRecorded(string sentCounter, string cardsCounter)
    {
        Assert.Equal("intochat.chat.messages.sent", sentCounter);
        Assert.Equal("intochat.chat.cards.rendered", cardsCounter);
        Assert.True(Volatile.Read(ref _messagesSent) >= 1, $"Expected {sentCounter} >= 1");
        Assert.True(Volatile.Read(ref _cardsRendered) >= 1, $"Expected {cardsCounter} >= 1");
    }

    public void Dispose()
    {
        _listener?.Dispose();
        _listener = null;
    }
}
