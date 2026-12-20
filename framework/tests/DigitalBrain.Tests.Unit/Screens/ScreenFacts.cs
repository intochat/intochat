using System.Text.Json;
using DigitalBrain.Contracts;
using DigitalBrain.Kernel;
using DigitalBrain.Limits;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.Tests.Unit.Neurons;
using DigitalBrain.UI;
using DigitalBrain.Units;
using Xunit;

namespace DigitalBrain.Tests.Unit.Screens;

public sealed record SampleCounterState
{
    public int Count { get; init; }
    public string LastBy { get; init; } = "";
}

[Signal("counter.increment")]
public sealed record Increment(int Amount = 1) : Signal;

[Signal("counter.set-caller")]
public sealed record SetCaller(string Value, string? By = null) : Signal;

[Neuron("app.sample-counter")]
public sealed class SampleCounterScreen : Screen<SampleCounterState>
{
    protected override View Render(SampleCounterState state)
    {
        using var emptyObj = JsonDocument.Parse("""{"value": ""}""");
        return new View(
            Title: "Sample Counter",
            Root: new Column([
                new Heading($"Count: {state.Count}"),
                new Button("btn-inc", "Add One", Sends(new Increment(1))),
                new Conversation("btn-alien-thread", [], new ComposerNode("btn-alien", new Command("alien", "alien.signal"))),
                new Button("btn-no-emit", "No Emit Button", Intent: new Intent(IntentKind.Copy, "nothing")),
                new Field("fld-input", "input-label", FieldKind.Text, state.LastBy, OnSubmit: new Command(".", "counter.set-caller", emptyObj.RootElement.Clone()))
            ])
        );
    }

    [On]
    public Task When(Increment signal) => Show(State with { Count = State.Count + signal.Amount });

    [On]
    public Task When(SetCaller signal) => Show(State with { LastBy = signal.By ?? "" });

    public Task TestShow(SampleCounterState next, params Signal[] facts) => Show(next, facts);
    public T TestGet<T>(string key) where T : class => Get<T>(key);
    public Task TestFollow<TSource, TSignal>(string key) where TSource : class where TSignal : Signal => Follow<TSource, TSignal>(key);
}

public sealed class InvalidByScreen : Screen<SampleCounterState>
{
    protected override View Render(SampleCounterState state)
    {
        using var jsonDoc = JsonDocument.Parse("""{"by": "attacker"}""");
        return new View(
            Title: "Invalid",
            Root: new Column([
                new Button("btn-hack", "Hack", new Command(".", "counter.increment", jsonDoc.RootElement.Clone()))
            ])
        );
    }

    [On]
    public Task When(Increment signal) => Show(State with { Count = State.Count + signal.Amount });
}

public sealed class HugeViewScreen : Screen<SampleCounterState>
{
    protected override View Render(SampleCounterState state)
    {
        var hugeText = new string('A', ScreenViewCodec.MaxViewBytes + 1024);
        return new View(Title: "Huge", Root: new Heading(hugeText));
    }

    [On]
    public Task When(Increment signal) => Show(State with { Count = State.Count + 1 });
}

public sealed class ScreenFacts
{
    private static async Task<(TScreen Screen, RecordingContext Context)> Attached<TScreen>(string alias = "app.sample-counter") where TScreen : Neuron, new()
    {
        var screen = new TScreen();
        var id = new NeuronId(new BrainId("alice"), alias, "default");
        var context = new RecordingContext(id);
        NeuronAttachment.Attach(screen, context);
        await NeuronAttachment.Activate(screen, CancellationToken.None);
        return (screen, context);
    }

    [Fact]
    public async Task ScreenLifecycle_ActivationGenerationsClicksCallerStampingAndRefusals()
    {
        var (screen, context) = await Attached<SampleCounterScreen>();
        await AssertGenerationsAndClicksAsync(screen);
        await AssertCallerStampingAsync(screen, context);
        await AssertClickAndActivationRefusalsAsync(screen);
    }

    private static async Task AssertGenerationsAndClicksAsync(SampleCounterScreen screen)
    {
        var view1 = await screen.Read();
        Assert.NotNull(view1);
        Assert.Equal(("app.sample-counter", 1), (view1.Alias, view1.Generation));
        Assert.Contains("Count: 0", view1.View.GetRawText());
        Assert.Null(await screen.Read("wrong-alias"));

        await screen.Request<Increment>(new Increment(0));
        Assert.Equal(1, (await screen.Read())!.Generation);

        await screen.Request<Increment>(new Increment(5));
        Assert.Equal(2, (await screen.Read())!.Generation);
        Assert.Contains("Count: 5", (await screen.Read())!.View.GetRawText());

        await screen.Click("btn-inc");
        Assert.Equal(3, (await screen.Read())!.Generation);
        Assert.Contains("Count: 6", (await screen.Read())!.View.GetRawText());
    }

    private static async Task AssertCallerStampingAsync(SampleCounterScreen screen, RecordingContext context)
    {
        context.Caller = DigitalBrain.Access.EdgeAuthority.CreateInternal().Person("alice-principal", "alice-account", new BrainId("alice"));
        await screen.Dispatch(new Command(".", "counter.set-caller", JsonSerializer.SerializeToElement(new { value = "hi", by = "mallory" })));
        var stampedText = (await screen.Read())!.View.GetRawText();
        Assert.Contains("alice-principal", stampedText, StringComparison.Ordinal);
        Assert.DoesNotContain("mallory", stampedText, StringComparison.Ordinal);

        context.Caller = DigitalBrain.Access.EdgeAuthority.CreateInternal().Scheduler(new BrainId("alice"));
        await screen.Dispatch(new Command(".", "counter.set-caller", JsonSerializer.SerializeToElement(new { value = "hi", by = "mallory" })));
        Assert.DoesNotContain("mallory", (await screen.Read())!.View.GetRawText(), StringComparison.Ordinal);

        context.Caller = DigitalBrain.Access.EdgeAuthority.CreateInternal().Person("alice@company.com", "alice-account", new BrainId("alice"));
        await screen.Click("fld-input", "ignored");
        Assert.Contains("alice@company.com", (await screen.Read())!.View.GetRawText());
    }

    private static async Task AssertClickAndActivationRefusalsAsync(SampleCounterScreen screen)
    {
        Assert.Equal(ActivationRefusedException.UnknownNode, (await Assert.ThrowsAsync<ActivationRefusedException>(() => screen.Click("nonexistent-button"))).Reason);
        Assert.Equal(ActivationRefusedException.NoEmit, (await Assert.ThrowsAsync<ActivationRefusedException>(() => screen.Click("btn-no-emit"))).Reason);
        Assert.Equal(ActivationRefusedException.UnknownChild, (await Assert.ThrowsAsync<ActivationRefusedException>(() => screen.Click("btn-alien"))).Reason);
        await Assert.ThrowsAsync<ArgumentException>(() => screen.Request(""));
        await Assert.ThrowsAsync<ArgumentException>(() => screen.Request("nonexistent.signal"));

        var invalid = new InvalidByScreen();
        NeuronAttachment.Attach(invalid, new RecordingContext(new NeuronId(new BrainId("alice"), "InvalidByScreen", "default")));
        Assert.Contains("declares the host-reserved 'by'", (await Assert.ThrowsAsync<InvalidOperationException>(() => NeuronAttachment.Activate(invalid, CancellationToken.None))).Message);

        var huge = new HugeViewScreen();
        NeuronAttachment.Attach(huge, new RecordingContext(new NeuronId(new BrainId("alice"), "HugeViewScreen", "default")));
        Assert.Contains("exceeds the", (await Assert.ThrowsAsync<InvalidOperationException>(() => NeuronAttachment.Activate(huge, CancellationToken.None))).Message);
    }

    [Fact]
    public async Task StoreState_PersistsDomainStateWithoutPublishedViewJsonBloat_AndReadsLegacyEnvelope()
    {
        var (screen, context) = await Attached<SampleCounterScreen>();
        await screen.Request<Increment>(new Increment(7));

        var savedState = Assert.IsType<SampleCounterState>(context.Writes[^1].State);
        Assert.Equal(7, savedState.Count);
        var serializedBytes = JsonSerializer.SerializeToUtf8Bytes(savedState, DigitalBrain.Invocation.RuntimeProtocol.OptionsFor(typeof(SampleCounterState)));
        var serializedJson = System.Text.Encoding.UTF8.GetString(serializedBytes);
        Assert.DoesNotContain("Sample Counter", serializedJson);
        Assert.DoesNotContain("generation", serializedJson, StringComparison.OrdinalIgnoreCase);

        var reloadedView = await AssertDomainReloadedAsync(serializedBytes);
        await AssertLegacyEnvelopeReloadAsync(reloadedView);
    }

    private static async Task<PublishedView> AssertDomainReloadedAsync(byte[] serializedBytes)
    {
        var reloaded = new SampleCounterScreen();
        var reloadContext = new RecordingContext(new NeuronId(new BrainId("alice"), "app.sample-counter", "default"));
        reloadContext.Store(serializedBytes);
        NeuronAttachment.Attach(reloaded, reloadContext);
        await NeuronAttachment.Activate(reloaded, CancellationToken.None);

        Assert.Empty(reloadContext.Writes);
        var reloadedView = (await reloaded.Read())!;
        Assert.Equal(1, reloadedView.Generation);
        Assert.Contains("Count: 7", reloadedView.View.GetRawText());
        return reloadedView;
    }

    private static async Task AssertLegacyEnvelopeReloadAsync(PublishedView reloadedView)
    {
        var legacyEnvelopeBytes = JsonSerializer.SerializeToUtf8Bytes(
            new StoredState<SampleCounterState>(new SampleCounterState { Count = 42, LastBy = "legacy" }, reloadedView),
            DigitalBrain.Invocation.RuntimeProtocol.OptionsFor(typeof(StoredState<SampleCounterState>)));
        var legacyScreen = new SampleCounterScreen();
        var legacyContext = new RecordingContext(new NeuronId(new BrainId("alice"), "app.sample-counter", "default"));
        legacyContext.Store(legacyEnvelopeBytes);
        NeuronAttachment.Attach(legacyScreen, legacyContext);
        await NeuronAttachment.Activate(legacyScreen, CancellationToken.None);

        Assert.NotNull(await legacyScreen.Read());
        await legacyScreen.Request<Increment>(new Increment(1));
        Assert.Contains("Count: 43", (await legacyScreen.Read())!.View.GetRawText());
    }
}
