using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

public sealed record ThreadMessage(string Id, string Role, string Text, string Status = "completed")
{
    public string? Model { get; init; }

    public string? ProviderIcon { get; init; }

    public string? Failure { get; init; }

    public IReadOnlyList<ActivityNode> Activities { get; init; } = [];

    public IReadOnlyList<Node> Cards { get; init; } = [];

    public IReadOnlyList<AttachmentNode> Attachments { get; init; } = [];

    public bool CanRegenerate { get; init; }

    public SenderIdentity? Sender { get; init; }

    [JsonIgnore]
    public bool IsFailed => Status is "failed" or "interrupted" or "cancelled";

    public bool Equals(ThreadMessage? other) => other is not null && Id == other.Id && Role == other.Role && Text == other.Text && Status == other.Status
        && Model == other.Model && ProviderIcon == other.ProviderIcon && Failure == other.Failure && CanRegenerate == other.CanRegenerate
        && Equals(Sender, other.Sender)
        && Activities.SequenceEqual(other.Activities) && Cards.SequenceEqual(other.Cards) && Attachments.SequenceEqual(other.Attachments);

    public override int GetHashCode() => HashCode.Combine(Id, Role, Text, Status, Failure, CanRegenerate);
}

public sealed record ThreadMessagePatch(string? Text = null, string? Status = null, string? Model = null, string? Failure = null,
    IReadOnlyList<ActivityNode>? Activities = null, IReadOnlyList<Node>? Cards = null)
{
    public ThreadMessage ApplyTo(ThreadMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return message with
        {
            Text = Text ?? message.Text,
            Status = Status ?? message.Status,
            Model = Model ?? message.Model,
            Failure = Failure ?? message.Failure,
            Activities = Activities ?? message.Activities,
            Cards = Cards ?? message.Cards,
        };
    }

    public bool Equals(ThreadMessagePatch? other) => other is not null && Text == other.Text && Status == other.Status && Model == other.Model && Failure == other.Failure
        && Same(Activities, other.Activities) && Same(Cards, other.Cards);

    public override int GetHashCode() => HashCode.Combine(Text, Status, Model, Failure);

    private static bool Same<T>(IReadOnlyList<T>? a, IReadOnlyList<T>? b) => ReferenceEquals(a, b) || (a is not null && b is not null && a.SequenceEqual(b));
}

public sealed record ChatThreadError(string What, string? Detail = null, string? ActionLabel = null, string? Open = null, bool Retry = false);
