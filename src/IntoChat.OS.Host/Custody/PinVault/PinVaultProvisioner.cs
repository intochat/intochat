using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Host.Custody.PinVault;

public sealed record PinVaultAddEntrySpec(
    string EntryName,
    string ReceiverExecutable,
    IReadOnlyList<string> ReceiverArguments,
    string? Kind = null,
    string? Description = null,
    IReadOnlyList<string>? Tags = null,
    string? Expects = null,
    string? ReceiverTarget = null);

public sealed record PinVaultCommandResult(
    bool Succeeded,
    int ExitCode,
    string Summary);

public sealed partial class PinVaultProvisioner
{
    public delegate Task<(int ExitCode, string Stdout, string Stderr)> PinVaultCommandExecutor(
        string binaryPath,
        IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte>? stdinSecret,
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken ct);

    private readonly IConfiguration? _configuration;
    private readonly IPinVaultOuterEnvStrategy _outerStrategy;
    private readonly PinVaultStatusReader? _statusReader;
    private readonly PinVaultCommandExecutor _executor;
    private readonly Func<string, bool>? _fileExists;

    public PinVaultProvisioner(
        IConfiguration? configuration = null,
        IPinVaultOuterEnvStrategy? outerStrategy = null,
        PinVaultStatusReader? statusReader = null,
        PinVaultCommandExecutor? executor = null,
        Func<string, bool>? fileExists = null)
    {
        _configuration = configuration;
        _outerStrategy = outerStrategy ?? PinVaultStatusReader.SelectDefaultOuterStrategy();
        _statusReader = statusReader;
        _executor = executor ?? ExecuteProcessAsync;
        _fileExists = fileExists;
    }

    public static PinVaultAddEntrySpec ForIntoChatReceiver(
        string entryName,
        string kernelExecutablePath,
        string? kind = "credential",
        string? description = null,
        IReadOnlyList<string>? tags = null)
    {
        if (!PinVaultEntryName.IsValid(entryName))
        {
            throw new ArgumentException($"Invalid pin-vault entry name '{entryName}'.", nameof(entryName));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(kernelExecutablePath);
        return new PinVaultAddEntrySpec(
            EntryName: entryName,
            ReceiverExecutable: kernelExecutablePath.Trim(),
            ReceiverArguments: [PinVaultCliLauncher.PinReceiverFlag, entryName],
            Kind: kind,
            Description: description,
            Tags: tags,
            Expects: "token",
            ReceiverTarget: $"intochat:{entryName}");
    }

    public static PinVaultAddEntrySpec ForCiRunnersOwner(
        string entryName,
        string ownerOrOrg,
        string ciRunnersExecutable = "ci-runners",
        string? description = null)
    {
        if (!PinVaultEntryName.IsValid(entryName))
        {
            throw new ArgumentException($"Invalid pin-vault entry name '{entryName}'.", nameof(entryName));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(ownerOrOrg);
        ArgumentException.ThrowIfNullOrWhiteSpace(ciRunnersExecutable);
        var cleanOwner = ownerOrOrg.Trim();
        return new PinVaultAddEntrySpec(
            EntryName: entryName,
            ReceiverExecutable: ciRunnersExecutable.Trim(),
            ReceiverArguments: ["unlock", "--owner", cleanOwner, "--stdin"],
            Kind: "github-pat",
            Description: description ?? $"GitHub Actions runner registration token for {cleanOwner}",
            Tags: ["ci-runners", $"owner:{cleanOwner}"],
            Expects: "github-token",
            ReceiverTarget: $"ci-runners:{cleanOwner}");
    }

    public static IReadOnlyList<string> BuildAddArguments(PinVaultAddEntrySpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (!PinVaultEntryName.IsValid(spec.EntryName))
        {
            throw new ArgumentException($"Invalid pin-vault entry name '{spec.EntryName}'.", nameof(spec));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(spec.ReceiverExecutable);
        var args = new List<string> { "add", spec.EntryName, "--stdin", "--receiver-cmd", spec.ReceiverExecutable.Trim() };
        AppendOptionalAddArguments(args, spec);
        return args;
    }

    private static void AppendOptionalAddArguments(List<string> args, PinVaultAddEntrySpec spec)
    {
        foreach (var receiverArg in spec.ReceiverArguments)
        {
            if (!string.IsNullOrEmpty(receiverArg)) { args.Add("--receiver-arg"); args.Add(receiverArg); }
        }

        AddFlagIfPresent(args, "--kind", spec.Kind);
        AddFlagIfPresent(args, "--description", spec.Description);
        if (spec.Tags is { Count: > 0 })
        {
            foreach (var tag in spec.Tags) { AddFlagIfPresent(args, "--tag", tag); }
        }

        AddFlagIfPresent(args, "--expects", spec.Expects);
        AddFlagIfPresent(args, "--receiver-target", spec.ReceiverTarget);
    }

    private static void AddFlagIfPresent(List<string> args, string flag, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) { args.Add(flag); args.Add(value.Trim()); }
    }

    public static IReadOnlyList<string> BuildMigrateArguments(string? entryName = null)
    {
        if (string.IsNullOrWhiteSpace(entryName)) { return ["migrate"]; }
        if (!PinVaultEntryName.IsValid(entryName))
        {
            throw new ArgumentException($"Invalid pin-vault entry name '{entryName}'.", nameof(entryName));
        }

        return ["migrate", entryName];
    }

    public static IReadOnlyList<string> BuildGuiUnlockArguments(string? entryName = null)
    {
        if (string.IsNullOrWhiteSpace(entryName)) { return ["unlock", "--gui"]; }
        if (!PinVaultEntryName.IsValid(entryName))
        {
            throw new ArgumentException($"Invalid pin-vault entry name '{entryName}'.", nameof(entryName));
        }

        return ["unlock", entryName, "--gui"];
    }
}
