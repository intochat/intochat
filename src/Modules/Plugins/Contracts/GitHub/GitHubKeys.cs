using System.Globalization;
using DigitalBrain;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

public static class GitHubIssueKey
{
    public static string Of(string ownerRepo, int number)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerRepo);
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        return $"{ownerRepo.Trim()}#{number}";
    }

    public static bool TryParse(string key, out string owner, out string repo, out int number)
        => GitHubPullRequestKey.TryParse(key, out owner, out repo, out number);
}

public static class GitHubPullRequestKey
{
    public static string Of(string ownerRepo, int number)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerRepo);
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        return $"{ownerRepo.Trim()}#{number}";
    }

    public static bool TryParse(string key, out string owner, out string repo, out int number)
    {
        owner = "";
        repo = "";
        number = 0;
        if (string.IsNullOrWhiteSpace(key)) { return false; }

        var hashIndex = key.LastIndexOf('#');
        if (hashIndex <= 0 || hashIndex >= key.Length - 1) { return false; }
        if (!int.TryParse(key.AsSpan(hashIndex + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out number) || number < 1)
        {
            return false;
        }

        var slug = key[..hashIndex].Trim();
        var slashIndex = slug.IndexOf('/');
        if (slashIndex <= 0 || slashIndex >= slug.Length - 1 || slug.IndexOf('/', slashIndex + 1) >= 0) { return false; }

        owner = slug[..slashIndex];
        repo = slug[(slashIndex + 1)..];
        return !string.IsNullOrWhiteSpace(owner) && !string.IsNullOrWhiteSpace(repo);
    }
}

public static class GitHubBrainExtensions
{
    public static IGitHubRepo GitHubRepo(this IBrain brain, string ownerRepo)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerRepo);
        return brain.Get<IGitHubRepo>(ownerRepo.Trim());
    }

    public static IGitHubIssue GitHubIssue(this IBrain brain, string ownerRepo, int number)
    {
        ArgumentNullException.ThrowIfNull(brain);
        return brain.Get<IGitHubIssue>(GitHubIssueKey.Of(ownerRepo, number));
    }

    public static IGitHubPullRequest GitHubPullRequest(this IBrain brain, string ownerRepo, int number)
    {
        ArgumentNullException.ThrowIfNull(brain);
        return brain.Get<IGitHubPullRequest>(GitHubPullRequestKey.Of(ownerRepo, number));
    }
}
