using System.Diagnostics;
using Hanzhad.DevTools;
using IntoChat.Provisioning.Http;
using Xunit;

namespace IntoChat.Tests.Unit.Security;

public sealed class Wave5DevContainerSecOpsFacts
{
    [Fact]
    public async Task AcquireWarmSlot_CompletesUnder500Ms_AndReusesReleasedSlot()
    {
        var ct = TestContext.Current.CancellationToken;
        var workspace = Path.Combine(Path.GetTempPath(), $"wave5-ws-{Guid.NewGuid():N}");
        var orchestrator = new WarmPoolDevContainerOrchestrator(TimeProvider.System, initialWarmSlots: 1);

        var sw = Stopwatch.StartNew();
        var firstSlot = await orchestrator.AcquireWarmSlotAsync(workspace, "main", ct);
        sw.Stop();

        Assert.False(string.IsNullOrWhiteSpace(firstSlot));
        Assert.True(sw.Elapsed < TimeSpan.FromMilliseconds(500), $"Expected < 500ms, got {sw.ElapsedMilliseconds}ms.");

        await orchestrator.ReleaseSlotAsync(firstSlot, ct);
        var reusedSlot = await orchestrator.AcquireWarmSlotAsync(workspace, "feature/test", ct);

        Assert.Equal(firstSlot, reusedSlot);
    }

    [Fact]
    public async Task ExecAsync_StripsSensitiveSecretsFromChildEnvironment()
    {
        var ct = TestContext.Current.CancellationToken;
        var workspace = CreateTempWorkspace();
        const string secretKey = "WAVE5_TEST_API_SECRET";
        const string safeKey = "WAVE5_TEST_SAFE_FLAG";

        Environment.SetEnvironmentVariable(secretKey, "top-secret-value-999");
        Environment.SetEnvironmentVariable(safeKey, "safe-visible-value");

        try
        {
            var orchestrator = new WarmPoolDevContainerOrchestrator(TimeProvider.System, initialWarmSlots: 1);
            var slotId = await orchestrator.AcquireWarmSlotAsync(workspace, null, ct);

            IReadOnlyList<string> command = OperatingSystem.IsWindows()
                ? ["cmd.exe", "/c", "set"]
                : ["/usr/bin/env"];

            var result = await orchestrator.ExecAsync(slotId, command, null, ct);

            Assert.Equal(0, result.ExitCode);
            Assert.Contains($"{safeKey}=safe-visible-value", result.Stdout, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secretKey, result.Stdout, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("top-secret-value-999", result.Stdout, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(secretKey, null);
            Environment.SetEnvironmentVariable(safeKey, null);
            CleanupDirectory(workspace);
        }
    }

    [Fact]
    public async Task ExecAsync_BlocksPathTraversalOutsideWorkspace()
    {
        var ct = TestContext.Current.CancellationToken;
        var workspace = CreateTempWorkspace();

        try
        {
            var orchestrator = new WarmPoolDevContainerOrchestrator(TimeProvider.System, initialWarmSlots: 1);
            var slotId = await orchestrator.AcquireWarmSlotAsync(workspace, null, ct);
            IReadOnlyList<string> command = OperatingSystem.IsWindows()
                ? ["cmd.exe", "/c", "echo", "ok"]
                : ["/bin/echo", "ok"];

            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => orchestrator.ExecAsync(slotId, command, "../outside", ct));

            var outsideAbsolute = Path.GetFullPath(Path.Combine(workspace, ".."));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => orchestrator.ExecAsync(slotId, command, outsideAbsolute, ct));
        }
        finally
        {
            CleanupDirectory(workspace);
        }
    }

    [Fact]
    public async Task SlotProxyAuthBridge_BlocksNonHttpsAndUnlistedSniHosts()
    {
        var ct = TestContext.Current.CancellationToken;
        var bridge = new SlotProxyAuthBridge(
            (key, _) => ValueTask.FromResult<string?>($"resolved-{key}"),
            ["api.github.com"]);

        using var plaintextRequest = new HttpRequestMessage(HttpMethod.Get, "http://api.github.com/user");
        await Assert.ThrowsAsync<InvalidOperationException>(() => bridge.ApplyAsync(plaintextRequest, ct).AsTask());

        using var unlistedHostRequest = new HttpRequestMessage(HttpMethod.Get, "https://unlisted.example.org/data");
        await Assert.ThrowsAsync<InvalidOperationException>(() => bridge.ApplyAsync(unlistedHostRequest, ct).AsTask());
    }

    private static string CreateTempWorkspace()
    {
        var path = Path.Combine(Path.GetTempPath(), $"wave5-secops-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void CleanupDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }
}
