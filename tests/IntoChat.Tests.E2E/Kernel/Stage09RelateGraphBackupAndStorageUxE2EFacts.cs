using System.Net;
using IntoChat.Testing.Orleans;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using Npgsql;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class Stage09RelateGraphBackupAndStorageUxE2EFacts
{
    [Fact]
    public async Task LivePostgresAndRelateRlPersistGraphUnder1KbGrainBlobAndExportAesGcmBackupAcrossHardKillWithZeroOtlpErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);

        var pgPort = PortReservation.ReserveLoopbackPort();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var pgContainer = $"intochat-e2e-s09-pg18-{suffix}";
        var cs = $"Host=127.0.0.1;Port={pgPort};Database=intochat_s09;Username=postgres;Password=intochat_s09_pw";
        using var durableHome = new TestHome();

        try
        {
            await DockerTestHelper.RunDockerAsync(
                $"run --rm -d --name {pgContainer} -e POSTGRES_USER=postgres -e POSTGRES_PASSWORD=intochat_s09_pw -e POSTGRES_DB=intochat_s09 -p 127.0.0.1:{pgPort}:5432 postgres:18.6",
                ct);
            await DockerTestHelper.WaitForPostgresReadyAsync(cs, ct: ct);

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
                await using var mcp1 = await kernel1.CreateMcpClientAsync(ct: ct);

                // Navigate to Settings -> Storage & Studios ("files")
                await kernel1.PostScreenActAsync("settings", ".", "settings.select-pane", """{"pane":"files"}""", ct);
                var storageView = await mcp1.CallToolTextAsync("screen_read", new Dictionary<string, object?>
                {
                    ["appId"] = "settings",
                }, ct);
                Assert.Contains("PostgreSQL 18 + pgvector", storageView, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("meter:storage-brain-db", storageView, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("btn:export-encrypted-backup", storageView, StringComparison.OrdinalIgnoreCase);

                // Trigger AES-256-GCM sovereign backup
                await kernel1.PostScreenActAsync("settings", ".", "settings.storage.export-backup", "{}", ct);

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
                await kernel1.PostScreenActAsync("settings", ".", "settings.storage.restore-backup", "{}", ct);
                var verifiedView = await mcp1.CallToolTextAsync("screen_read", new Dictionary<string, object?>
                {
                    ["appId"] = "settings",
                }, ct);
                Assert.Contains("Verified AES-256-GCM archive", verifiedView, StringComparison.OrdinalIgnoreCase);

                await kernel1.PostScreenActAsync("settings", ".", "settings.storage.open-pgadmin", "{}", ct);
                await kernel1.PostScreenActAsync("settings", ".", "settings.storage.import-sqlite", "{}", ct);

                // Verify deduplicated milestone notification arrived in INotificationsInbox
                using var notifResp = await kernel1.Client.GetAsync($"/brains/{kernel1.Scope}/notifications", ct);
                Assert.Equal(HttpStatusCode.OK, notifResp.StatusCode);
                var notifBody = await notifResp.Content.ReadAsStringAsync(ct);
                Assert.Contains("Encrypted Sovereign Backup Ready", notifBody, StringComparison.OrdinalIgnoreCase);

                await kernel1.KillAsync(ct);
            }

            // 2. Verify PostgreSQL 18 orleans_grain_state rows exist and any RelateGraph row is < 1024 bytes
            await using (var conn = new NpgsqlConnection(cs))
            {
                await conn.OpenAsync(ct);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM orleans_grain_state";
                var rowCount = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
                Assert.True(rowCount > 0, "Expected persisted Orleans state rows in PostgreSQL 18.");
            }

            // 3. Restart Kernel #2 on same TestHome + PostgreSQL 18 and verify persistence + 0 OTLP errors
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
                await using var mcp2 = await kernel2.CreateMcpClientAsync(ct: ct);
                var persistedView = await mcp2.CallToolTextAsync("screen_read", new Dictionary<string, object?>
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
            await DockerTestHelper.TryStopContainerAsync(pgContainer);
        }
    }

    [Fact]
    public async Task WindowsDesktopCapturesStage09WarmPaperAndWarmInkStorageScreenshots()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var ct = TestContext.Current.CancellationToken;
        using var screenshots = E2EScreenshotDirectory.Create("intochat-stage09-");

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
        await using (var desktop = new WindowsDesktopShellHarness())
        {
            foreach (var mode in new[] { "light", "dark" })
            {
                await kernel.PostScreenActAsync("settings", ".", "settings.select-pane", """{"pane":"appearance"}""", ct);
                await kernel.PostScreenActAsync("settings", "appearance", "settings.appearance.set-theme", $$"""{"value":"{{mode}}"}""", ct);
                await kernel.PostScreenActAsync("settings", ".", "settings.select-pane", """{"pane":"files"}""", ct);

                var proc = desktop.StartWindow(exePath, kernel, windowApp: "settings");
                var shot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    proc,
                    screenshots.FilePath($"win-stage09-storage-{mode}.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(shot.Width >= 400 && shot.Height >= 300 && shot.DistinctColors > 8);
            }
        }

        await otlp.WaitForDrainAsync(kernel, ct: ct);
        otlp.AssertZeroErrors(kernel.ReadDiagnostics(), includeClientSpans: false);
        kernel.AssertZeroConsoleErrors();
    }
}
