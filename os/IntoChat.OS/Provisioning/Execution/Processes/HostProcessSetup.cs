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
        var getEnv = CreateEnvironmentLookup(request.BaseEnvironment);
        var info = new ProcessStartInfo(ExecutableLocator.Resolve(request.FileName, getEnv))
        {
            UseShellExecute = false,
            CreateNoWindow = request.CreateNoWindow,
            RedirectStandardInput = redirect,
            RedirectStandardOutput = redirect,
            RedirectStandardError = redirect,
        };
        ApplyOutputEncodingAndPaths(info, request, redirect);
        ConfigureEnvironment(info, request, getEnv);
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

    private static void ConfigureEnvironment(ProcessStartInfo info, HostProcessRequest request, Func<string, string?>? getEnv)
    {
        if (request.BaseEnvironment is not null)
        {
            info.Environment.Clear();
            foreach (var (name, value) in request.BaseEnvironment)
            {
                info.Environment[name] = value;
            }
        }

        LivePathEnvironmentRefresher.RefreshChildPath(info.Environment, getEnv);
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

        if (request.BaseEnvironment is not null)
        {
            foreach (var (name, value) in request.BaseEnvironment)
            {
                if (!ChildEnvironmentPolicy.IsNeverForwarded(name)
                    && Matches(request.Forward, name))
                {
                    info.Environment[name] = value;
                }
            }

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

    private static Func<string, string?>? CreateEnvironmentLookup(IReadOnlyDictionary<string, string>? baseEnvironment)
    {
        if (baseEnvironment is null)
        {
            return null;
        }

        return name =>
        {
            if (baseEnvironment.TryGetValue(name, out var direct))
            {
                return direct;
            }

            foreach (var (key, value) in baseEnvironment)
            {
                if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                {
                    return value;
                }
            }

            return null;
        };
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
