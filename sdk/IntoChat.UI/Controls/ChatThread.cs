namespace IntoChat.UI.Controls;

public sealed record ChatThreadState
{
    public const int MaxMessages = 500;

    [Showcase("""{"kind":"chatThreadView","key":"conversation","messages":[{"id":"m1","role":"user","text":"Summarise my week","status":"completed"},{"id":"m2","role":"assistant","text":"","status":"failed","retry":{"kind":"button","key":"retry:m2","label":"Try again","command":{"target":".","signal":"control.retry","args":{"id":"m2"}},"automationName":"Try again"},"error":{"kind":"errorLine","what":"The model did not answer."}}],"composer":{"key":"composer","onSubmit":{"owner":"control.chatThread","signal":"control.submitText"}},"props":{"placeholder":"Ask anything.","canSend":true,"dictation":false,"status":"failed","working":false,"isEnabled":true,"automationName":"Conversation"}}""")]
    public IReadOnlyList<ThreadMessage> Messages { get; init; } = [];

    public bool ShowsStop { get; init; }

    public bool ShowsRetry { get; init; }

    public bool AcceptsText { get; init; } = true;

    public bool Equals(ChatThreadState? other) => other is not null && ShowsStop == other.ShowsStop && ShowsRetry == other.ShowsRetry && AcceptsText == other.AcceptsText && Messages.SequenceEqual(other.Messages);

    public override int GetHashCode() => Messages.Count;
}

public sealed record ChatThreadView(string Key, IReadOnlyList<MessageNode> Messages, ComposerNode Composer, Button? Stop = null, Button? Retry = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ModelSelectNode? SelectModel = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ModelSelectNode? PinModel = null) : Node
{
    public const string NoAnswer = "The model did not answer.";
    public const int MaxDrawnMessages = 100;
    public const int MaxDrawnChars = 1_000_000;
    public const string ComposerKey = "composer";
    public const string SelectModelKey = "composer-model";
    public const string PinModelKey = "composer-model-default";
    public const string StopKey = "stop";
    public const string ErrorRetryKey = "error-action";
    public static string RetryKeyOf(string id) => $"retry:{id}";
    public static string RegenerateKeyOf(string id) => $"regenerate:{id}";

    public bool Equals(ChatThreadView? other) => other is not null && Key == other.Key && Messages.SequenceEqual(other.Messages)
        && Equals(Composer, other.Composer) && Equals(Stop, other.Stop) && Equals(Retry, other.Retry)
        && Equals(SelectModel, other.SelectModel) && Equals(PinModel, other.PinModel);

    public override int GetHashCode() => HashCode.Combine(Key, Messages.Count);
}
