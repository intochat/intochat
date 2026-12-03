using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;
using DigitalBrain.Units;
using IntoChat.OS.Modules.UI.Controls;

namespace IntoChat.OS.Tests.Unit.Modules.UI;

public sealed class DiffNeuronFacts : IAsyncDisposable
{
    private static readonly BrainId Brain = new("diff-author-test");
    private readonly TestOS _os = TestOS.Local();

    public DiffNeuronFacts()
    {
        _os.Register<DiffNeuron>();
        _os.Register<DiffAuthorHarnessScreen>();
    }

    public ValueTask DisposeAsync() => _os.DisposeAsync();

    [Fact]
    public async Task AddInlineComment_stamps_authenticated_caller_even_when_command_author_is_empty_or_spoofed()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(
            IntoChat.OS.Tests.TestEdge.Authority.Person("alice", "alice", Brain));

        var parentId = new NeuronId(Brain, "test.diff-author-harness", "main");
        var parent = _os.Get<IScreen>(parentId);
        Assert.NotNull(await parent.Read());

        await parent.Dispatch(new Command(
            "diff",
            "control.addInlineComment",
            JsonSerializer.SerializeToElement(
                new AddInlineComment("Auth/TokenService.cs", 12, "", "Empty author falls back to caller."),
                JsonSerializerOptions.Web)));

        await parent.Dispatch(new Command(
            "diff",
            "control.addInlineComment",
            JsonSerializer.SerializeToElement(
                new AddInlineComment("Auth/TokenService.cs", 14, "reviewer", "Spoofed author is overridden."),
                JsonSerializerOptions.Web)));

        var childId = new NeuronId(Brain, "control.codeDiff", ScreenExtensions.ChildAddress(parentId, "diff"));
        var view = await _os.Get<IScreen>(childId).Read();
        var diffView = view!.View.GetProperty("root").Deserialize<Node>(JsonSerializerOptions.Web) as CodeDiffView;
        Assert.NotNull(diffView);
        Assert.Equal(2, diffView.Comments.Count);
        Assert.All(diffView.Comments, comment => Assert.Equal("alice", comment.Author));

        var signals = _os.Journal(Brain).Signals(childId).Select(s => s.Signal).OfType<DiffCommentAdded>().ToArray();
        Assert.Equal(2, signals.Length);
        Assert.All(signals, signal => Assert.Equal("alice", signal.Author));
    }

    [Neuron("test.diff-author-harness")]
    private sealed class DiffAuthorHarnessScreen : Screen<DiffAuthorHarnessState>
    {
        protected override View Render(DiffAuthorHarnessState state) => new("Diff", new Column([
            Child<IDiffControl, CodeDiffProps>("diff", new CodeDiffProps("PR Review")),
        ]));
    }

    private sealed record DiffAuthorHarnessState;
}
