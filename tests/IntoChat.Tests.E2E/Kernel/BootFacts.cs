using System.Diagnostics;
using System.Net;
using System.Text.Json;
using IntoChat.Client;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Tests.Support;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class BootFacts
{
    [Fact]
    public async Task TheKernelIsReadyUnderTheBudget()
    {
        var ct = TestContext.Current.CancellationToken;
        string homePath;
        int processId;
        await using (var kernel = await KernelProcessHarness.StartAsync(new KernelProcessOptions(), ct))
        {
            homePath = kernel.Home.Path;
            processId = kernel.ProcessId;
            Assert.True(processId > 0);
            Assert.False(kernel.HasExited);
            Assert.True(kernel.StartupDuration < TimeSpan.FromSeconds(30), $"Headless kernel cold boot took {kernel.StartupDuration.TotalSeconds:F2}s, exceeding 30s budget.\n{kernel.ReadDiagnostics()}");
            using var ready = await kernel.Client.GetAsync("/ready", ct);
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
            using var health = await kernel.Client.GetAsync("/health", ct);
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
            using var apps = await kernel.Client.GetAsync($"/brains/{kernel.Scope}/apps", ct);
            Assert.Equal(HttpStatusCode.OK, apps.StatusCode);
            using var unproved = kernel.CreateClient(withPresence: false);
            using var denied = await unproved.GetAsync($"/brains/{kernel.Scope}/apps", ct);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        }

        Assert.True(IsProcessExited(processId), $"Kernel child process {processId} lingered after dispose.");
        Assert.False(Directory.Exists(homePath), $"Test home '{homePath}' lingered after dispose.");
    }

    [Fact]
    public async Task TheChatAndTheKeySurviveAKernelKill()
    {
        var ct = TestContext.Current.CancellationToken;
        using var home = new TestHome("intochat-kill-");
        await using var ollama = CreateKillSurvivalOllama();
        var (firstPid, sealedBefore, unsealedBefore) = await RunPreKillPhaseAsync(home, ollama, ct);

        Assert.True(File.Exists(home.MasterKeyPath));
        Assert.Equal(sealedBefore, await File.ReadAllBytesAsync(home.MasterKeyPath, ct));
        Assert.Equal(unsealedBefore, home.ReadSealedMasterKey());

        await using var kernel2 = await StartKillTestKernelAsync(home, ollama, ct);
        Assert.NotEqual(firstPid, kernel2.ProcessId);
        Assert.Equal(sealedBefore, await File.ReadAllBytesAsync(home.MasterKeyPath, ct));
        Assert.Equal(unsealedBefore, home.ReadSealedMasterKey());
        await AssertSecretEntryAsync(kernel2.Client, kernel2.Scope, "provider:openai", "9876", "sk-live-survive-9876", ct);
        await VerifyPostKillChatAsync(kernel2, ollama, ct);
    }

    private static ScriptedOllama CreateKillSurvivalOllama()
    {
        var ollama = ScriptedOllama.Start();
        ollama.Respond(request =>
            request.Messages.LastOrDefault(static m => string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase))?.Content switch
            {
                { } said when said.Contains("before the crash", StringComparison.Ordinal) => new ScriptedOllamaOutcome.Reply("Second turn after kernel kill!", ollama.Models[0]),
                { } said when said.Contains("ORBIT-7", StringComparison.Ordinal) => new ScriptedOllamaOutcome.Reply("First kernel turn survived.", ollama.Models[0]),
                _ => new ScriptedOllamaOutcome.Reply("ok"),
            });
        return ollama;
    }

    private static async Task<(int FirstPid, byte[] SealedKey, string UnsealedKey)> RunPreKillPhaseAsync(TestHome home, ScriptedOllama ollama, CancellationToken ct)
    {
        await using var kernel1 = await StartKillTestKernelAsync(home, ollama, ct);
        var firstPid = kernel1.ProcessId;
        Assert.True(File.Exists(home.MasterKeyPath));
        var sealedKey = await File.ReadAllBytesAsync(home.MasterKeyPath, ct);
        var unsealedKey = home.ReadSealedMasterKey();
        using var putEntry = await kernel1.Client.PutAsJsonAsync($"/brains/{kernel1.Scope}/secrets/provider:openai", new { name = "provider:openai", label = "openai", value = "sk-live-survive-9876" }, ct);
        Assert.True(putEntry.IsSuccessStatusCode, $"PUT secret entry failed with {(int)putEntry.StatusCode}: {await putEntry.Content.ReadAsStringAsync(ct)}");
        await AssertSecretEntryAsync(kernel1.Client, kernel1.Scope, "provider:openai", "9876", "sk-live-survive-9876", ct);
        using (var chat1 = ConnectChat(kernel1))
        {
            await SendChatPromptAsync(chat1, kernel1.Scope, ollama.Models[0], "Remember our launch code ORBIT-7.", ct);
            await WaitForChatThreadTextAsync(chat1, kernel1.Scope, "Remember our launch code ORBIT-7.", ct);
            await WaitForChatThreadTextAsync(chat1, kernel1.Scope, "First kernel turn survived.", ct);
        }

        Assert.True(File.Exists(home.MasterKeyPath), $"Expected sealed master key at '{home.MasterKeyPath}'.");
        var hasSqlite = File.Exists(Path.Combine(home.Path, "state", "orleans.db"));
        var hasPostgres = Directory.Exists(Path.Combine(home.Path, "postgres", "data"));
        Assert.True(hasSqlite || hasPostgres, $"Expected durable SQLite DB or Postgres data directory under '{home.Path}'.");
        await kernel1.KillAsync(ct);
        Assert.True(kernel1.HasExited);
        Assert.True(IsProcessExited(firstPid), $"Killed kernel process {firstPid} is still alive.");
        return (firstPid, sealedKey, unsealedKey);
    }

    private static async Task VerifyPostKillChatAsync(KernelProcessHarness kernel2, ScriptedOllama ollama, CancellationToken ct)
    {
        using (var chat2 = ConnectChat(kernel2))
        {
            await WaitForChatThreadTextAsync(chat2, kernel2.Scope, "Remember our launch code ORBIT-7.", ct);
            await WaitForChatThreadTextAsync(chat2, kernel2.Scope, "First kernel turn survived.", ct);
            await SendChatPromptAsync(chat2, kernel2.Scope, ollama.Models[0], "What launch code did I give you before the crash?", ct);
            await WaitForChatThreadTextAsync(chat2, kernel2.Scope, "Second turn after kernel kill!", ct);
        }

        Assert.True(ollama.ChatRequests.Count >= 2, $"Expected at least 2 Ollama chat turns, observed {ollama.ChatRequests.Count}.");
        var followUp = ollama.ChatRequests.Last(static r => r.HasMessageContaining("user", "before the crash"));
        Assert.True(followUp.HasMessageContaining("user", "ORBIT-7") || followUp.HasMessageContaining("assistant", "First kernel turn survived."), $"Expected second turn sent to Ollama after Process.Kill to carry pre-kill history. Raw JSON:\n{followUp.RawJson}");
    }

    private static Task<KernelProcessHarness> StartKillTestKernelAsync(TestHome home, ScriptedOllama ollama, CancellationToken ct)
        => KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = home,
                KeepHomeOnDispose = true,
                OllamaEndpoint = ollama.BaseAddress,
                DefaultModel = ollama.Models[0],
                ExtraConfiguration = new Dictionary<string, string?>
                {
                    ["IntoChatOS:Storage:Provider"] = "sqlite",
                    ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
                },
            },
            ct);

    private static async Task AssertSecretEntryAsync(HttpClient client, string scope, string entryName, string expectedTail, string rawSecret, CancellationToken ct)
    {
        using var response = await client.GetAsync($"/brains/{scope}/secrets", ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(rawSecret, body, StringComparison.Ordinal);

        using var doc = JsonDocument.Parse(body);
        var entry = doc.RootElement.EnumerateArray().FirstOrDefault(item => string.Equals(item.GetProperty("name").GetString(), entryName, StringComparison.Ordinal));
        Assert.Equal(JsonValueKind.Object, entry.ValueKind);
        Assert.Equal(expectedTail, entry.GetProperty("tail").GetString());
    }

    private static NeuronsEdge ConnectChat(KernelProcessHarness kernel)
        => new(kernel.BaseAddress, kernel.Scope, new CliProof(CliProofKind.Presence, kernel.PresenceToken), app: null);

    private static async Task SendChatPromptAsync(NeuronsEdge edge, string scope, string ollamaModel, string prompt, CancellationToken ct)
    {
        var modelArgs = JsonSerializer.SerializeToUtf8Bytes(new { explicitModel = $"ollama/{ollamaModel}" });
        _ = await edge.Call(
            typeof(IntoChat.Software.Chat.Contracts.IConversation).FullName!,
            $"{scope}/main",
            nameof(IntoChat.Software.Chat.Contracts.IConversation.SetExplicitModelAsync),
            modelArgs,
            ct);

        var args = JsonSerializer.SerializeToUtf8Bytes(new { command = new { text = prompt } });
        _ = await edge.Call(
            typeof(IntoChat.Software.Chat.Contracts.IConversation).FullName!,
            $"{scope}/main",
            nameof(IntoChat.Software.Chat.Contracts.IConversation.PostUserMessageAsync),
            args,
            ct);
    }

    private static async Task WaitForChatThreadTextAsync(NeuronsEdge edge, string scope, string expectedText, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        var args = JsonSerializer.SerializeToUtf8Bytes(new { sinceRevision = 0L });
        var lastSnapshot = string.Empty;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var bytes = await edge.Call(
                typeof(IntoChat.Software.Chat.Contracts.IConversation).FullName!,
                $"{scope}/main",
                nameof(IntoChat.Software.Chat.Contracts.IConversation.ReadPageAsync),
                args,
                ct);
            lastSnapshot = System.Text.Encoding.UTF8.GetString(bytes);
            if (lastSnapshot.Contains(expectedText, StringComparison.Ordinal))
            {
                using var doc = JsonDocument.Parse(lastSnapshot);
                var root = doc.RootElement;
                var runActive = root.TryGetProperty("activeRunId", out var runIdProp)
                    && runIdProp.ValueKind == JsonValueKind.String
                    && !string.IsNullOrEmpty(runIdProp.GetString());
                if (!runActive && root.TryGetProperty("messages", out var messages) && messages.ValueKind == JsonValueKind.Array)
                {
                    foreach (var msg in messages.EnumerateArray())
                    {
                        if (msg.TryGetProperty("text", out var textProp)
                            && textProp.ValueKind == JsonValueKind.String
                            && textProp.GetString()?.Contains(expectedText, StringComparison.Ordinal) == true)
                        {
                            return;
                        }
                    }
                }
            }
            await Task.Delay(100, ct);
        }

        throw new TimeoutException($"Expected text '{expectedText}' did not appear in chat thread 'main' within 30s. Last snapshot:\n{lastSnapshot}");
    }

    private static bool IsProcessExited(int processId)
    {
        try { using var process = Process.GetProcessById(processId); return process.HasExited; }
        catch (ArgumentException) { return true; }
        catch (InvalidOperationException) { return true; }
    }
}
