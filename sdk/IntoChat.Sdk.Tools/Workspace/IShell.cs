using ReadOnlyAttribute = Orleans.Concurrency.ReadOnlyAttribute;
using Orleans.Concurrency;
using System.ComponentModel;
using IntoChat.Contracts;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Tools.Workspace;

[GenerateSerializer, Alias("os.shell.run-result")]
public sealed record ShellRunResult(
    [property: Id(0)] int ExitCode,
    [property: Id(1)] string StandardOutput,
    [property: Id(2)] string StandardError,
    [property: Id(3)] bool TimedOut = false,
    [property: Id(4)] string? WorkId = null,
    [property: Id(5)] string? ResolvedShell = null,
    [property: Id(6)] bool Backgrounded = false)
{
    public ShellRunResult() : this(0, "", "", false, null, null, false) { }
}

[GenerateSerializer, Alias("os.shell.which-result")]
public sealed record ShellWhichResult(
    [property: Id(0)] string Command,
    [property: Id(1)] bool Found,
    [property: Id(2)] string? ResolvedPath)
{
    public ShellWhichResult() : this("", false, null) { }
}

[NeuronAlias("os.shell"), DefaultNeuronType("os.shell"), DefaultNeuronKey(DefaultKey)]
[Description("Cross-platform confined shell and executable runner with live PATH refresh.")]
public interface IShell
{
    const string DefaultKey = "local";

    [AlwaysInterleave, Orleans.ResponseTimeout("00:05:00")]
    [Description("Run a command using pwsh, powershell, cmd, bash, zsh, or direct exec inside consented roots with live PATH refresh.")]
    Task<ShellRunResult> Run(
        string command,
        string? shell = null,
        string? workingDirectory = null,
        Dictionary<string, string>? environment = null,
        int timeoutSeconds = 60,
        bool background = false,
        CancellationToken cancellationToken = default);

    [ReadOnly, AlwaysInterleave]
    [Description("Locate an executable on the live refreshed PATH and well-known tool directories.")]
    Task<ShellWhichResult> Which(string command, CancellationToken cancellationToken = default);
}
