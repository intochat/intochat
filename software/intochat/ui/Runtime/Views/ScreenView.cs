using System.Text;
using IntoChat.Access;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Sdk.Sandbox.Install;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Software.UI.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Orleans;
using Orleans.Runtime;
using Orleans.Utilities;
using AppRef = IntoChat.Sdk.Sandbox.Primitives.AppRef;

namespace IntoChat.Software.UI.Runtime.Views;

internal interface IViewGrain : IView, IScreen, IGrainWithStringKey;

[GrainType(UIVocabulary.ViewType)]
internal sealed class ScreenView(
    [PersistentState("ui-view", "brain-state")] IPersistentState<ViewState> state)
    : UiNeuron<ViewState>(state), IViewGrain
{
    private ObserverManager<IScreenViewObserver>? _viewObservers;

    private ObserverManager<IScreenViewObserver> ViewObservers
        => _viewObservers ??= new ObserverManager<IScreenViewObserver>(TimeSpan.FromMinutes(10), NullLogger.Instance);

    public async Task Publish(long generation, View view)
    {
        RequireWriter();
        var json = ViewValidation.Serialize(view);
        if (generation < Snapshot.Source || json == Snapshot.Json) { return; }
        var next = checked(Snapshot.Generation + 1);
        await Save(new() { Json = json, Generation = next, Source = generation, Changes = Snapshot.Changes + 1 }, new ViewChanged(FullKey, next));
        if (_viewObservers is not null)
        {
            await _viewObservers.Notify(o => o.OnViewChanged(new PublishedView(FullKey, next, ViewValidation.Parse(json))));
        }
    }

    public Task SubscribeView(IScreenViewObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ViewObservers.Subscribe(observer, observer);
        return Task.CompletedTask;
    }

    public Task UnsubscribeView(IScreenViewObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        _viewObservers?.Unsubscribe(observer);
        return Task.CompletedTask;
    }

    public Task SubscribeChildView(string path, IScreenViewObserver observer)
        => Get<IScreen>(ResolveChildId(path)).SubscribeView(observer);

    public Task UnsubscribeChildView(string path, IScreenViewObserver observer)
        => Get<IScreen>(ResolveChildId(path)).UnsubscribeView(observer);

    [Orleans.Concurrency.ReadOnly]
    public Task<PublishedView?> Read() => Task.FromResult(Snapshot.Json is { } json
        ? new PublishedView(FullKey, Snapshot.Generation, ViewValidation.Parse(json))
        : null);

    public Task<PublishedView?> Open() => Read();
    public Task<PublishedView?> Read(string? alias) => Read();
    public Task<PublishedView?> ReadChild(string path)
    {
        var childId = ResolveChildId(path);
        return childId.Type == UIVocabulary.ViewType
            ? Get<IView>(childId).Read()
            : Get<IScreen>(childId).Read();
    }

    public async Task Dispatch(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        this.RequireSameBrain();
        if (!ViewValidation.ToSelf(command))
        {
            var childId = ResolveChildId(command.Target);
            await Get<IScreen>(childId).Dispatch(new Command(".", command.Signal, command.Args));
            return;
        }
        if (Snapshot.Json is not { } json || !ViewValidation.SendsToSelf(ViewValidation.Parse(json), command.Signal))
        {
            throw new ActivationRefusedException(ActivationRefusedException.NoEmit, $"The view of {FullKey} sends no '{command.Signal}'.");
        }
        await Emit(command.Signal, command.Args, this.Caller?.For?.Principal);
    }

    private NeuronId ResolveChildId(string path)
    {
        if (!ViewValidation.TryNormalizeChildPath(path, out var cleanPath))
        { throw new ActivationRefusedException(ActivationRefusedException.UnknownChild, $"Invalid child path '{path}'."); }
        if (Snapshot.Json is not { } json)
        { throw new ActivationRefusedException(ActivationRefusedException.NoChildren, $"{FullKey} has no published view."); }
        var root = ViewValidation.Parse(json);
        if (!ViewValidation.HasChildren(root))
        { throw new ActivationRefusedException(ActivationRefusedException.NoChildren, $"{FullKey} has no child screens."); }
        if (!ViewValidation.TryFindChild(root, cleanPath, $"{FullKey}/{cleanPath}", out var childRef))
        { throw new ActivationRefusedException(ActivationRefusedException.UnknownChild, $"Child '{cleanPath}' is not in {FullKey}."); }
        if (childRef is not null && TryParseChildRef(childRef, out var explicitId)) { return explicitId; }
        var childKey = string.IsNullOrEmpty(Id.Key) ? cleanPath : $"{Id.Key}/{cleanPath}";
        return new NeuronId(Id.Brain, UIVocabulary.ViewType, childKey);
    }

    private bool TryParseChildRef(string childRef, out NeuronId neuronId)
    {
        var colon = childRef.IndexOf(':');
        if (colon > 0 && colon < childRef.Length - 1)
        { neuronId = new NeuronId(Id.Brain, childRef[..colon], childRef[(colon + 1)..]); return true; }
        neuronId = default;
        return false;
    }

    public Task Request(string signal, JsonElement? args = null) => Dispatch(new Command(".", signal, args));

    internal static bool Writes(Caller caller, string name)
    {
        if (!BrainExtensions.BelongsTo(name, caller.Brain.Value))
        {
            return false;
        }

        if (!caller.IsApp)
        {
            return true;
        }

        var app = caller.AppKey;
        if (string.IsNullOrEmpty(app))
        {
            return false;
        }

        return name.StartsWith(app + "/", StringComparison.Ordinal)
            || (!app.Contains('/', StringComparison.Ordinal)
                && name.StartsWith($"{caller.Brain.Value}/apps/{app}/", StringComparison.Ordinal));
    }

    private Task Emit(string signal, JsonElement? args, string? by)
    {
        if (OwningApp() is not { } app) { throw new UnauthorizedAccessException($"{FullKey} is not an app's view."); }
        return Get<IApp>(app).Emit(signal, ViewArgs.Stamped(args, value: null, by).GetRawText());
    }

    private NeuronId? OwningApp()
        => Id.Key.Split('/') is ["apps", var name, ..] && AppRef.TryOf(Id.Brain, name, out var app)
            ? PlainNeuronContracts.IdOf(typeof(IApp), app.Key)
            : null;

    private void RequireWriter()
    {
        var caller = this.Caller ?? throw new UnauthorizedAccessException("No caller was stamped on this call; a view is published only by a stamped one.");
        if (!Writes(caller, FullKey)) { throw new UnauthorizedAccessException("Only the owning brain and app may publish this view."); }
    }
}

[GenerateSerializer, Alias("ui.view-state.v2")]
internal sealed class ViewState
{
    [Id(0)] public string? Json { get; set; }
    [Id(1)] public long Generation { get; set; }
    [Id(2)] public long Source { get; set; }
    [Id(3)] public long Changes { get; set; }
}
