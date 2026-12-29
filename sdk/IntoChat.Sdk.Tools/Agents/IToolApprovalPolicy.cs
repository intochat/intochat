using IntoChat.Contracts;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Tools.Agents.Tools;

namespace IntoChat.Sdk.Tools.Agents;

[NeuronAlias("ai.tool-approval-policy"), DefaultNeuronType("ai.tool-approval-policy")]
public interface IToolApprovalPolicy : IGrainWithStringKey
{
    static string Key(string conversationKey)
        => string.IsNullOrWhiteSpace(conversationKey) ? "default" : conversationKey.Trim();

    Task<ToolApprovalStatus> GetStatusAsync(string toolName);

    Task GrantSessionTrustAsync(TimeSpan ttl);

    Task RevokeSessionTrustAsync();

    Task GrantAlwaysAllowAsync(string toolName);

    Task RevokeAlwaysAllowAsync(string toolName);
}

[GenerateSerializer]
[Alias("IntoChat.Sdk.Tools.Agents.ToolApprovalStatus")]
public sealed record ToolApprovalStatus(
    [property: Id(0)] bool HasSessionTrust,
    [property: Id(1)] bool HasAlwaysAllow,
    [property: Id(2)] DateTimeOffset? SessionExpiresAtUtc = null);
