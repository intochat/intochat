using System.Net;
using System.Text;
using System.Text.Json;
using IntoChat.Client;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Tests.Support;

namespace IntoChat.Tests.E2E.Kernel;

/// <summary>A real kernel whose only home setting is INTOCHAT_HOME, run in a user profile of its own.</summary>
public sealed class OneHomeFolderE2EFacts
{
    private static readonly Dictionary<string, string?> MemoryStorage = new()
    {
        // The chat and grain database part joins this test when the grain database lives in the home.
        ["IntoChatOS:Storage:UseInMemory"] = "true",
        ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
    };

    [Fact]
    public async Task WithOnlyTheLauncherVariableEverythingIsStoredUnderThatHome()
    {
        var ct = TestContext.Current.CancellationToken;
        using var home = new TestHome("intochat-one-home-");
        using var profile = new TestHome("intochat-one-home-profile-");

        await using (var kernel = await StartAsync(home, home.Path, profile, ct))
        {
            await StoreSecretAsync(kernel, ct);
            await StoreMemoryAsync(kernel, ct);
            await StoreGraphNodeAsync(kernel, ct);
            await StoreBlobAsync(kernel, profile, ct);
            await ExportBackupAsync(kernel, ct);

            AssertHoldsFiles(home.Path, "state", "vault-*.json");
            AssertHoldsFiles(Path.Combine(home.Path, "state", "cas"), ".", "*");
            AssertHoldsFiles(Path.Combine(home.Path, "state", "graphs"), ".", "*");
            await AssertEventuallyHoldsFileAsync(Path.Combine(home.Path, "backups"), "*.intochat-backup", ct);
        }

        Assert.False(Directory.Exists(SovereignHome.DefaultPath(profile.Path)), "The default home was written to.");
    }

    [Fact]
    public async Task AnAmnesicHomeWritesNothingOutsideItsRamRoot()
    {
        const string token = SovereignHome.AmnesicToken;
        if (Directory.Exists("/run/intochat"))
        {
            Assert.Skip("This machine has a RAM root outside the temporary folder.");
        }

        var ct = TestContext.Current.CancellationToken;
        using var launcher = new TestHome("intochat-amnesic-launcher-");
        using var profile = new TestHome("intochat-amnesic-profile-");
        var temporary = Directory.CreateDirectory(Path.Combine(profile.Path, "tmp")).FullName;
        var ramRoot = Path.Combine(temporary, "intochat-amnesic-ram");

        string workingDirectory;
        await using (var kernel = await StartAsync(launcher, token, profile, ct, temporary))
        {
            workingDirectory = Path.GetDirectoryName(Environment.GetEnvironmentVariable("INTOCHATOS__AOT_KERNEL_BINARY")) ?? AppContext.BaseDirectory;
            await StoreSecretAsync(kernel, ct);
            await StoreBlobAsync(kernel, profile, ct);

            AssertHoldsFiles(Path.Combine(ramRoot, "state", "cas"), ".", "*");
        }

        var written = Directory.GetFileSystemEntries(profile.Path, "*", SearchOption.AllDirectories);
        Assert.DoesNotContain(written, static path => Path.GetFileName(path).StartsWith("vault-", StringComparison.Ordinal));
        Assert.DoesNotContain(written, static path => Path.GetFileName(path) == "presence");
        Assert.DoesNotContain(written, path => Path.GetFileName(path).Contains(token.Trim(':'), StringComparison.Ordinal) && path != ramRoot);
        Assert.False(Path.Exists(Path.Combine(workingDirectory, token)), "The token became a folder name.");
        Assert.False(Directory.Exists(SovereignHome.DefaultPath(profile.Path)), "The default home was written to.");
    }

    private static Task<KernelProcessHarness> StartAsync(
        TestHome home, string launcherHome, TestHome profile, CancellationToken ct, string? temporary = null)
    {
        var environment = new Dictionary<string, string?>
        {
            ["IntoChatOS__Home"] = null,
            [SovereignHome.LauncherVariable] = launcherHome,
            ["HOME"] = profile.Path,
            ["USERPROFILE"] = profile.Path,
        };
        if (temporary is not null)
        {
            environment["TMPDIR"] = temporary;
            environment["TMP"] = temporary;
            environment["TEMP"] = temporary;
        }

        return KernelProcessHarness.StartAsync(
            new KernelProcessOptions { Home = home, ExtraConfiguration = MemoryStorage, ExtraEnvironment = environment },
            ct);
    }

    private static async Task StoreSecretAsync(KernelProcessHarness kernel, CancellationToken ct)
    {
        using var content = Json("""{"name":"provider:openai","label":"openai","value":"sk-one-home-1234"}""");
        using var response = await kernel.Client.PutAsync($"/brains/{kernel.Scope}/secrets/provider:openai", content, ct);
        await AssertOkAsync(response, ct);
    }

    private static Task StoreMemoryAsync(KernelProcessHarness kernel, CancellationToken ct)
        => CallAsync(kernel, typeof(IMemory), IMemory.DefaultKey, nameof(IMemory.RememberPreferenceAsync),
            new { key = "tea", title = "Tea", value = "Green tea in the morning" }, ct);

    private static Task StoreGraphNodeAsync(KernelProcessHarness kernel, CancellationToken ct)
        => CallAsync(kernel, typeof(IGraphDatabase), "default", nameof(IGraphDatabase.MutateAsync),
            new { cypher = "CREATE (n:Note {title: 'One home'})" }, ct);

    private static async Task CallAsync(KernelProcessHarness kernel, Type contract, string key, string method, object arguments, CancellationToken ct)
    {
        using var edge = new NeuronsEdge(kernel.BaseAddress, kernel.Scope, new CliProof(CliProofKind.Presence, kernel.PresenceToken), app: null);
        _ = await edge.Call(contract.FullName!, $"{kernel.Scope}/{key}", method, JsonSerializer.SerializeToUtf8Bytes(arguments), ct);
    }

    private static async Task StoreBlobAsync(KernelProcessHarness kernel, TestHome profile, CancellationToken ct)
    {
        // Downloads is the folder a person's apps may write without asking.
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(profile.Path, "Downloads")).FullName, "one-home.figcraft");
        using var content = new ByteArrayContent("one home folder"u8.ToArray());
        using var response = await kernel.Client.PutAsync(
            $"/api/artcraft/leased-file?studio=figcraft&brain={kernel.Scope}&path={Uri.EscapeDataString(file)}", content, ct);
        await AssertOkAsync(response, ct);
    }

    private static async Task ExportBackupAsync(KernelProcessHarness kernel, CancellationToken ct)
    {
        using var content = Json(
            $$"""{"neuron":"{{kernel.Scope}}/apps/settings","target":".","signal":"settings.storage.export-backup","args":{ } }""");
        using var response = await kernel.Client.PostAsync($"/brains/{kernel.Scope}/act", content, ct);
        await AssertOkAsync(response, ct);
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static async Task AssertOkAsync(HttpResponseMessage response, CancellationToken ct)
        => Assert.True(
            response.StatusCode is HttpStatusCode.OK or HttpStatusCode.NoContent or HttpStatusCode.Accepted,
            $"{response.RequestMessage?.RequestUri} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(ct)}");

    private static void AssertHoldsFiles(string root, string folder, string pattern)
    {
        var path = Path.Combine(root, folder);
        Assert.True(
            Directory.Exists(path) && Directory.EnumerateFiles(path, pattern, SearchOption.AllDirectories).Any(),
            $"No {pattern} under {path}.");
    }

    private static async Task AssertEventuallyHoldsFileAsync(string folder, string pattern, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 80; attempt++)
        {
            if (Directory.Exists(folder) && Directory.EnumerateFiles(folder, pattern).Any()) { return; }
            await Task.Delay(TimeSpan.FromMilliseconds(250), ct);
        }

        Assert.Fail($"No {pattern} appeared in {folder}.");
    }
}
