using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;
using DigitalBrain.Units;

namespace IntoChat.OS.Modules.UI.Controls;

[Neuron("control.canvas")]
[Publishes(typeof(CanvasElementAdded))]
[Publishes(typeof(CanvasEdgeConnected))]
[Publishes(typeof(CanvasElementUpdated))]
[Publishes(typeof(CanvasSceneImported))]
[Publishes(typeof(CanvasCleared))]
[Publishes(typeof(SelectionChanged))]
public sealed partial class CanvasNeuron : ControlNeuron<CanvasState, CanvasProps>, IMarkdrawCanvas
{
    [On]
    public Task AddNode(AddNode command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Label);
        if (command.Width <= 0 || command.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(command), "Node width and height must be positive.");
        }

        var id = command.Id.Trim();
        var element = new CanvasElement(id, CanvasSceneMutator.ParseShape(command.Shape), command.Label.Trim(), command.X, command.Y, command.Width, command.Height, command.Color);
        var nextElements = State.Elements.Where(existing => existing.Id != id).Append(element).TakeLast(CanvasState.MaxElements).ToArray();
        var nextRev = State.Revision + 1;
        return Show(State with { Revision = nextRev, Elements = nextElements, LastError = null }, new CanvasElementAdded(id, nextRev));
    }

    [On]
    public Task ConnectEdge(ConnectEdge command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.FromNodeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.ToNodeId);

        var fromId = command.FromNodeId.Trim();
        var toId = command.ToNodeId.Trim();
        if (!State.Elements.Any(e => e.Id == fromId) || !State.Elements.Any(e => e.Id == toId))
        {
            throw new ActivationRefusedException(CanvasRefusals.UnknownNode);
        }

        var id = command.Id.Trim();
        var edge = new CanvasEdge(id, fromId, toId, string.IsNullOrWhiteSpace(command.Label) ? null : command.Label.Trim(), command.Directed);
        var nextEdges = State.Edges.Where(existing => existing.Id != id).Append(edge).ToArray();
        var nextRev = State.Revision + 1;
        return Show(State with { Revision = nextRev, Edges = nextEdges, LastError = null }, new CanvasEdgeConnected(id, fromId, toId, nextRev));
    }

    [On]
    public Task UpdateElement(UpdateElement command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id);
        if (command.ExpectedRevision is { } expected && expected != State.Revision)
        {
            throw new ActivationRefusedException(CanvasRefusals.RevisionConflict);
        }

        var id = command.Id.Trim();
        var index = FindElementIndex(id);
        var current = State.Elements[index];
        var nextElements = State.Elements.ToArray();
        nextElements[index] = current with
        {
            X = command.X ?? current.X,
            Y = command.Y ?? current.Y,
            Label = command.Label is null ? current.Label : command.Label.Trim(),
        };
        var nextRev = State.Revision + 1;
        return Show(State with { Revision = nextRev, Elements = nextElements, LastError = null }, new CanvasElementUpdated(id, nextRev));
    }

    [On]
    public Task Clear(Clear command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var nextRev = State.Revision + 1;
        return Show(State with { Revision = nextRev, Elements = [], Edges = [], SelectedElementId = null, LastError = null }, new CanvasCleared(nextRev));
    }

    [On]
    public Task Select(DigitalBrain.UI.Commands.Select command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id);
        if (Props?.SelectedElementId is not null) { return Publish(new SelectionChanged(command.Id)); }
        return command.Id == State.SelectedElementId ? Task.CompletedTask : Show(State with { SelectedElementId = command.Id }, new SelectionChanged(command.Id));
    }

    [On]
    public Task ImportMermaid(ImportMermaid command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.MermaidSource);
        var (elements, edges) = ParseAndLayoutMermaid(command.MermaidSource);
        if (elements.Count == 0) { throw new ActivationRefusedException(CanvasRefusals.InvalidMermaid); }

        var nextRev = State.Revision + 1;
        return Show(
            State with { Revision = nextRev, Elements = elements.Take(CanvasState.MaxElements).ToArray(), Edges = edges, SelectedElementId = null, LastError = null },
            new CanvasSceneImported(elements.Count, edges.Count, nextRev));
    }

    [On]
    public Task Sync(SyncCanvas command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (string.IsNullOrWhiteSpace(command.Markdraw)) { return Task.CompletedTask; }

        var (elements, edges) = ParseMarkdrawDsl(command.Markdraw);
        if ((elements.Count == 0 && edges.Count == 0 && State.Elements.Count > 0)
            || (elements.SequenceEqual(State.Elements) && edges.SequenceEqual(State.Edges)))
        {
            return Task.CompletedTask;
        }

        var nextRev = State.Revision + 1;
        return Show(
            State with { Revision = nextRev, Elements = elements.Take(CanvasState.MaxElements).ToArray(), Edges = edges, LastError = null },
            new CanvasSceneImported(elements.Count, edges.Count, nextRev));
    }

    public static (IReadOnlyList<CanvasElement> Elements, IReadOnlyList<CanvasEdge> Edges) ParseMarkdrawDsl(string markdraw)
        => CanvasSceneMutator.ParseMarkdrawDsl(markdraw);

    public static (IReadOnlyList<CanvasElement> Elements, IReadOnlyList<CanvasEdge> Edges) ParseAndLayoutMermaid(string source)
        => CanvasMermaidLayout.ParseAndLayoutMermaid(source);

    protected override View Render(CanvasState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new CanvasView(Key, state.Revision, state.Elements, state.Edges, state.SelectedElementId, state.LastError));
    }

    private int FindElementIndex(string id)
    {
        for (var i = 0; i < State.Elements.Count; i++)
        {
            if (State.Elements[i].Id == id) { return i; }
        }
        throw new ActivationRefusedException(CanvasRefusals.UnknownNode);
    }
}
