using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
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

/// <summary>
/// Safely provisions, migrates, and triggers GUI unlock against Rust <c>hanzhad/pin-vault</c> (<c>pin-vault4</c>).
/// Never passes secret values on command-line arguments or logs stdout/stderr payload bytes.
/// </summary>
public sealed class PinVaultProvisioner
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

        var args = new List<string>
        {
            "add",
            spec.EntryName,
            "--stdin",
            "--receiver-cmd",
            spec.ReceiverExecutable.Trim(),
        };

        foreach (var receiverArg in spec.ReceiverArguments)
        {
            if (!string.IsNullOrEmpty(receiverArg))
            {
                args.Add("--receiver-arg");
                args.Add(receiverArg);
            }
        }

        if (!string.IsNullOrWhiteSpace(spec.Kind))
        {
            args.Add("--kind");
            args.Add(spec.Kind.Trim());
        }

        if (!string.IsNullOrWhiteSpace(spec.Description))
        {
            args.Add("--description");
            args.Add(spec.Description.Trim());
        }

        if (spec.Tags is { Count: > 0 })
        {
            foreach (var tag in spec.Tags)
            {
                if (!string.IsNullOrWhiteSpace(tag))
                {
                    args.Add("--tag");
                    args.Add(tag.Trim());
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(spec.Expects))
        {
            args.Add("--expects");
            args.Add(spec.Expects.Trim());
        }

        if (!string.IsNullOrWhiteSpace(spec.ReceiverTarget))
        {
            args.Add("--receiver-target");
            args.Add(spec.ReceiverTarget.Trim());
        }

        return args;
    }

    public static IReadOnlyList<string> BuildMigrateArguments(string? entryName = null)
    {
        if (string.IsNullOrWhiteSpace(entryName))
        {
            return ["migrate"];
        }

        if (!PinVaultEntryName.IsValid(entryName))
        {
            throw new ArgumentException($"Invalid pin-vault entry name '{entryName}'.", nameof(entryName));
        }

        return ["migrate", entryName];
    }

    public static IReadOnlyList<string> BuildGuiUnlockArguments(string? entryName = null)
    {
        if (string.IsNullOrWhiteSpace(entryName))
        {
            return ["unlock", "--gui"];
        }

        if (!PinVaultEntryName.IsValid(entryName))
        {
            throw new ArgumentException($"Invalid pin-vault entry name '{entryName}'.", nameof(entryName));
        }

        return ["unlock", entryName, "--gui"];
    }

    public async Task<PinVaultCommandResult> AddEntryFromBytesAsync(
        PinVaultAddEntrySpec spec,
        ReadOnlyMemory<byte> secretBytes,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (secretBytes.IsEmpty)
        {
            throw new ArgumentException("Secret payload cannot be empty.", nameof(secretBytes));
        }

        var binary = PinVaultBinaryResolver.ResolveCli(_configuration, _fileExists);
        if (string.IsNullOrWhiteSpace(binary))
        {
            return new PinVaultCommandResult(false, 127, "pin-vault CLI binary is not installed on this machine.");
        }

        var args = BuildAddArguments(spec);
        var env = BuildOuterEnvironment();
        var (exitCode, _, _) = await _executor(binary, args, secretBytes, env, ct).ConfigureAwait(false);
        _statusReader?.InvalidateCache();

        return exitCode == 0
            ? new PinVaultCommandResult(true, 0, $"Provisioned pin-vault4 entry '{spec.EntryName}'.")
            : new PinVaultCommandResult(false, exitCode, $"pin-vault add failed for '{spec.EntryName}' (exit {exitCode}).");
    }

    public async Task<PinVaultCommandResult> MigrateLegacyEntriesAsync(string? entryName = null, CancellationToken ct = default)
    {
        var binary = PinVaultBinaryResolver.ResolveCli(_configuration, _fileExists);
        if (string.IsNullOrWhiteSpace(binary))
        {
            return new PinVaultCommandResult(false, 127, "pin-vault CLI binary is not installed on this machine.");
        }

        var args = BuildMigrateArguments(entryName);
        var env = BuildOuterEnvironment();
        var (exitCode, _, _) = await _executor(binary, args, stdinSecret: null, env, ct).ConfigureAwait(false);
        _statusReader?.InvalidateCache();

        return exitCode == 0
            ? new PinVaultCommandResult(true, 0, "Migrated legacy pin-vault entries to pin-vault4 format.")
            : new PinVaultCommandResult(false, exitCode, $"pin-vault migrate exited with code {exitCode}.");
    }

    public async Task<PinVaultCommandResult> UnlockWithGuiAsync(string? entryName = null, CancellationToken ct = default)
    {
        var cliBinary = PinVaultBinaryResolver.ResolveCli(_configuration, _fileExists);
        var guiBinary = PinVaultBinaryResolver.ResolveGui(_configuration, _fileExists);
        if (string.IsNullOrWhiteSpace(cliBinary) && string.IsNullOrWhiteSpace(guiBinary))
        {
            return new PinVaultCommandResult(false, 127, "Neither pin-vault nor pin-vault-gui is installed on this machine.");
        }

        var env = BuildOuterEnvironment();
        if (!string.IsNullOrWhiteSpace(guiBinary))
        {
            env[PinVaultBinaryResolver.PinVaultGuiBinaryEnvVar] = guiBinary;
        }

        string targetBinary;
        IReadOnlyList<string> args;
        if (!string.IsNullOrWhiteSpace(cliBinary))
        {
            targetBinary = cliBinary;
            args = BuildGuiUnlockArguments(entryName);
        }
        else
        {
            targetBinary = guiBinary!;
            args = string.IsNullOrWhiteSpace(entryName) ? ["unlock"] : ["unlock", entryName];
        }

        var (exitCode, _, _) = await _executor(targetBinary, args, stdinSecret: null, env, ct).ConfigureAwait(false);
        _statusReader?.InvalidateCache();

        return exitCode == 0
            ? new PinVaultCommandResult(true, 0, "Unlocked PinVault via native GUI prompt.")
            : new PinVaultCommandResult(false, exitCode, $"PinVault GUI unlock exited with code {exitCode}.");
    }

    private Dictionary<string, string?> BuildOuterEnvironment()
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal);
        var home = PinVaultBinaryResolver.ResolvePinVaultHome(_configuration);
        _outerStrategy.ApplyEnvironment(env, home);
        return env;
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> ExecuteProcessAsync(
        string binaryPath,
        IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte>? stdinSecret,
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = binaryPath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        foreach (var (key, val) in environment)
        {
            if (val is null)
            {
                psi.Environment.Remove(key);
            }
            else
            {
                psi.Environment[key] = val;
            }
        }

        try
        {
            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return (127, string.Empty, string.Empty);
            }

            if (stdinSecret is { Length: > 0 } secret)
            {
                var scratch = secret.ToArray();
                try
                {
                    await proc.StandardInput.BaseStream.WriteAsync(scratch, ct).ConfigureAwait(false);
                    await proc.StandardInput.BaseStream.FlushAsync(ct).ConfigureAwait(false);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(scratch);
                }
            }

            proc.StandardInput.Close();

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            return (proc.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            return (127, string.Empty, ex.GetType().Name);
        }
    }
}
