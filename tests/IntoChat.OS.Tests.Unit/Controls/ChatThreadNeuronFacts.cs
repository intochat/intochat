using System.Text.Json;
using DigitalBrain.Testing;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;
using IntoChat.OS.Modules.UI.Controls;

namespace IntoChat.OS.Apps.Tests.Unit.Controls;

public sealed record ThreadParentState
{
    public bool Working { get; init; }
}

[Signal("test.work")]
public sealed record Work(bool On) : Signal;

/*
# Thread parent

A test parent that slots a chat thread and writes it (an empty import) whenever it starts or stops working, so the thread draws its
stop from the props routed with that write.
*/
[Neuron("test.thread-parent")]
public sealed class ThreadParent : Screen<ThreadParentState>
{
    protected override View Render(ThreadParentState state)
        => new("Parent", Child<ChatThreadNeuron, ChatThreadProps>("conversation", new ChatThreadProps(Working: state.Working, Status: state.Working ? "working" : "ready")));

    [On]
    public async Task Work(Work work)
    {
        ArgumentNullException.ThrowIfNull(work);
        await Show(State with { Working = work.On });
        await Send(new Command("conversation", "control.importMessages", JsonSerializer.SerializeToElement(new { messages = Array.Empty<object>() })));
    }
}

public sealed class ChatThreadNeuronFacts
{
    private static ThreadMessage User(string id, string text) => new(id, "user", text);

    private static ThreadMessage Failed(string id, string? failure = null) => new(id, "assistant", "", "failed") { Failure = failure };

    [Fact]
    public async Task ChatThreadNeuron_ImportsAppendsUpdatesRetriesSubmitsSelectsModelsAndDrawsStopAndRegenerate()
    {
        var props = new ChatThreadProps("Ask anything.", CanSend: false, Status: "failed",
            Error: new ChatThreadError("Ino could not answer.", ActionLabel: "Try again", Retry: true),
            Models: [new ModelChoice("gpt-5.4", "GPT-5.4", "cloud", "provider:openai", ["tools", "vision"])], ActiveModelId: "gpt-5.4");
        Assert.Equal(props, JsonSerializer.Deserialize<ChatThreadProps>(JsonSerializer.Serialize(props, JsonSerializerOptions.Web), JsonSerializerOptions.Web));

        var regenView = ChatThreadNeuron.Draw("t", [new ThreadMessage("m2", "assistant", "hi") { CanRegenerate = true }]);
        Assert.Equal(("regenerate:m2", "Regenerate"), (regenView.Messages[0].Retry!.Key, regenView.Messages[0].Retry!.Label));
        Assert.Equal(ChatThreadProps.SelectModelKey, regenView.SelectModel!.Key);
        Assert.True(regenView.PinModel!.OnSubmit.Args!.Value.GetProperty("default").GetBoolean());

        await using (var thread = new ControlHarness(typeof(ChatThreadNeuron), key: "conversation"))
        {
            ThreadMessage?[] batch = [User("m1", "hello"), null, new ThreadMessage("", "user", "no id"), User("m2", "again"), User("m1", "a repeat of m1")];
            await thread.Send(new ImportMessages(batch));
            var first = await thread.Drawn<ChatThreadView>();
            await thread.Send(new ImportMessages(batch));
            await thread.Send(new ImportMessages(null));
            Assert.Equal(["m1", "m2"], first.Messages.Select(m => m.Id));
            Assert.Equal(first, await thread.Drawn<ChatThreadView>());

            await thread.Send(new ImportMessages([User("m1", "one, edited")]));
            Assert.Equal("one, edited", (await thread.Drawn<ChatThreadView>()).Messages[0].Text);
            await thread.Send(new ImportMessages([User("m3", "three")], Replace: true));
            Assert.Equal(["m3"], (await thread.Drawn<ChatThreadView>()).Messages.Select(m => m.Id));
        }

        await using (var thread = new ControlHarness(typeof(ChatThreadNeuron)))
        {
            await thread.Send(new AppendMessage(User("m1", "hello")));
            await thread.Send(new AppendMessage(User("m1", "again")));
            await thread.Send(new UpdateMessage("m1", new ThreadMessagePatch(Text: "hello there")));
            await thread.Send(new UpdateMessage("nope", new ThreadMessagePatch(Text: "x")));
            Assert.Equal([new MessageAppended("m1"), new MessageUpdated("m1")], thread.Published());
        }

        await using (var thread = new ControlHarness(typeof(ChatThreadNeuron)))
        {
            await thread.Send(new ImportMessages([User("m1", "hi"), Failed("m2", ""), Failed("m3", null) with { Status = "interrupted" }]));
            var drawn = await thread.Drawn<ChatThreadView>();
            Assert.All(drawn.Messages.Skip(1), m => Assert.Equal(ChatThreadProps.NoAnswer, m.Error?.What));

            await thread.Send(new Retry("m2"));
            await thread.Send(new Retry());
            await Assert.ThrowsAsync<ArgumentException>(() => thread.Send(new Retry("missing")));
            await thread.Send(new SubmitText("hello"));
            await thread.Send(new SubmitText("   "));
            await thread.Send(new Stop());
            await thread.Send(new SelectModel("claude-sonnet-5"));
            await thread.Send(new SelectModel("   "));

            _ = await thread.Read();
            await thread.Click(ChatThreadProps.ComposerKey, "typed text");
            await thread.Click(ChatThreadProps.RetryKeyOf("m2"));
            await thread.Click(ChatThreadProps.SelectModelKey, "gpt-5.4");
            await thread.Click(ChatThreadProps.PinModelKey, "claude-sonnet-5");

            var pub = thread.Published();
            Assert.Contains(new RetryRequested("m2"), pub);
            Assert.Contains(pub, s => s is StopRequested);
            Assert.Contains(pub, s => s is ChatModelSelected { ModelId: "gpt-5.4", MakeDefault: false });
            Assert.Contains(pub, s => s is ChatModelSelected { ModelId: "claude-sonnet-5", MakeDefault: true });
        }

        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", ControlHarness.Brain));
        await using var os = DigitalBrain.Testing.TestOS.Local();
        os.Register<ThreadParent>().Register<ChatThreadNeuron>();
        var parent = new NeuronId(ControlHarness.Brain, "test.thread-parent", "p");
        var childScreen = os.Get<IScreen>(new NeuronId(ControlHarness.Brain, "control.chatThread", ScreenExtensions.ChildAddress(parent, "conversation")));
        async Task<ChatThreadView> ReadChild() => Assert.IsType<ChatThreadView>((await childScreen.Read())!.View.GetProperty("root").Deserialize<Node>(JsonSerializerOptions.Web));

        await os.Get<IScreen>(parent).Request(new Work(false)); await os.Idle();
        Assert.Null((await ReadChild()).Stop);
        await os.Get<IScreen>(parent).Request(new Work(true)); await os.Idle();
        Assert.Equal(ChatThreadProps.StopKey, (await ReadChild()).Stop?.Key);
    }
}
