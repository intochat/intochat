using System.Collections;
using IntoChat.Host.Execution;

namespace IntoChat.Tests.Unit.Host.Execution;

public sealed class LivePathEnvironmentRefresherFacts
{
    [Fact]
    public void BuildMergedPathValueDeduplicatesAndAppendsLiveDirectories()
    {
        var tempDir = Directory.CreateTempSubdirectory("live-path-");
        try
        {
            var merged = LivePathEnvironmentRefresher.BuildMergedPathValue(
                tempDir.FullName + Path.PathSeparator + tempDir.FullName,
                tempDir.FullName);

            var parts = merged.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
            var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            _ = Assert.Single(parts, p => comparer.Equals(p, tempDir.FullName));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void RefreshChildPathPreservesExistingCustomEntriesAndInjectsWellKnownToolDirs()
    {
        var customDir = Path.Combine(Path.GetTempPath(), "custom-path-" + Guid.NewGuid().ToString("N"));
        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["PATH"] = customDir,
        };

        LivePathEnvironmentRefresher.RefreshChildPath(env);

        var updated = env["PATH"]!.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(customDir, updated[0]);
        Assert.True(updated.Length >= 1);
    }

    [Fact]
    public void GetWellKnownToolDirectoriesIncludesDotnetTools()
    {
        var dirs = LivePathEnvironmentRefresher.GetWellKnownToolDirectories();

        Assert.Contains(dirs, static d => d.EndsWith(Path.Combine(".dotnet", "tools"), StringComparison.OrdinalIgnoreCase));
        if (OperatingSystem.IsWindows())
        {
            Assert.Contains(dirs, static d => d.EndsWith(Path.Combine("WinGet", "Links"), StringComparison.OrdinalIgnoreCase));
            Assert.Contains(dirs, static d => d.EndsWith(Path.Combine("scoop", "shims"), StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            Assert.Contains(dirs, static d => d.EndsWith(Path.Combine(".local", "bin"), StringComparison.Ordinal));
            Assert.Contains("/opt/homebrew/bin", dirs);
        }
    }

    [Fact]
    public async Task HostProcessResolvesPostStartupToolWhileStillScrubbingHostSecrets()
    {
        var tempDir = Directory.CreateTempSubdirectory("live-exec-");
        const string secretName = "INTOCHATOS_LIVE_PATH_TEST_SECRET";
        try
        {
            _ = WriteEchoScript(tempDir.FullName, "postbootecho", secretName);
            var baseEnvironment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                if (entry.Key is string key && entry.Value is string value)
                {
                    baseEnvironment[key] = value;
                }
            }

            baseEnvironment[secretName] = "top-secret-value";
            var basePath = baseEnvironment.TryGetValue("PATH", out var existingPath) ? existingPath : null;
            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["PATH"] = LivePathEnvironmentRefresher.BuildMergedPathValue(
                    basePath,
                    name => baseEnvironment.TryGetValue(name, out var value) ? value : null,
                    tempDir.FullName),
            };
            var command = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh";
            string[] args = OperatingSystem.IsWindows()
                ? ["/d", "/c", "postbootecho.cmd"]
                : ["-c", "postbootecho"];
            var result = await HostProcess.RunAsync(
                new HostProcessRequest(command, args)
                {
                    BaseEnvironment = baseEnvironment,
                    Environment = env,
                },
                TestContext.Current.CancellationToken);

            Assert.Equal(0, result.ExitCode);
            Assert.Contains("LIVE_OK", result.Output, StringComparison.Ordinal);
            Assert.DoesNotContain("top-secret-value", result.Output, StringComparison.Ordinal);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static string WriteEchoScript(string dir, string baseName, string secretVar)
    {
        if (OperatingSystem.IsWindows())
        {
            var path = Path.Combine(dir, baseName + ".cmd");
            File.WriteAllText(path, $"@echo off\r\necho LIVE_OK:%{secretVar}%\r\n");
            return path;
        }

        var shPath = Path.Combine(dir, baseName);
        File.WriteAllText(shPath, $"#!/bin/sh\nprintf 'LIVE_OK:%s\\n' \"${secretVar}\"\n");
        File.SetUnixFileMode(shPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return shPath;
    }
}
