using DigitalBrain;
using IntoChat;

var nodeCounts = new Dictionary<string, int>(StringComparer.Ordinal);

await foreach (var ev in Brain.On<DiagramNodeAdded>(ct: ct))
{
    var added = ev.Signal;
    var count = nodeCounts.GetValueOrDefault(added.CanvasId) + 1;
    nodeCounts[added.CanvasId] = count;
    await Brain.SendAsync(new DiagramCanvasRendered(added.CanvasId, count), ct);
}

public sealed record DiagramNodeAdded(string CanvasId, string NodeId, string Label) : Signal;

public sealed record DiagramCanvasRendered(string CanvasId, int NodeCount) : Signal;
