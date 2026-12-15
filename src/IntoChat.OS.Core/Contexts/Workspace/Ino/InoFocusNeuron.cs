using System.Text.Json;
using DigitalBrain.Operations;
using DigitalBrain.Runtime.Orleans.Capabilities;
using IntoChat.OS.Modules.AI.Agents.Context;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

[DigitalBrain.Neurons.Neuron("ino.focus"), DigitalBrain.Neurons.StatelessNeuron]
internal sealed partial class InoFocusNeuron(ILogger<InoFocusNeuron> logger) : DigitalBrain.Neurons.Neuron, IFocus
{
    private IAgentContext Focus => Get<IAgentContext>(new DigitalBrain.NeuronId(Id.Brain, "agent-context", IFocus.ContextKey));

    public async Task<InoToolResult> Point(string target, FocusTone tone, string reason, FocusAction? action = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentNullException.ThrowIfNull(reason);
        if (action is not null) { ArgumentException.ThrowIfNullOrWhiteSpace(action.Kind); }
        if (tone == FocusTone.Critical && ContextTrust.Of(Context.Caller) == ContextTrust.Model)
        {
            return new InoToolResult("Critical is reserved for the platform", Ok: false);
        }
        var text = JsonSerializer.Serialize(new FocusJson(target.Trim(), tone.ToString(), reason,
            action is null ? null : new FocusActionJson(action.Kind, action.Argument ?? "")), WorkspaceFocusJsonContext.Default.FocusJson);
        try { await Focus.Set(new ContextEntry(IFocus.EntryName, text, [], [ContextTags.UiFocus])); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await Faulted("ino.focus.point", error).ConfigureAwait(true);
            return new InoToolResult($"Could not point at {target}: {error.Message}", Ok: false);
        }
        return new InoToolResult($"Pointing at {target}.");
    }

    public async Task<InoToolResult> Clear()
    {
        try { await Focus.Remove(IFocus.EntryName); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await Faulted("ino.focus.clear", error).ConfigureAwait(true);
            return new InoToolResult($"Could not clear the focus: {error.Message}", Ok: false);
        }
        return new InoToolResult("Cleared the focus.");
    }

    public Task<InoToolResult> Show(string title, string node)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return Task.FromResult(new InoToolResult("Title is required.", Ok: false));
        }

        if (!InoNodeCard.TryRead(node, out _, out var refusal))
        {
            return Task.FromResult(new InoToolResult(refusal, Ok: false));
        }

        var id = $"node-{Guid.NewGuid():N}";
        var card = new InoCard(id, "node", title.Trim(), string.Empty, IFocus.DefaultKey, "done") { Node = node };
        return Task.FromResult(new InoToolResult("Shown.", card));
    }

    private async Task Faulted(string operation, Exception error)
    {
        var detail = error.Message.Length > 500 ? error.Message[..500] : error.Message;
        try
        {
            await Publish(new OperationFaulted(operation, "ino.focus.context", Retryable: false, detail)).ConfigureAwait(true);
        }
        catch (Exception publishError) when (publishError is not OperationCanceledException and not OutOfMemoryException)
        {
            Warn_publishing_fault(logger, publishError, operation);
        }
    }
}

internal sealed partial record FocusActionJson(string Kind, string Argument);

internal sealed partial record FocusJson(string Target, string Tone, string Reason, FocusActionJson? Action);

internal static partial class PresenceText
{
    // The focus a ui.focus entry names, or null when its text is not a focus. A model may not raise a Critical focus.
    public static Focus? FocusOf(ContextEntry entry)
    {
        FocusJson? parsed;
        try { parsed = JsonSerializer.Deserialize(entry.Text, WorkspaceFocusJsonContext.Default.FocusJson); }
        catch (JsonException) { return null; }
        if (parsed is null || string.IsNullOrWhiteSpace(parsed.Target) || parsed.Reason is null
            || !Enum.TryParse<FocusTone>(parsed.Tone, ignoreCase: true, out var tone) || !Enum.IsDefined(tone)) { return null; }
        if (tone == FocusTone.Critical && entry.Provenance?.Trust is not (ContextTrust.App or ContextTrust.Platform)) { return null; }
        var action = parsed.Action is { Kind: { Length: > 0 } kind } a ? new FocusAction(kind, a.Argument ?? "") : null;
        return new Focus(parsed.Target, tone, parsed.Reason, action);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "publishing {operation} fault")]
    private static partial void Warn_publishing_fault(ILogger logger, Exception exception, string operation);
}
