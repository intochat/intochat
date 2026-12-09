using System.ComponentModel;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Flutter;

/// <summary>
/// The live Flutter UI of the running shell: its widget tree, its runtime errors and hot reload.
/// Every result is read from the VM service the app exposes; an unconfigured or stopped app throws
/// an actionable error instead of returning a fake tree.
/// </summary>
[NeuronAlias("flutter.ui"), DefaultNeuronType("flutter.ui"), DefaultNeuronKey(DefaultKey)]
[Public]
[Description("Read the live Flutter widget tree from the running shell and hot reload it while coding.")]
public interface IFlutter
{
    const string DefaultKey = "flutter/ui";

    [ReadOnlyCall]
    Task<FlutterWidgetTree> WidgetTree(bool summaryOnly = true, CancellationToken cancellationToken = default);

    [ReadOnlyCall]
    Task<FlutterRuntimeErrors> RuntimeErrors(CancellationToken cancellationToken = default);

    Task<FlutterReloadResult> HotReload(CancellationToken cancellationToken = default);
}

public sealed record FlutterWidgetTree(string Json, DateTimeOffset CapturedAt);

public sealed record FlutterRuntimeErrors(IReadOnlyList<string> Errors, DateTimeOffset CapturedAt);

public sealed record FlutterReloadResult(bool Reloaded, string? Error);
