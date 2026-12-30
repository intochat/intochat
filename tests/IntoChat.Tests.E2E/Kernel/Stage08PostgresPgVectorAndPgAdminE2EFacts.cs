using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Memory;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Npgsql;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class Stage08PostgresPgVectorAndPgAdminE2EFacts
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    [Fact]
    public async Task LivePostgres18PgVectorAndPgAdminPingPersistOrleansAndMemoryVectorsAcrossHardSiloKillWithFreshHome()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);

        var pgPort = GetFreeTcpPort();
        var pgAdminPort = GetFreeTcpPort();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var pgContainer = $"intochat-e2e-pg18-{suffix}";
        var pgAdminContainer = $"intochat-e2e-pgadmin-{suffix}";
        var cs = $"Host=127.0.0.1;Port={pgPort};Database=intochat_e2e;Username=postgres;Password=intochat_e2e_pw";

        try
        {
            // 1. Start real Docker PostgreSQL 18 + pgvector and pgAdmin 4 containers
            await RunDockerAsync(
                $"run --rm -d --name {pgContainer} -e POSTGRES_USER=postgres -e POSTGRES_PASSWORD=intochat_e2e_pw -e POSTGRES_DB=intochat_e2e -p 127.0.0.1:{pgPort}:5432 pgvector/pgvector:pg18",
                ct);
            await RunDockerAsync(
                $"run --rm -d --name {pgAdminContainer} -e PGADMIN_DEFAULT_EMAIL=dev@intochat.example.com -e PGADMIN_DEFAULT_PASSWORD=intochat_e2e_pw -p 127.0.0.1:{pgAdminPort}:80 dpage/pgadmin4:9.19.0",
                ct);

            await WaitForPostgresReadyAsync(cs, ct);
            await WaitForHttpReadyAsync($"http://127.0.0.1:{pgAdminPort}/misc/ping", ct);

            // Verify pgvector extension installs cleanly on pgvector/pgvector:pg18
            await using (var extConn = new NpgsqlConnection(cs))
            {
                await extConn.OpenAsync(ct);
                await using var createExtCmd = extConn.CreateCommand();
                createExtCmd.CommandText = "CREATE EXTENSION IF NOT EXISTS vector;";
                _ = await createExtCmd.ExecuteNonQueryAsync(ct);

                await using var verifyExtCmd = extConn.CreateCommand();
                verifyExtCmd.CommandText = "SELECT extname FROM pg_extension WHERE extname = 'vector';";
                var extName = await verifyExtCmd.ExecuteScalarAsync(ct) as string;
                Assert.Equal("vector", extName);
            }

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

                // Persist a memory entry via IMemory so PgVectorHybridStore writes to PostgreSQL memory_vectors
                var memoryIdJson = await CallToolAsync(mcp1, "neurons_call", new Dictionary<string, object?>
                {
                    ["contract"] = typeof(IMemory).FullName,
                    ["key"] = $"{kernel1.Scope}/{IMemory.DefaultKey}",
                    ["method"] = nameof(IMemory.RememberPreferenceAsync),
                    ["arguments"] = JsonSerializer.Serialize(new
                    {
                        key = "stage08-pgvector-probe",
                        title = "PostgreSQL 18 pgvector probe",
                        value = "Sovereign HNSW vector index verified on pgvector pg18",
                    }, Json),
                }, ct);
                Assert.Contains("mem-", memoryIdJson, StringComparison.Ordinal);

                await kernel1.KillAsync(ct);
            }

            // 3. Verify real PostgreSQL 18 orleans_grain_state rows and live pgvector memory_vectors query via Npgsql
            await using (var conn = new NpgsqlConnection(cs))
            {
                await conn.OpenAsync(ct);
                await using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM orleans_grain_state";
                    var rowCount = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
                    Assert.True(rowCount > 0, $"Expected persisted rows in PostgreSQL 18 orleans_grain_state, got {rowCount}.");
                }

                await using var vecCmd = conn.CreateCommand();
                vecCmd.CommandText = """
                    SELECT memory_id, vector_dims(embedding) AS dims, (embedding <-> embedding) AS self_l2_distance
                    FROM memory_vectors
                    ORDER BY embedding <-> embedding
                    LIMIT 1
                    """;
                await using var reader = await vecCmd.ExecuteReaderAsync(ct);
                Assert.True(await reader.ReadAsync(ct), "Expected persisted pgvector rows in PostgreSQL memory_vectors table.");
                var persistedMemoryId = reader.GetString(0);
                var dims = reader.GetInt32(1);
                var selfDistance = reader.GetDouble(2);
                Assert.StartsWith("mem-", persistedMemoryId, StringComparison.Ordinal);
                Assert.Equal(256, dims);
                Assert.True(selfDistance < 0.0001, $"Expected pgvector L2 self-distance near 0.0, got {selfDistance}.");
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

                // Execute live pgvector search through IMemory on Kernel #2 against the persisted PostgreSQL store
                var searchResult = await CallToolAsync(mcp2, "neurons_call", new Dictionary<string, object?>
                {
                    ["contract"] = typeof(IMemory).FullName,
                    ["key"] = $"{kernel2.Scope}/{IMemory.DefaultKey}",
                    ["method"] = nameof(IMemory.SearchAsync),
                    ["arguments"] = JsonSerializer.Serialize(new
                    {
                        query = new
                        {
                            text = "Sovereign HNSW vector index verified on pgvector pg18",
                            scope = MemoryScope.Brain,
                            limit = 4,
                        },
                    }, Json),
                }, ct);
                Assert.Contains("PostgreSQL 18 pgvector probe", searchResult, StringComparison.Ordinal);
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
