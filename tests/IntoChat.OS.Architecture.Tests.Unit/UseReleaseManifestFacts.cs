using System.Diagnostics;

namespace IntoChat.OS.Architecture.Tests.Unit;

// deploy/use-release-manifest.sh writes release digests into the test stack config. It accepts only the expected
// repository per key with @sha256: and 64 lowercase hex characters, rejects everything else before writing, and
// refuses every stack file other than Pulumi.test.yaml.
public sealed class UseReleaseManifestFacts
{
    private static readonly string Digest = new('a', 64);

    [Fact]
    public async Task AValidManifestWritesExactlyItsThreeDigests()
    {
        using var scratch = new Scratch();
        var manifest = Manifest(Image("os"), Image("sandbox"), Image("devslot"));

        var (exitCode, _, stderr) = await scratch.RunAsync(manifest, "Pulumi.test.yaml");

        Assert.True(exitCode == 0, stderr);
        var expected = scratch.Original
            .Replace("\"acrintochattest.azurecr.io/os:latest\"", $"\"{Image("os")}\"", StringComparison.Ordinal)
            .Replace("\"acrintochattest.azurecr.io/sandbox:latest\"", $"\"{Image("sandbox")}\"", StringComparison.Ordinal)
            .Replace("\"acrintochattest.azurecr.io/devslot:latest\"", $"\"{Image("devslot")}\"", StringComparison.Ordinal);
        Assert.Equal(expected, scratch.StackConfig);
    }

    public static TheoryData<string, string, string> RejectedManifests => new()
    {
        { "another key's repository", Manifest(Image("sandbox"), Image("sandbox"), Image("devslot")), "osImage" },
        { "a tag", Manifest("acrintochattest.azurecr.io/os:latest", Image("sandbox"), Image("devslot")), "osImage" },
        { "another registry", Manifest(Image("os").Replace("acrintochattest", "acrevil", StringComparison.Ordinal), Image("sandbox"), Image("devslot")), "osImage" },
        { "uppercase hex", Manifest(Image("os"), $"acrintochattest.azurecr.io/sandbox@sha256:{new string('A', 64)}", Image("devslot")), "sandboxImage" },
        { "63 hex characters", Manifest(Image("os"), Image("sandbox"), $"acrintochattest.azurecr.io/devslot@sha256:{new string('a', 63)}"), "devSlotImage" },
        { "65 hex characters", Manifest(Image("os"), Image("sandbox"), $"acrintochattest.azurecr.io/devslot@sha256:{new string('a', 65)}"), "devSlotImage" },
        { "a pipe", Manifest(Image("os") + "|x", Image("sandbox"), Image("devslot")), "osImage" },
        { "an ampersand", Manifest(Image("os") + "&", Image("sandbox"), Image("devslot")), "osImage" },
        { "a quote", Manifest(Image("os") + "\\\"\\n  intochat-os:evil: \\\"x", Image("sandbox"), Image("devslot")), "osImage" },
        { "a second line", Manifest(Image("os") + "\\n" + Image("os"), Image("sandbox"), Image("devslot")), "osImage" },
        { "a missing key", """{ "osImage": "IMAGE_OS", "sandboxImage": "IMAGE_SANDBOX" }""".Replace("IMAGE_OS", Image("os"), StringComparison.Ordinal).Replace("IMAGE_SANDBOX", Image("sandbox"), StringComparison.Ordinal), "devSlotImage" },
        { "a number", Manifest(Image("os"), Image("sandbox"), Image("devslot")).Replace($"\"{Image("devslot")}\"", "42", StringComparison.Ordinal), "devSlotImage" },
    };

    [Theory]
    [MemberData(nameof(RejectedManifests))]
    public async Task AnyOtherValueIsRejectedAndTheStackConfigStaysUnchanged(string reason, string manifest, string field)
    {
        using var scratch = new Scratch();

        var (exitCode, _, stderr) = await scratch.RunAsync(manifest, "Pulumi.test.yaml");

        Assert.True(exitCode != 0, $"a manifest with {reason} must be rejected");
        Assert.Contains(field, stderr, StringComparison.Ordinal);
        Assert.Equal(scratch.Original, scratch.StackConfig);
    }

    [Fact]
    public async Task OnlyTheTestStackConfigIsWritten()
    {
        using var scratch = new Scratch();

        var (exitCode, _, stderr) = await scratch.RunAsync(Manifest(Image("os"), Image("sandbox"), Image("devslot")), "Pulumi.other.yaml");

        Assert.NotEqual(0, exitCode);
        Assert.Contains("only the test stack config", stderr, StringComparison.Ordinal);
    }

    private static string Image(string repository) => $"acrintochattest.azurecr.io/{repository}@sha256:{Digest}";

    // Values are spliced in raw, so a test can put JSON escapes (\n, \") into a value.
    private static string Manifest(string os, string sandbox, string devSlot)
        => $$"""{ "version": "1.0.0", "osImage": "{{os}}", "sandboxImage": "{{sandbox}}", "devSlotImage": "{{devSlot}}" }""";

    private sealed class Scratch : IDisposable
    {
        private readonly string directory = Directory.CreateTempSubdirectory("use-release-manifest-").FullName;

        public string Original { get; } = File.ReadAllText(Path.Combine(Repository.Root, "deploy", "Pulumi.test.yaml"));

        public string StackConfig => File.ReadAllText(Path.Combine(directory, "Pulumi.test.yaml"));

        public async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(string manifest, string stackFileName)
        {
            File.WriteAllText(Path.Combine(directory, "Pulumi.test.yaml"), Original);
            if (stackFileName != "Pulumi.test.yaml")
            {
                File.WriteAllText(Path.Combine(directory, stackFileName), Original);
            }
            var manifestPath = Path.Combine(directory, "release-manifest.json");
            File.WriteAllText(manifestPath, manifest);

            var startInfo = new ProcessStartInfo(Shell())
            {
                WorkingDirectory = directory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add(Path.Combine(Repository.Root, "deploy", "use-release-manifest.sh"));
            startInfo.ArgumentList.Add(manifestPath);
            startInfo.ArgumentList.Add(Path.Combine(directory, stackFileName));

            using var process = Process.Start(startInfo);
            Assert.NotNull(process);
            var ct = TestContext.Current.CancellationToken;
            var stdout = process.StandardOutput.ReadToEndAsync(ct);
            var stderr = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            return (process.ExitCode, await stdout, await stderr);
        }

        public void Dispose() => Directory.Delete(directory, recursive: true);

        // /bin/sh on Linux and macOS; Git for Windows' sh.exe on a Windows developer machine.
        private static string Shell()
        {
            if (!OperatingSystem.IsWindows())
            {
                return "/bin/sh";
            }
            var candidates = (Environment.GetEnvironmentVariable("PATH") ?? "")
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Select(dir => Path.Combine(dir, "sh.exe"))
                .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "sh.exe"));
            var shell = candidates.FirstOrDefault(File.Exists);
            Assert.SkipWhen(shell is null, "No sh.exe (Git for Windows) found; this fact runs on every Linux CI run.");
            return shell!;
        }
    }
}
