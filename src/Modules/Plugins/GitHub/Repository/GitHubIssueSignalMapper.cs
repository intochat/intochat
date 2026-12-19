using DigitalBrain;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal static class GitHubIssueSignalMapper
{
    public static Signal? Build(
        GitHubIssueState state,
        string action,
        string actor,
        string eventId,
        GitHubComment? comment = null,
        string[]? addedLabels = null) => action switch
        {
            "opened" or "reopened" => new GitHubIssueOpened(state.Repository, state.Number, state.Title, state.Url, state.Author, state.Labels, eventId),
            "edited" => new GitHubIssueEdited(state.Repository, state.Number, state.Title, state.Url, actor, eventId),
            "commented" when comment is not null => new GitHubIssueCommented(state.Repository, state.Number, comment.Id, comment.Url, comment.Author, state.Title, state.Url, eventId),
            "labeled" => new GitHubIssueLabeled(state.Repository, state.Number, addedLabels is { Length: > 0 } ? addedLabels : state.Labels, actor, state.Title, state.Url, eventId),
            "closed" => new GitHubIssueClosed(state.Repository, state.Number, state.Title, state.Url, actor, eventId),
            _ => null,
        };
}
