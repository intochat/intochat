namespace IntoChat.OS.Modules.Microsoft.GitHub.Webhook;

// Installation, Repository and App are the delivery's routing hints; the neuron accepts only its own.
// Event is GitHub's event name, except a conversation comment on a PR: GitHub sends it as issue_comment, and it arrives here
// as pull_request_comment.
[GenerateSerializer, Alias("github.webhook-event")]
internal sealed record RepositoryEvent(
    [property: Id(0)] string DeliveryId,
    [property: Id(1)] string Event,
    [property: Id(2)] string? Action,
    [property: Id(3)] int? Number,
    [property: Id(4)] string BodyHash,
    [property: Id(5)] long? Installation = null,
    [property: Id(6)] long? Repository = null,
    [property: Id(7)] long? App = null,
    [property: Id(8)] string? Author = null,
    [property: Id(9)] string? ReviewState = null,
    [property: Id(10)] string? RequestedReviewer = null,
    [property: Id(11)] string? CommentAuthor = null,
    [property: Id(12)] string? Conclusion = null,
    [property: Id(13)] string? Assignee = null,
    [property: Id(14)] long? CommentId = null,
    [property: Id(15)] string? CommentUrl = null,
    [property: Id(16)] string? CommentBody = null,
    [property: Id(17)] string? CommentPath = null,
    [property: Id(18)] int? CommentLine = null,
    [property: Id(19)] DateTimeOffset? CommentCreatedAt = null,
    [property: Id(20)] long? ReviewId = null,
    [property: Id(21)] string? ReviewUrl = null,
    [property: Id(22)] string? ReviewBody = null,
    [property: Id(23)] string? ReviewCommitSha = null,
    [property: Id(24)] DateTimeOffset? ReviewSubmittedAt = null,
    [property: Id(25)] string? Label = null,
    [property: Id(26)] bool Merged = false,
    [property: Id(27)] string? MergeSha = null,
    [property: Id(28)] string? MergedBy = null,
    [property: Id(29)] string? Actor = null);
