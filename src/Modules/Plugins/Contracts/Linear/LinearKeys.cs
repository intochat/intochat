using DigitalBrain;

namespace IntoChat.OS.Modules.Linear;

/// <summary>Canonical neuron keys and <see cref="NeuronId"/> builders for Linear connection and aggregate twins.</summary>
public static class LinearKeys
{
    public const string ConnectionNeuronType = "linear";
    public const string TeamNeuronType = "linear.team";
    public const string ProjectNeuronType = "linear.project";
    public const string IssueNeuronType = "linear.issue";
    public const string DefaultTeamKey = "INT";
    public const string DefaultConnectionId = "main";

    public static string ConnectionKey(string connectionId = DefaultConnectionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        return $"connection/{ConnectionNeuronType}/{Uri.EscapeDataString(connectionId.Trim())}";
    }

    public static NeuronId ConnectionId(BrainId brain, string connectionId = DefaultConnectionId)
        => new(brain, ConnectionNeuronType, ConnectionKey(connectionId));

    public static string NormalizeTeamKey(string teamKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(teamKey);
        return teamKey.Trim().ToUpperInvariant();
    }

    public static string NormalizeProjectKey(string projectSlug)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectSlug);
        return projectSlug.Trim();
    }

    public static string NormalizeIssueKey(string issueIdentifier)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issueIdentifier);
        return issueIdentifier.Trim().ToUpperInvariant();
    }

    public static NeuronId TeamId(BrainId brain, string teamKey = DefaultTeamKey)
        => new(brain, TeamNeuronType, NormalizeTeamKey(teamKey));

    public static NeuronId ProjectId(BrainId brain, string projectSlug)
        => new(brain, ProjectNeuronType, NormalizeProjectKey(projectSlug));

    public static NeuronId IssueId(BrainId brain, string issueIdentifier)
        => new(brain, IssueNeuronType, NormalizeIssueKey(issueIdentifier));

    /// <summary>Extracts the team key prefix from an issue identifier such as <c>"TEAM-42"</c>.</summary>
    public static string TeamKeyFromIdentifier(string? identifier, string fallback = DefaultTeamKey)
    {
        if (string.IsNullOrWhiteSpace(identifier)) { return fallback; }
        var dash = identifier.IndexOf('-', StringComparison.Ordinal);
        return dash > 0 ? identifier[..dash].Trim().ToUpperInvariant() : fallback;
    }
}

/// <summary>Typed <see cref="IBrain"/> convenience accessors for Linear team, project, and issue aggregate twins.</summary>
public static class LinearBrainExtensions
{
    /// <summary>Resolves the <see cref="ILinearTeam"/> twin for <paramref name="teamKey"/> (default <c>"INT"</c>).</summary>
    public static ILinearTeam LinearTeam(this IBrain brain, string teamKey = LinearKeys.DefaultTeamKey)
    {
        ArgumentNullException.ThrowIfNull(brain);
        return brain.Get<ILinearTeam>(LinearKeys.NormalizeTeamKey(teamKey));
    }

    /// <summary>Resolves the <see cref="ILinearProject"/> twin for <paramref name="slug"/>.</summary>
    public static ILinearProject LinearProject(this IBrain brain, string slug)
    {
        ArgumentNullException.ThrowIfNull(brain);
        return brain.Get<ILinearProject>(LinearKeys.NormalizeProjectKey(slug));
    }

    /// <summary>Resolves the <see cref="ILinearIssue"/> twin for <paramref name="identifier"/> (e.g. <c>"TEAM-42"</c>).</summary>
    public static ILinearIssue LinearIssue(this IBrain brain, string identifier)
    {
        ArgumentNullException.ThrowIfNull(brain);
        return brain.Get<ILinearIssue>(LinearKeys.NormalizeIssueKey(identifier));
    }

    /// <summary>Resolves a child <see cref="ILinearProject"/> twin from a brain for <paramref name="slug"/>.</summary>
    public static ILinearProject Project(this IBrain brain, string slug) => LinearProject(brain, slug);

    /// <summary>Resolves a child <see cref="ILinearIssue"/> twin from a brain for <paramref name="identifier"/>.</summary>
    public static ILinearIssue Issue(this IBrain brain, string identifier) => LinearIssue(brain, identifier);
}
