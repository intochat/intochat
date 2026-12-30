using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using IntoChat.Tests.E2E.Support;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Npgsql;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class Stage08PostgresPgVectorAndPgAdminE2EFacts
{
    [Fact]
    public async Task LivePostgres18AndPgAdminPersistOrleansStateAcrossHardSiloKillWithFreshHomeAndZeroOtlpErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var pgContainer = $"intochat-e2e-pg18-{suffix}";
        var pgAdminContainer = $"intochat-e2e-pgadmin-{suffix}";

        try
        {
            // 1. Start real Docker PostgreSQL 18 + pgAdmin 4 containers with bounded bind-retry on port conflicts
            var pgPort = await PortBindRetry.StartDockerWithPortRetryAsync(
                pgContainer,
                port => $"run --rm -d --name {pgContainer} -e POSTGRES_USER=postgres -e POSTGRES_PASSWORD=intochat_e2e_pw -e POSTGRES_DB=intochat_e2e -p 127.0.0.1:{port}:5432 postgres:18.6",
                RunDockerAsync,
                TryStopDockerContainerAsync,
                ct);
            var pgAdminPort = await PortBindRetry.StartDockerWithPortRetryAsync(
                pgAdminContainer,
                port => $"run --rm -d --name {pgAdminContainer} -e PGADMIN_DEFAULT_EMAIL=dev@intochat.example.com -e PGADMIN_DEFAULT_PASSWORD=intochat_e2e_pw -p 127.0.0.1:{port}:80 dpage/pgadmin4:9.19.0",
                RunDockerAsync,
                TryStopDockerContainerAsync,
                ct);
            var cs = $"Host=127.0.0.1;Port={pgPort};Database=intochat_e2e;Username=postgres;Password=intochat_e2e_pw";

            await WaitForPostgresReadyAsync(cs, ct);
            await WaitForHttpReadyAsync($"http://127.0.0.1:{pgAdminPort}/misc/ping", ct);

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
                await using var mcp1 = await CreateMcpClientAsync(kernel1, ct);
                _ = await CallToolAsync(mcp1, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "settings",
                    ["key"] = "nav:ai",
                }, ct);

                await PostScreenActAsync(
                    kernel1,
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
                await using var mcp2 = await CreateMcpClientAsync(kernel2, ct);
                _ = await CallToolAsync(mcp2, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "settings",
                    ["key"] = "nav:ai",
                }, ct);
                var aiView = await CallToolAsync(mcp2, "screen_read", new Dictionary<string, object?>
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
            await TryStopDockerContainerAsync(pgAdminContainer);
            await TryStopDockerContainerAsync(pgContainer);
        }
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
        catch (System.ComponentModel.Win32Exception)
        {
            // Best-effort cleanup.
        }
        catch (InvalidOperationException)
        {
            // Best-effort cleanup.
        }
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
            catch (NpgsqlException ex)
            {
                lastError = ex;
                await Task.Delay(500, ct);
            }
            catch (SocketException ex)
            {
                lastError = ex;
                await Task.Delay(500, ct);
            }
            catch (IOException ex)
            {
                lastError = ex;
                await Task.Delay(500, ct);
            }
        }

        throw new TimeoutException($"PostgreSQL 18 container did not become ready in time: {lastError?.Message}", lastError);
    }

    private static async Task WaitForHttpReadyAsync(string url, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var deadline = DateTimeOffset.UtcNow.AddSeconds(60);
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                using var resp = await http.GetAsync(url, ct);
                if (resp.StatusCode == HttpStatusCode.OK)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
                // Keep waiting for pgAdmin gunicorn startup.
            }
            catch (TaskCanceledException)
            {
                // Keep waiting for pgAdmin gunicorn startup.
            }

            await Task.Delay(1000, ct);
        }

        throw new TimeoutException($"pgAdmin endpoint '{url}' did not return 200 OK in time.");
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
