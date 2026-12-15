using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps.Session;

namespace IntoChat.OS.Modules.Workspace.Session;

/// <summary>
/// The read-only view of the brain's codebase session (<c>codebase.view</c>) for Ino tools, MCP and screen tools: selection,
/// projected IWork tasks, tree hits and the selected file excerpt. Every method is a read; writes go through
/// <see cref="ICodebaseSession"/> or the screen's commands.
/// </summary>
[Neuron("codebase.view"), StatelessNeuron]
internal sealed class CodebaseSessionViewNeuron : Neuron, ICodebaseSessionView
{
    private ICodebaseSession Session => Brain.Get<ICodebaseSession>(ICodebaseSession.Key(Id.Brain));

    public async Task<CodebaseSelection> Selection(CancellationToken cancellationToken = default)
        => (await Session.State(cancellationToken).ConfigureAwait(true)).Selection;

    public async Task<CodebaseTaskItem[]> Tasks(CancellationToken cancellationToken = default)
        => (await Session.State(cancellationToken).ConfigureAwait(true)).Tasks;

    public async Task<CodebaseSymbolHit[]> Tree(string? repository = null, CancellationToken cancellationToken = default)
    {
        var state = await Session.State(cancellationToken).ConfigureAwait(true);
        return [.. (state.TreeNodes ?? []).Select(static path => new CodebaseSymbolHit(CodebaseSessionProjection.ShortName(path), "file", path, 1))];
    }

    public Task<CodebaseFileLine[]> Excerpt(int? aroundLine = null, int radius = 20, CancellationToken cancellationToken = default)
        => Session.ReadLines(aroundLine, radius, cancellationToken);

    public async Task<string?> Repository(CancellationToken cancellationToken = default)
        => (await Session.State(cancellationToken).ConfigureAwait(true)).Repository;
}
