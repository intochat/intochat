using System.Text;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Host.Execution;

internal static class ConfinedEnvironmentBuilder
{
    private static readonly string[] SafeWindowsSystemVariables =
    [
        "SystemRoot",
        "SystemDrive",
        "windir",
        "ComSpec",
        "PATHEXT",
        "NUMBER_OF_PROCESSORS",
        "PROCESSOR_ARCHITECTURE",
        "ProgramFiles",
        "ProgramFiles(x86)",
        "ProgramData",
    ];

    public static IReadOnlyDictionary<string, string> BuildCleanWindowsDictionary(
        ConfinementSpec spec,
        string tempDirectory)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(tempDirectory);

        var variables = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        CopySafeSystemVariables(variables);
        variables["PATH"] = BuildWindowsSafePath();
        variables["TEMP"] = tempDirectory;
        variables["TMP"] = tempDirectory;
        variables["USERPROFILE"] = spec.WorkingDirectory;
        variables["APPDATA"] = Path.Combine(tempDirectory, "appdata");
        variables["LOCALAPPDATA"] = Path.Combine(tempDirectory, "localappdata");
        ConfinedDotnetEnvironment.ApplyTo(variables);
        variables["DOTNET_EnableWriteXorExecute"] = "0";
        variables["DOTNET_EnableDiagnostics"] = "0";
        variables["SPIKE_WINDOWS"] = "0";
        MergeAllowedCleanEnvironment(variables, spec.CleanEnvironment);
        return variables;
    }

    public static IReadOnlyDictionary<string, string> BuildCleanPosixDictionary(
        ConfinementSpec spec,
        string tempDirectory)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(tempDirectory);

        var env = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["PATH"] = "/usr/local/bin:/usr/bin:/bin",
            ["HOME"] = spec.WorkingDirectory,
            ["TMPDIR"] = tempDirectory,
            ["TEMP"] = tempDirectory,
            ["TMP"] = tempDirectory,
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_NOLOGO"] = "1",
        };
        MergeAllowedCleanEnvironment(env, spec.CleanEnvironment);
        return env;
    }

    public static string BuildUnicodeEnvironmentBlock(IReadOnlyDictionary<string, string> variables)
    {
        ArgumentNullException.ThrowIfNull(variables);
        var sorted = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in variables)
        {
            if (!string.IsNullOrWhiteSpace(k)
                && !k.Contains('=', StringComparison.Ordinal)
                && !k.Contains('\0', StringComparison.Ordinal))
            {
                sorted[k] = (v ?? string.Empty).Replace("\0", string.Empty, StringComparison.Ordinal);
            }
        }

        var sb = new StringBuilder();
        foreach (var (name, value) in sorted)
        {
            sb.Append(name).Append('=').Append(value).Append('\0');
        }

        sb.Append('\0');
        return sb.ToString();
    }

    public static string FormatCommandLine(string executablePath, IReadOnlyList<string> arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        ArgumentNullException.ThrowIfNull(arguments);

        var sb = new StringBuilder();
        AppendQuotedArgument(sb, executablePath);
        foreach (var arg in arguments)
        {
            sb.Append(' ');
            AppendQuotedArgument(sb, arg ?? string.Empty);
        }

        return sb.ToString();
    }

    private static void CopySafeSystemVariables(IDictionary<string, string> variables)
    {
        foreach (var name in SafeWindowsSystemVariables)
        {
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value)
            {
                variables[name] = value;
            }
        }
    }

    private static string BuildWindowsSafePath()
    {
        var systemDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return string.Join(
            ';',
            new[]
            {
                systemDir,
                windowsDir,
                Path.Combine(systemDir, "WindowsPowerShell", "v1.0"),
                Path.Combine(programFiles, "dotnet"),
                Path.Combine(programFiles, "Git", "cmd"),
                Path.Combine(programFiles, "GitHub CLI"),
            }.Where(static p => !string.IsNullOrWhiteSpace(p)));
    }

    private static void MergeAllowedCleanEnvironment(
        IDictionary<string, string> target,
        IReadOnlyDictionary<string, string> source)
    {
        foreach (var (key, value) in source)
        {
            if (ChildEnvironmentPolicy.IsAllowedSandboxBootstrapVariable(key)
                || !ChildEnvironmentPolicy.IsBlockedSecretVariableName(key))
            {
                target[key] = value;
            }
        }
    }

    private static void AppendQuotedArgument(StringBuilder sb, string argument)
    {
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '\n', '\v', '"']) < 0)
        { sb.Append(argument); return; }

        sb.Append('"');
        var backslashes = 0;
        foreach (var ch in argument)
        {
            if (ch == '\\') { backslashes++; }
            else if (ch == '"')
            {
                sb.Append('\\', backslashes * 2 + 1).Append('"');
                backslashes = 0;
            }
            else
            {
                if (backslashes > 0) { sb.Append('\\', backslashes); backslashes = 0; }
                sb.Append(ch);
            }
        }
        if (backslashes > 0) { sb.Append('\\', backslashes * 2); }
        sb.Append('"');
    }
}
