using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using IntoChat.Boot.Contracts;
using IntoChat.Sdk.Cloud.Boot;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Host.Execution;

public static partial class HostProcess
{
    public static void TryBindToParentLifetime(Process process, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(process);
        if (!OperatingSystem.IsWindows()) { return; }
        try { KillWithParentJob.Assign(process); }
        catch (Win32Exception ex)
        {
            KillTree(process, logger ?? NullLogger.Instance);
            throw new InvalidOperationException("Failed to bind child process to Windows Job Object.", ex);
        }
    }

    private static ProcessStartInfo CreateStartInfo(HostProcessRequest request, bool redirect)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FileName);
        var info = new ProcessStartInfo(ExecutableLocator.Resolve(request.FileName))
        {
            UseShellExecute = false,
            CreateNoWindow = request.CreateNoWindow,
            RedirectStandardInput = redirect,
            RedirectStandardOutput = redirect,
            RedirectStandardError = redirect,
        };
        ApplyOutputEncodingAndPaths(info, request, redirect);
        ConfigureEnvironment(info, request);
        return info;
    }

    private static void ApplyOutputEncodingAndPaths(ProcessStartInfo info, HostProcessRequest request, bool redirect)
    {
        if (redirect && request.OutputEncoding is { } encoding)
        {
            info.StandardOutputEncoding = encoding;
            info.StandardErrorEncoding = encoding;
        }

        if (!string.IsNullOrWhiteSpace(request.WorkingDirectory))
        {
            info.WorkingDirectory = request.WorkingDirectory;
        }

        if (request.RawArguments is not null)
        {
            info.Arguments = request.RawArguments;
            return;
        }

        foreach (var argument in request.Arguments ?? [])
        {
            info.ArgumentList.Add(argument);
        }
    }

    private static void ConfigureEnvironment(ProcessStartInfo info, HostProcessRequest request)
    {
        LivePathEnvironmentRefresher.RefreshChildPath(info.Environment);
        ChildEnvironmentPolicy.Scrub(info);
        foreach (var name in request.RemoveVariables)
        {
            _ = info.Environment.Remove(name);
        }

        ForwardAllowedVariables(info, request);
        foreach (var (name, value) in request.Environment ?? new Dictionary<string, string>())
        {
            info.Environment[name] = value;
        }
    }

    private static void ForwardAllowedVariables(ProcessStartInfo info, HostProcessRequest request)
    {
        if (request.Forward.Count == 0)
        {
            return;
        }

        foreach (DictionaryEntry entry in System.Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string name
                && entry.Value is string value
                && !ChildEnvironmentPolicy.IsNeverForwarded(name)
                && Matches(request.Forward, name))
            {
                info.Environment[name] = value;
            }
        }
    }

    private static bool Matches(IReadOnlyList<string> patterns, string name)
    {
        foreach (var pattern in patterns)
        {
            var matched = pattern.EndsWith('*')
                ? name.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase)
                : string.Equals(name, pattern, StringComparison.OrdinalIgnoreCase);
            if (matched)
            {
                return true;
            }
        }

        return false;
    }

    private static string TailLines(string text, int maxLines)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        return lines.Length <= maxLines
            ? text.Trim()
            : string.Join('\n', lines[^maxLines..]).Trim();
    }
}
