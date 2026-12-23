using System.ComponentModel;
using IntoChat.Access;
using IntoChat.Contracts;

namespace IntoChat.Modules.Flutter;

[NeuronAlias("flutter.ui"), DefaultNeuronType("flutter.ui"), DefaultNeuronKey(DefaultKey)]
[Public]
[Description("Read the live Flutter widget tree from the running shell and hot reload it while coding.")]
public interface IFlutter
{
    const string DefaultKey = "flutter/ui";

    [Orleans.Concurrency.ReadOnly]
    Task<FlutterWidgetTree> WidgetTree(bool summaryOnly = true, CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly]
    Task<FlutterRuntimeErrors> RuntimeErrors(CancellationToken cancellationToken = default);

    Task<FlutterReloadResult> HotReload(CancellationToken cancellationToken = default);
}

public sealed record FlutterWidgetTree(string Json, DateTimeOffset CapturedAt);

public sealed record FlutterRuntimeErrors(IReadOnlyList<string> Errors, DateTimeOffset CapturedAt);

public sealed record FlutterReloadResult(bool Reloaded, string? Error);
