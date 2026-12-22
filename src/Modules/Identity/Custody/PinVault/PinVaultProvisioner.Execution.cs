using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.OS.Host.Custody.PinVault;

public sealed partial class PinVaultProvisioner
{
    public async Task<PinVaultCommandResult> AddEntryFromBytesAsync(
        PinVaultAddEntrySpec spec,
        ReadOnlyMemory<byte> secretBytes,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (secretBytes.IsEmpty) { throw new ArgumentException("Secret payload cannot be empty.", nameof(secretBytes)); }

        var binary = PinVaultBinaryResolver.ResolveCli(_configuration, _fileExists);
        if (string.IsNullOrWhiteSpace(binary))
        {
            return new PinVaultCommandResult(false, 127, "pin-vault CLI binary is not installed on this machine.");
        }

        var (exitCode, _, _) = await _executor(binary, BuildAddArguments(spec), secretBytes, BuildOuterEnvironment(), ct).ConfigureAwait(false);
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

        var (exitCode, _, _) = await _executor(binary, BuildMigrateArguments(entryName), null, BuildOuterEnvironment(), ct).ConfigureAwait(false);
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
        if (!string.IsNullOrWhiteSpace(guiBinary)) { env[PinVaultBinaryResolver.PinVaultGuiBinaryEnvVar] = guiBinary; }
        var (targetBinary, args) = ResolveGuiTarget(cliBinary, guiBinary, entryName);
        var (exitCode, _, _) = await _executor(targetBinary, args, null, env, ct).ConfigureAwait(false);
        _statusReader?.InvalidateCache();
        return exitCode == 0
            ? new PinVaultCommandResult(true, 0, "Unlocked PinVault via native GUI prompt.")
            : new PinVaultCommandResult(false, exitCode, $"PinVault GUI unlock exited with code {exitCode}.");
    }

    private static (string Binary, IReadOnlyList<string> Args) ResolveGuiTarget(
        string? cliBinary, string? guiBinary, string? entryName)
    {
        if (!string.IsNullOrWhiteSpace(cliBinary))
        {
            return (cliBinary, BuildGuiUnlockArguments(entryName));
        }

        return (guiBinary!, string.IsNullOrWhiteSpace(entryName) ? ["unlock"] : ["unlock", entryName]);
    }

    private Dictionary<string, string?> BuildOuterEnvironment()
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal);
        _outerStrategy.ApplyEnvironment(env, PinVaultBinaryResolver.ResolvePinVaultHome(_configuration));
        return env;
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> ExecuteProcessAsync(
        string binaryPath,
        IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte>? stdinSecret,
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken ct)
    {
        var psi = BuildProcessStartInfo(binaryPath, arguments, environment);
        try
        {
            using var proc = Process.Start(psi);
            if (proc is null) { return (127, string.Empty, string.Empty); }

            await WriteStdinSecretAsync(proc, stdinSecret, ct).ConfigureAwait(false);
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

    private static ProcessStartInfo BuildProcessStartInfo(
        string binaryPath, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment)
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
        foreach (var arg in arguments) { psi.ArgumentList.Add(arg); }
        foreach (var (key, val) in environment)
        {
            if (val is null) { psi.Environment.Remove(key); }
            else { psi.Environment[key] = val; }
        }

        return psi;
    }

    private static async Task WriteStdinSecretAsync(Process proc, ReadOnlyMemory<byte>? stdinSecret, CancellationToken ct)
    {
        if (stdinSecret is not { Length: > 0 } secret) { return; }
        var scratch = secret.ToArray();
        try
        {
            await proc.StandardInput.BaseStream.WriteAsync(scratch, ct).ConfigureAwait(false);
            await proc.StandardInput.BaseStream.FlushAsync(ct).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(scratch); }
    }
}
