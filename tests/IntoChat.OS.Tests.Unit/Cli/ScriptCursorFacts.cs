using DigitalBrain;
using DigitalBrain.Kernel;
using DigitalBrain.Testing;
using IntoChat.OS.Cli;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Cli;

// The subscriber keys are persisted (the journal keeps each follow's cursor under its subscriber): the brain-wide key is the one
// scripts have always had, and a follow of one publisher gets its own. A script name has no '@', so no two scripts share a key.
public sealed class ScriptCursorFacts
{
    private static readonly NeuronId Button = NeuronId.Parse("owner/control.button/send");

    [Fact]
    public void A_brain_wide_follow_keeps_the_scripts_key_and_a_publisher_follow_gets_its_own()
    {
        Assert.Equal("owner/script/poems", IScriptCursor.Subscriber("owner", "poems", null).ToString());
        Assert.Equal("owner/script/poems@owner/control.button/send", IScriptCursor.Subscriber("owner", "poems", Button).ToString());
        Assert.Equal("poems", IScriptCursor.ScriptOf(IScriptCursor.Subscriber("owner", "poems", Button)));
        Assert.Equal("poems", IScriptCursor.ScriptOf(IScriptCursor.Subscriber("owner", "poems", null)));
    }

    [Fact]
    public void A_script_named_with_an_at_sign_has_no_subscriber_so_it_cannot_take_another_scripts_filtered_cursor()
    {
        Assert.Throws<ArgumentException>(() => IScriptCursor.Subscriber("owner", "poems@owner/control.button/send", null));
        Assert.Throws<ArgumentException>(() => IScriptCursor.Subscriber("owner", "a@b", Button));
        Assert.Throws<ArgumentException>(() => IScriptCursor.Name(" "));
    }

    [Fact]
    public void The_script_client_refuses_a_name_with_an_at_sign_before_connecting()
        => Assert.Throws<ArgumentException>(() => new Brain("poems@owner/control.button/send", new Uri("http://127.0.0.1:9"), "owner"));

    [Fact]
    public void A_publisher_parses_once_blank_is_brain_wide_and_a_malformed_one_is_refused()
    {
        Assert.Null(IScriptCursor.Publisher(null));
        Assert.Null(IScriptCursor.Publisher(" "));
        Assert.Equal(Button, IScriptCursor.Publisher("owner/control.button/send"));
        Assert.Throws<ArgumentException>(() => IScriptCursor.Publisher("not-a-neuron"));
    }

    [Fact]
    public async Task The_cursor_neuron_holds_each_follow_on_its_own_subscriber_and_refuses_a_name_with_an_at_sign()
    {
        var brain = new BrainId("local");
        var held = new RecordingHeldSynapses();
        await using var sp = new ServiceCollection().AddSingleton<IHeldSynapses>(held).BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = sp).Register<ScriptCursorNeuron>();
        using var _ = os.Edge.Enter(os.Edge.Person("local", "local", brain));
        var button = new NeuronId(brain, "control.button", "send");

        await os.Get<IScriptCursor>(new NeuronId(brain, "script.cursor", "poems")).Open(["control.clicked"]);
        await os.Get<IScriptCursor>(new NeuronId(brain, "script.cursor", "poems")).Open(["control.clicked"], button.ToString());
        Assert.Equal(["local/script/poems", $"local/script/poems@{button}"], held.Held.Select(h => h.ToString()).ToArray());

        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            os.Get<IScriptCursor>(new NeuronId(brain, "script.cursor", $"poems@{button}")).Open(["control.clicked"]));
        Assert.Equal(2, held.Held.Count);
    }

    private sealed class RecordingHeldSynapses : IHeldSynapses
    {
        public List<NeuronId> Held { get; } = [];

        public Task Hold(NeuronId subscriber, IReadOnlyCollection<string> aliases, long from, NeuronId? source, CancellationToken ct = default)
        {
            Held.Add(subscriber);
            return Task.CompletedTask;
        }

        public Task<HeldPage> Read(NeuronId subscriber, long after, int limit, NeuronId? source, CancellationToken ct = default)
            => Task.FromResult(new HeldPage(0, 0, 0, 0, false, []));

        public Task Advance(NeuronId subscriber, long position, NeuronId? source, CancellationToken ct = default) => Task.CompletedTask;

        public Task Arrival(NeuronId subscriber, long after, TimeSpan wait, CancellationToken ct = default) => Task.CompletedTask;
    }
}
