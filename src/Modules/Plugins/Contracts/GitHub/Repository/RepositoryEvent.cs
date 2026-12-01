namespace IntoChat.OS.Modules.Microsoft.GitHub;

// Installation, Repository and App are the delivery's routing hints; the neuron accepts only its own. The detail fields come
// from the verified payload: the review state, the asked reviewer, the commenter and a completed workflow run's conclusion.
// Event is GitHub's event name, except a conversation comment on a PR: GitHub sends it as issue_comment, and it arrives here
// as pull_request_comment.
public sealed record RepositoryEvent(
    string DeliveryId,
    string Event,
    string? Action,
    int? Number,
    string BodyHash,
    long? Installation = null,
    long? Repository = null,
    long? App = null,
    string? Author = null,
    string? ReviewState = null,
    string? RequestedReviewer = null,
    string? CommentAuthor = null,
    string? Conclusion = null,
    string? Assignee = null);
