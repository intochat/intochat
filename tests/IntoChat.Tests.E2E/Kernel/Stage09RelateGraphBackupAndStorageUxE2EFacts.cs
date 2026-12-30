using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Data;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Npgsql;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class Stage09RelateGraphBackupAndStorageUxE2EFacts
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;
    [Fact]
    public async Task LivePostgresAndRelateRlPersistGraphUnder1KbGrainBlobAndExportAesGcmBackupAcrossHardKillWithZeroOtlpErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);

        var pgPort = GetFreeTcpPort();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var pgContainer = $"intochat-e2e-s09-pg18-{suffix}";
        var cs = $"Host=127.0.0.1;Port={pgPort};Database=intochat_s09;Username=postgres;Password=intochat_s09_pw";
        using var durableHome = new TestHome();

        try
        {
            await RunDockerAsync(
                $"run --rm -d --name {pgContainer} -e POSTGRES_USER=postgres -e POSTGRES_PASSWORD=intochat_s09_pw -e POSTGRES_DB=intochat_s09 -p 127.0.0.1:{pgPort}:5432 postgres:18.6",
                ct);
            await WaitForPostgresReadyAsync(cs, ct);

            var extraConfig = new Dictionary<string, string?>
            {
                ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
                ["IntoChatOS:Storage:Provider"] = "postgres",
                ["IntoChatOS:Software:postgres:postgres:Enabled"] = "true",
                ["IntoChatOS:Software:postgres:postgres:ConnectionString"] = cs,
                ["IntoChatOS:Software:sqlite:sqlite:Enabled"] = "false",
                ["IntoChatOS:RelateStudio:AllowWrites"] = "true",
            };

            string? backupArchivePath = null;

            // 1. Boot Kernel #1, write to RelateDB .rl + Settings Storage backup + verify <1 KB grain state, then HARD KILL
            await using (var kernel1 = await KernelProcessHarness.StartAsync(
                new KernelProcessOptions
                {
                    Home = durableHome,
                    KeepHomeOnDispose = true,
                    DisableLocalOllamaProbe = true,
                    OtlpEndpoint = otlp.Endpoint,
                    ExtraConfiguration = extraConfig,
                },
                ct))
            {
                await using var mcp1 = await CreateMcpClientAsync(kernel1, ct);

                // Write a real node into RelateDB via IGraphDatabase and flush checkpoint
                var upsertResult = await CallToolAsync(mcp1, "neurons_call", new Dictionary<string, object?>
                {
                    ["contract"] = typeof(IGraphDatabase).FullName,
                    ["key"] = $"{kernel1.Scope}/default",
                    ["method"] = nameof(IGraphDatabase.UpsertNodeAsync),
                    ["arguments"] = JsonSerializer.Serialize(new
                    {
                        label = "Project",
                        keyProperty = "id",
                        keyValue = "stage09-relate-probe",
                        properties = new Dictionary<string, object?>
                        {
                            ["title"] = "Sovereign Relate Persistence",
                        },
                    }, Json),
                }, ct);
                Assert.Contains("stage09-relate-probe", upsertResult, StringComparison.Ordinal);

                _ = await CallToolAsync(mcp1, "neurons_call", new Dictionary<string, object?>
                {
                    ["contract"] = typeof(IGraphDatabase).FullName,
                    ["key"] = $"{kernel1.Scope}/default",
                    ["method"] = nameof(IGraphDatabase.FlushCheckpointAsync),
                    ["arguments"] = "{}",
                }, ct);

                var graphsDir = Path.Combine(durableHome.Path, "state", "graphs");
                Assert.True(Directory.Exists(graphsDir), $"Expected RelateDB graphs directory at '{graphsDir}'.");
                var rlEntries = Directory.EnumerateFileSystemEntries(graphsDir, "*.rl").ToArray();
                Assert.NotEmpty(rlEntries);

                // Navigate to Settings -> Storage & Studios ("files")
                await PostScreenActAsync(kernel1, "settings", ".", "settings.select-pane", """{"pane":"files"}""", ct);
                var storageView = await CallToolAsync(mcp1, "screen_read", new Dictionary<string, object?>
                {
                    ["appId"] = "settings",
                }, ct);
                Assert.Contains("PostgreSQL 18 + pgvector", storageView, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("meter:storage-brain-db", storageView, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("btn:export-encrypted-backup", storageView, StringComparison.OrdinalIgnoreCase);

                // Trigger AES-256-GCM sovereign backup
                await PostScreenActAsync(kernel1, "settings", ".", "settings.storage.export-backup", "{}", ct);

                // Poll until BackupExportWorker writes the encrypted .intochat-backup archive
                var backupsDir = Path.Combine(durableHome.Path, "backups");
                var deadline = DateTimeOffset.UtcNow.AddSeconds(20);
                while (DateTimeOffset.UtcNow < deadline)
                {
                    if (Directory.Exists(backupsDir))
                    {
                        backupArchivePath = Directory.EnumerateFiles(backupsDir, "*.intochat-backup").FirstOrDefault();
                        if (!string.IsNullOrWhiteSpace(backupArchivePath))
                        {
                            break;
                        }
                    }

                    await Task.Delay(250, ct);
                }

                Assert.False(string.IsNullOrWhiteSpace(backupArchivePath), "Expected BackupExportWorker to write an encrypted .intochat-backup archive.");

                // Verify archive decryption, pgAdmin action, and DataStudio SQLite import action
                await PostScreenActAsync(kernel1, "settings", ".", "settings.storage.restore-backup", "{}", ct);
                var verifiedView = await CallToolAsync(mcp1, "screen_read", new Dictionary<string, object?>
                {
                    ["appId"] = "settings",
                }, ct);
                Assert.Contains("Verified AES-256-GCM archive", verifiedView, StringComparison.OrdinalIgnoreCase);

                await PostScreenActAsync(kernel1, "settings", ".", "settings.storage.open-pgadmin", "{}", ct);
                await PostScreenActAsync(kernel1, "settings", ".", "settings.storage.import-sqlite", "{}", ct);

                // Verify deduplicated milestone notification arrived in INotificationsInbox
                using var notifResp = await kernel1.Client.GetAsync($"/brains/{kernel1.Scope}/notifications", ct);
                Assert.Equal(HttpStatusCode.OK, notifResp.StatusCode);
                var notifBody = await notifResp.Content.ReadAsStringAsync(ct);
                Assert.Contains("Encrypted Sovereign Backup Ready", notifBody, StringComparison.OrdinalIgnoreCase);

                await kernel1.KillAsync(ct);
            }

            // 2. Verify PostgreSQL 18 orleans_grain_state rows exist and RelateGraph grain payload is < 1024 bytes
            await using (var conn = new NpgsqlConnection(cs))
            {
                await conn.OpenAsync(ct);
                await using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM orleans_grain_state";
                    var rowCount = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
                    Assert.True(rowCount > 0, "Expected persisted Orleans state rows in PostgreSQL 18.");
                }

                await using var graphCmd = conn.CreateCommand();
                graphCmd.CommandText = """
                    SELECT grain_type, grain_id, octet_length(payload)
                    FROM orleans_grain_state
                    WHERE grain_id LIKE 'data.graph/%'
                    """;
                var graphRows = 0;
                await using var reader = await graphCmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    graphRows++;
                    var grainType = reader.GetString(0);
                    var grainId = reader.GetString(1);
                    var payloadBytes = reader.GetInt64(2);
                    Assert.True(
                        payloadBytes < 1024,
                        $"Expected RelateGraph grain '{grainType}/{grainId}' payload < 1024 bytes, got {payloadBytes}.");
                }

                Assert.True(graphRows > 0, "Expected at least one RelateGraph (data.graph) row in orleans_grain_state.");
            }

            // 3. Restart Kernel #2 on same TestHome + PostgreSQL 18 and verify Relate .rl + Storage UX persistence + 0 OTLP errors
            await using (var kernel2 = await KernelProcessHarness.StartAsync(
                new KernelProcessOptions
                {
                    Home = durableHome,
                    KeepHomeOnDispose = false,
                    DisableLocalOllamaProbe = true,
                    OtlpEndpoint = otlp.Endpoint,
                    ExtraConfiguration = extraConfig,
                },
                ct))
            {
                await using var mcp2 = await CreateMcpClientAsync(kernel2, ct);

                var queryResult = await CallToolAsync(mcp2, "neurons_call", new Dictionary<string, object?>
                {
                    ["contract"] = typeof(IGraphDatabase).FullName,
                    ["key"] = $"{kernel2.Scope}/default",
                    ["method"] = nameof(IGraphDatabase.QueryReadAsync),
                    ["arguments"] = JsonSerializer.Serialize(new
                    {
                        cypher = "MATCH (n:Project) RETURN n.id AS id",
                        maxRows = 10,
                    }, Json),
                }, ct);
                Assert.Contains("stage09-relate-probe", queryResult, StringComparison.Ordinal);

                var persistedView = await CallToolAsync(mcp2, "screen_read", new Dictionary<string, object?>
                {
                    ["appId"] = "settings",
                }, ct);
                Assert.Contains("Storage & Sovereign Custody", persistedView, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("PostgreSQL 18 + pgvector", persistedView, StringComparison.OrdinalIgnoreCase);

                kernel2.AssertZeroConsoleErrors();
            }

            otlp.AssertZeroErrors(includeClientSpans: false);
        }
        finally
        {
            await TryStopDockerContainerAsync(pgContainer);
        }
    }

    [Fact]
    public async Task WindowsDesktopCapturesStage09WarmPaperAndWarmInkStorageScreenshots()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows desktop screenshot E2E test requires Windows.");
            throw new PlatformNotSupportedException("Windows desktop screenshot E2E test requires Windows.");
        }

        var ct = TestContext.Current.CancellationToken;
        var envDir = Environment.GetEnvironmentVariable("INTOCHAT_E2E_SCREENSHOT_DIR");
        var isTemp = string.IsNullOrWhiteSpace(envDir);
        var screenshotDir = isTemp
            ? Path.Combine(Path.GetTempPath(), "intochat-stage09-" + Guid.NewGuid().ToString("N")[..8])
            : envDir!;
        Directory.CreateDirectory(screenshotDir);

        try
        {
            await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
            await using var kernel = await KernelProcessHarness.StartAsync(
                new KernelProcessOptions
                {
                    DisableLocalOllamaProbe = true,
                    OtlpEndpoint = otlp.Endpoint,
                    ExtraConfiguration = new Dictionary<string, string?>
                    {
                        ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
                        ["IntoChatOS:Storage:UseInMemory"] = "true",
                        ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
                    },
                },
                ct);

            var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
            await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
            otlp.Reset();

            await using var desktop = new WindowsDesktopShellHarness();

            foreach (var mode in new[] { "light", "dark" })
            {
                await PostScreenActAsync(kernel, "settings", ".", "settings.select-pane", """{"pane":"appearance"}""", ct);
                await PostScreenActAsync(kernel, "settings", "appearance", "settings.appearance.set-theme", $$"""{"value":"{{mode}}"}""", ct);
                await PostScreenActAsync(kernel, "settings", ".", "settings.select-pane", """{"pane":"files"}""", ct);

                var proc = desktop.StartWindow(exePath, kernel, windowApp: "settings");
                var shot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    proc,
                    Path.Combine(screenshotDir, $"win-stage09-storage-{mode}.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(shot.Width >= 400 && shot.Height >= 300 && shot.DistinctColors > 8);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
            otlp.AssertZeroErrors(kernel.ReadDiagnostics(), includeClientSpans: false);
            kernel.AssertZeroConsoleErrors();
        }
        finally
        {
            if (isTemp && Directory.Exists(screenshotDir))
            {
                try { Directory.Delete(screenshotDir, recursive: true); } catch (IOException) { }
            }
        }
    }

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task RunDockerAsync(string args, CancellationToken ct)
    {
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = "docker",
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException("Failed to start docker CLI.");

        var stderr = await proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"docker {args} failed ({proc.ExitCode}): {stderr}");
        }
    }

    private static async Task TryStopDockerContainerAsync(string name)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "docker",
                Arguments = $"rm -f {name}",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            if (proc is not null)
            {
                await proc.WaitForExitAsync();
            }
        }
        catch (System.ComponentModel.Win32Exception) { }
        catch (InvalidOperationException) { }
    }

    private static async Task WaitForPostgresReadyAsync(string connectionString, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(45);
        Exception? lastError = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                await using var conn = new NpgsqlConnection(connectionString);
                await conn.OpenAsync(ct);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT 1";
                _ = await cmd.ExecuteScalarAsync(ct);
                return;
            }
            catch (NpgsqlException ex) { lastError = ex; await Task.Delay(500, ct); }
            catch (SocketException ex) { lastError = ex; await Task.Delay(500, ct); }
            catch (IOException ex) { lastError = ex; await Task.Delay(500, ct); }
        }

        throw new TimeoutException($"PostgreSQL 18 container did not become ready in time: {lastError?.Message}", lastError);
    }

    private static Task<McpClient> CreateMcpClientAsync(KernelProcessHarness kernel, CancellationToken ct)
        => McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(kernel.BaseAddress, $"/brains/{kernel.Scope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, kernel.Client, ownsHttpClient: false),
            cancellationToken: ct);

    private static async Task<string> CallToolAsync(
        McpClient client,
        string name,
        IReadOnlyDictionary<string, object?> args,
        CancellationToken ct)
    {
        var result = await client.CallToolAsync(name, args, cancellationToken: ct);
        var text = string.Join(
            Environment.NewLine,
            result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{name}' returned error: {text}");
        return text;
    }

    private static async Task PostScreenActAsync(
        KernelProcessHarness kernel,
        string appId,
        string target,
        string signal,
        string argsJson,
        CancellationToken ct)
    {
        var payload = $$"""{"neuron":"{{kernel.Scope}}/apps/{{appId}}","target":"{{target}}","signal":"{{signal}}","args":{{argsJson}}}""";
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/brains/{kernel.Scope}/act")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        using var resp = await kernel.Client.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        Assert.True(resp.IsSuccessStatusCode, $"Screen act '{signal}' on '{appId}' failed with HTTP {(int)resp.StatusCode}: {body}");
    }
}
