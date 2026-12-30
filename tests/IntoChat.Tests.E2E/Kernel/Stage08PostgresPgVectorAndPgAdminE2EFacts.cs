using IntoChat.Testing.Orleans;
using IntoChat.Tests.Support;
using Npgsql;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class Stage08PostgresPgVectorAndPgAdminE2EFacts
{
    [Fact]
    public async Task LivePostgres18AndPgAdminPersistOrleansStateAcrossHardSiloKillWithFreshHomeAndZeroOtlpErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);

        var pgPort = PortReservation.ReserveLoopbackPort();
        var pgAdminPort = PortReservation.ReserveLoopbackPort();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var pgContainer = $"intochat-e2e-pg18-{suffix}";
        var pgAdminContainer = $"intochat-e2e-pgadmin-{suffix}";
        var cs = $"Host=127.0.0.1;Port={pgPort};Database=intochat_e2e;Username=postgres;Password=intochat_e2e_pw";

        try
        {
            // 1. Start real Docker PostgreSQL 18 + pgAdmin 4 containers
            await DockerTestHelper.RunDockerAsync(
                $"run --rm -d --name {pgContainer} -e POSTGRES_USER=postgres -e POSTGRES_PASSWORD=intochat_e2e_pw -e POSTGRES_DB=intochat_e2e -p 127.0.0.1:{pgPort}:5432 postgres:18.6",
                ct);
            await DockerTestHelper.RunDockerAsync(
                $"run --rm -d --name {pgAdminContainer} -e PGADMIN_DEFAULT_EMAIL=dev@intochat.example.com -e PGADMIN_DEFAULT_PASSWORD=intochat_e2e_pw -p 127.0.0.1:{pgAdminPort}:80 dpage/pgadmin4:9.19.0",
                ct);

            await DockerTestHelper.WaitForPostgresReadyAsync(cs, ct: ct);
            await DockerTestHelper.WaitForHttpReadyAsync($"http://127.0.0.1:{pgAdminPort}/misc/ping", ct: ct);

            var extraConfig = new Dictionary<string, string?>
            {
                ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
                ["IntoChatOS:Storage:Provider"] = "postgres",
                ["IntoChatOS:Software:postgres:postgres:Enabled"] = "true",
                ["IntoChatOS:Software:postgres:postgres:ConnectionString"] = cs,
                ["IntoChatOS:Software:sqlite:sqlite:Enabled"] = "false",
            };

            // 2. Boot Kernel #1 against PostgreSQL 18, mutate state via live /mcp, then HARD KILL
            using (var home1 = new TestHome())
            await using (var kernel1 = await KernelProcessHarness.StartAsync(
                new KernelProcessOptions
                {
                    Home = home1,
                    DisableLocalOllamaProbe = true,
                    OtlpEndpoint = otlp.Endpoint,
                    ExtraConfiguration = extraConfig,
                },
                ct))
            {
                await using var mcp1 = await kernel1.CreateMcpClientAsync(ct: ct);
                _ = await mcp1.CallToolTextAsync("screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "settings",
                    ["key"] = "nav:ai",
                }, ct);

                await kernel1.PostScreenActAsync(
                    "settings",
                    "ai",
                    "settings.ai.set-role-model",
                    """{"tier":"light","value":"qwen3.5:2b"}""",
                    ct);

                await kernel1.KillAsync(ct);
            }

            // 3. Verify real PostgreSQL 18 orleans_grain_state rows exist directly via Npgsql
            await using (var conn = new NpgsqlConnection(cs))
            {
                await conn.OpenAsync(ct);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM orleans_grain_state";
                var rowCount = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
                Assert.True(rowCount > 0, $"Expected persisted rows in PostgreSQL 18 orleans_grain_state, got {rowCount}.");
            }

            // 4. Restart Kernel #2 with a BRAND-NEW empty TestHome (proving zero local SQLite/file state)
            using (var home2 = new TestHome())
            await using (var kernel2 = await KernelProcessHarness.StartAsync(
                new KernelProcessOptions
                {
                    Home = home2,
                    DisableLocalOllamaProbe = true,
                    OtlpEndpoint = otlp.Endpoint,
                    ExtraConfiguration = extraConfig,
                },
                ct))
            {
                await using var mcp2 = await kernel2.CreateMcpClientAsync(ct: ct);
                _ = await mcp2.CallToolTextAsync("screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "settings",
                    ["key"] = "nav:ai",
                }, ct);
                var aiView = await mcp2.CallToolTextAsync("screen_read", new Dictionary<string, object?>
                {
                    ["appId"] = "settings",
                }, ct);
                Assert.Contains("qwen3.5:2b", aiView, StringComparison.OrdinalIgnoreCase);
            }

            // 5. OTLP Zero-Exception Gate
            otlp.AssertZeroErrors(includeClientSpans: false);
        }
        finally
        {
            await DockerTestHelper.TryStopContainerAsync(pgAdminContainer);
            await DockerTestHelper.TryStopContainerAsync(pgContainer);
        }
    }
}
