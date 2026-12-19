using System.Text.Json;
using DigitalBrain.UI;
using DigitalBrain.UI.Controls;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Modules.UI.Controls;

internal static class ChatThreadRenderer
{
    private static readonly JsonElement PinModelArgs = JsonSerializer.SerializeToElement(
        new Dictionary<string, bool> { ["default"] = true },
        WorkspaceJsonContext.Default.DictionaryStringBoolean);

    public static IReadOnlyList<ThreadMessage> Merge(IReadOnlyList<ThreadMessage> held, IReadOnlyList<ThreadMessage?> incoming)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(incoming);
        var result = held.ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var message in incoming)
        {
            if (message is null || string.IsNullOrWhiteSpace(message.Id) || !seen.Add(message.Id)) { continue; }
            var clean = Clean(message);
            var index = result.FindIndex(m => m.Id == message.Id);
            if (index >= 0) { result[index] = clean; } else { result.Add(clean); }
        }
        return [.. result.TakeLast(ChatThreadState.MaxMessages)];
    }

    public static ChatThreadView Draw(string key, IReadOnlyList<ThreadMessage> messages, bool showsStop, bool showsRetry)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(messages);
        return new ChatThreadView(
            key,
            [.. Shown(messages).Select(DrawMessage)],
            new ComposerNode(ChatThreadProps.ComposerKey, new Command(".", "control.submitText")),
            showsStop ? new Button(ChatThreadProps.StopKey, "Stop", new Command(".", "control.stop"), AutomationName: "Stop") : null,
            showsRetry ? new Button(ChatThreadProps.ErrorRetryKey, "Try again", RetryCommand(string.Empty), AutomationName: "Try again") : null,
            SelectModel: new ModelSelectNode(ChatThreadProps.SelectModelKey, new Command(".", "control.selectModel")),
            PinModel: new ModelSelectNode(ChatThreadProps.PinModelKey, new Command(".", "control.selectModel", PinModelArgs)));
    }

    private static MessageNode DrawMessage(ThreadMessage message)
    {
        var failed = message.IsFailed && message.Role == "assistant";
        var canRegenerate = !failed && message.CanRegenerate && message.Role == "assistant" && message.Status == "completed";
        var retry = failed
            ? new Button(ChatThreadProps.RetryKeyOf(message.Id), "Try again", RetryCommand(message.Id), AutomationName: "Try again")
            : canRegenerate
                ? new Button(ChatThreadProps.RegenerateKeyOf(message.Id), "Regenerate", RetryCommand(message.Id), AutomationName: "Regenerate")
                : null;
        return new MessageNode(
            message.Id, message.Role, message.Text,
            Cards: message.Cards.Count > 0 ? message.Cards : null,
            Activities: message.Activities.Count > 0 ? message.Activities : null,
            Status: message.Status, Model: message.Model, Retry: retry,
            ModelLabel: message.Model, ProviderIcon: message.ProviderIcon,
            Error: failed ? new ErrorLineNode(string.IsNullOrWhiteSpace(message.Failure) ? ChatThreadProps.NoAnswer : message.Failure) : null,
            Sender: message.Sender,
            Attachments: message.Attachments.Count > 0 ? message.Attachments : null);
    }

    private static Command RetryCommand(string id)
        => new(".", "control.retry", JsonSerializer.SerializeToElement(
            new Dictionary<string, string> { ["id"] = id },
            WorkspaceJsonContext.Default.DictionaryStringString));

    private static IReadOnlyList<ThreadMessage> Shown(IReadOnlyList<ThreadMessage> messages)
    {
        var selected = new List<ThreadMessage>(Math.Min(messages.Count, ChatThreadProps.MaxDrawnMessages));
        var total = 0;
        for (var i = messages.Count - 1; i >= 0 && selected.Count < ChatThreadProps.MaxDrawnMessages; i--)
        {
            var text = messages[i].Text ?? string.Empty;
            if (selected.Count == 0 && text.Length > ChatThreadProps.MaxDrawnChars)
            {
                selected.Add(messages[i] with { Text = text[..ChatThreadProps.MaxDrawnChars] });
                break;
            }
            if (total + text.Length > ChatThreadProps.MaxDrawnChars) { break; }
            selected.Add(messages[i]);
            total += text.Length;
        }
        selected.Reverse();
        return selected;
    }

    public static ThreadMessage Clean(ThreadMessage message) => message with
    {
        Text = message.Text ?? string.Empty,
        Role = string.IsNullOrWhiteSpace(message.Role) ? "assistant" : message.Role,
        Status = string.IsNullOrWhiteSpace(message.Status) ? "completed" : message.Status,
        Activities = message.Activities ?? [],
        Cards = message.Cards ?? [],
        Attachments = message.Attachments ?? [],
    };

    public static int IndexOf(IReadOnlyList<ThreadMessage> messages, string id)
    {
        for (var i = 0; i < messages.Count; i++) { if (messages[i].Id == id) { return i; } }
        return -1;
    }
}
