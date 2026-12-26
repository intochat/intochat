using System.ComponentModel;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Software.Marketplace.Contracts.Entities;

[GenerateSerializer, Alias("workspace.entity.vcs-pr")]
public sealed record SourceControlPullRequestResult(
    [property: Id(0)] string Repository,
    [property: Id(1)] int Number,
    [property: Id(2)] string Url,
    [property: Id(3)] string Title,
    [property: Id(4)] string HeadBranch,
    [property: Id(5)] string BaseBranch)
{
    public SourceControlPullRequestResult() : this("", 0, "", "", "", "") { }
}

[EntityContract("entity.vcs")]
[NeuronAlias("workspace.entity.vcs"), DefaultNeuronType("workspace.entity.vcs"), DefaultNeuronKey(DefaultKey)]
[Description("Universal source control entity facade for reading diffs, listing changed files, branching, and opening pull requests.")]
public interface ISourceControlEntity
{
    const string DefaultKey = "main";

    [Orleans.Concurrency.ReadOnly, Description("Read a unified diff for a repository or pull request target.")]
    Task<string> ReadDiffAsync(
        string target,
        CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Description("List relative file paths changed for a repository or pull request target.")]
    Task<string[]> ListChangedFilesAsync(
        string target,
        CancellationToken ct = default);

    [Description("Create a branch in the target repository.")]
    Task<string> CreateBranchAsync(
        string repository,
        string branchName,
        string? fromRef = null,
        CancellationToken ct = default);

    [Description("Open a pull request in the target repository.")]
    Task<SourceControlPullRequestResult> OpenPullRequestAsync(
        string repository,
        string title,
        string headBranch,
        string baseBranch,
        string body = "",
        CancellationToken ct = default);
}
