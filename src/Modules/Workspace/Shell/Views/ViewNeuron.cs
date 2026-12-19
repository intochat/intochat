using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Apps;
using AppRef = IntoChat.OS.Host.Primitives.AppRef;

namespace IntoChat.OS.Modules.Flutter.Views;

[Neuron(UIVocabulary.ViewType)]
internal sealed class ViewNeuron : UiNeuron<ViewState>, IView, IScreen
{
    public async Task Publish(long generation, View view)
    {
        RequireWriter();
        var json = ViewValidation.Serialize(view);
        if (generation < Snapshot.Source || json == Snapshot.Json) { return; }
        var next = checked(Snapshot.Generation + 1);
        await Save(new() { Json = json, Generation = next, Source = generation, Changes = Snapshot.Changes + 1 }, new FlutterViewChanged(FullKey, next));
    }

    [ReadOnlyCall]
    public Task<PublishedView?> Read() => Task.FromResult(Snapshot.Json is { } json
        ? new PublishedView(FullKey, Snapshot.Generation, ViewValidation.Parse(json))
        : null);

    public Task<PublishedView?> Open() => Read();
    public Task<PublishedView?> Read(string? alias) => Read();
    public Task<PublishedView?> ReadChild(string path)
        => Task.FromException<PublishedView?>(new ActivationRefusedException(ActivationRefusedException.UnknownChild));

    public async Task Dispatch(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        RequireSameBrain();
        if (!ViewValidation.ToSelf(command)) { throw new ActivationRefusedException(ActivationRefusedException.NoChildren); }
        if (Snapshot.Json is not { } json || !ViewValidation.SendsToSelf(ViewValidation.Parse(json), command.Signal))
        {
            throw new ActivationRefusedException(ActivationRefusedException.NoEmit, $"The view of {FullKey} sends no '{command.Signal}'.");
        }
        await Emit(command.Signal, command.Args, Context.Caller?.For?.Principal);
    }

    public Task Request(string signal, JsonElement? args = null) => Dispatch(new Command(".", signal, args));

    internal static bool Writes(Caller caller, string name)
        => BrainKey.BelongsTo(name, caller.Brain.Value) && (!CallerRules.IsApp(caller, out var app)
            || (!string.IsNullOrEmpty(app) && name.StartsWith(app + "/", StringComparison.Ordinal)));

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
        var caller = Context.Caller ?? throw new UnauthorizedAccessException("No caller was stamped on this call; a view is published only by a stamped one.");
        if (!Writes(caller, FullKey)) { throw new UnauthorizedAccessException("Only the owning brain and app may publish this view."); }
    }
}

[GenerateSerializer, Alias("ui.view-state.v2")]
[ExportableState]
internal sealed class ViewState
{
    [Id(0)] public string? Json { get; set; }
    [Id(1)] public long Generation { get; set; }
    [Id(2)] public long Source { get; set; }
    [Id(3)] public long Changes { get; set; }
}

internal static class ViewValidation
{
    private static readonly JsonDocumentOptions Document = new() { MaxDepth = 256 };
    private const string SelfTarget = ".";

    public static bool ToSelf(Command command) => string.Equals(command.Target, SelfTarget, StringComparison.Ordinal);

    public static string Serialize(View view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var json = Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(view, typeof(View)));
        if (Encoding.UTF8.GetByteCount(json) > 1_048_576) { throw new ArgumentException("A view is limited to 1 MiB."); }
        using var document = JsonDocument.Parse(json, Document);
        var count = 0;
        Walk(document.RootElement, 0, ref count);
        return json;
    }

    public static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json, Document);
        return LegacyViewJson.Normalize(document.RootElement.Clone());
    }

    public static JsonElement? Find(JsonElement root, string key)
    {
        var pending = new Stack<JsonElement>([root]);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (element.ValueKind == JsonValueKind.Object)
            {
                if (IsMatchedKeyNode(element, key)) { return element; }
                foreach (var property in element.EnumerateObject().Reverse().Where(p => p.Name is not ("command" or "close" or "onSubmit" or "args"))) { pending.Push(property.Value); }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray().Reverse()) { pending.Push(item); }
            }
        }
        return null;
    }

    public static bool SendsToSelf(JsonElement root, string signal)
    {
        var pending = new Stack<JsonElement>([root]);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Name is "command" or "close" or "onSubmit" && property.Value.ValueKind == JsonValueKind.Object
                        && Text(property.Value, "target") == SelfTarget && Text(property.Value, "signal") == signal)
                    {
                        return true;
                    }
                    if (property.Name is not "args") { pending.Push(property.Value); }
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray()) { pending.Push(item); }
            }
        }
        return false;
    }

    private static void Walk(JsonElement element, int depth, ref int count)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String)
            {
                if (++depth > 32 || ++count > 512) { throw new ArgumentException("A view is a tree of at most 512 nodes and depth 32."); }
            }
            foreach (var property in element.EnumerateObject().Where(p => p.Name is not ("command" or "close" or "onSubmit" or "args"))) { Walk(property.Value, depth, ref count); }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) { Walk(item, depth, ref count); }
        }
    }

    private static bool IsMatchedKeyNode(JsonElement element, string key)
        => element.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String && k.GetString() == key
            && (Has(element, "kind", JsonValueKind.String) || Has(element, "command", JsonValueKind.Object)
                || Has(element, "close", JsonValueKind.Object) || Has(element, "intent", JsonValueKind.Object)
                || Has(element, "resolve", JsonValueKind.Object) || Has(element, "onSubmit", JsonValueKind.Object));

    private static string? Text(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Has(JsonElement element, string name, JsonValueKind kind) => element.TryGetProperty(name, out var value) && value.ValueKind == kind;
}
