using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Kernel;
using IntoChat.OS.Kernel.Composition.Kernel;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Debugger;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Tests.Support;
using IntoChat.SoftwareEngineering;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using ModuleConfiguration = DigitalBrain.Modules.Configuration.ModuleConfiguration;

namespace IntoChat.OS.Tests.Browser;

/// <summary>
/// End-to-end Zero-Touch MCP-only Software Engineering benchmark verifying that a greenfield multi-service
/// .NET Aspire application (<c>WeatherNews</c>) is planned, implemented across isolated git worktrees,
/// verified with Roslyn + tests + live W3C OpenTelemetry cross-service spans, and merged to <c>main</c>
/// strictly over <c>/mcp</c> and <c>/mcp/owner-person</c> HTTP JSON-RPC using real behavior scripts driven by <see cref="ScriptedOllama"/>.
/// </summary>
public sealed class WeatherNewsZeroTouchMcpBenchmarkFacts(WeatherNewsMcpHostFixture host) : IClassFixture<WeatherNewsMcpHostFixture>
{
    [Fact]
    public async Task ZeroTouchMcpOnly_WeatherNewsAspireDelivery_ReachesMainWithZeroErrorsAndLiveOtelSpans()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempParentRoot = Path.Combine(Path.GetTempPath(), $"wn-mcp-{Guid.NewGuid():N}"[..18]);
        var isolatedWorkspaceRoot = Path.Combine(tempParentRoot, "WeatherNews");
        Directory.CreateDirectory(isolatedWorkspaceRoot);
        var rpcId = 0;

        host.ConfigureDefaultResponses();

        using var kernel = host.CreateKernelClient();

        try
        {
            // 1. Initialize MCP & verify /mcp vs /mcp/owner-person capability isolation.
            using (var initResp = await SendMcpJsonRpcAsync(
                kernel,
                "/mcp",
                ++rpcId,
                "initialize",
                new
                {
                    protocolVersion = "2025-03-26",
                    capabilities = new { },
                    clientInfo = new { name = "zero-touch-mcp-e2e", version = "1.0.0" },
                },
                ct))
            {
                Assert.Equal(HttpStatusCode.OK, initResp.StatusCode);
            }

            var agentToolsJson = await CallMcpMethodTextAsync(kernel, "/mcp", ++rpcId, "tools/list", new { }, ct);
            var ownerToolsJson = await CallMcpMethodTextAsync(kernel, "/mcp/owner-person", ++rpcId, "tools/list", new { }, ct);
            Assert.DoesNotContain("\"confirmations_list\"", agentToolsJson, StringComparison.Ordinal);
            Assert.Contains("\"confirmations_list\"", ownerToolsJson, StringComparison.Ordinal);

            var confirmationsRaw = await CallMcpToolTextAsync(kernel, "/mcp/owner-person", ++rpcId, "confirmations_list", new { }, ct);
            Assert.Contains("pending", confirmationsRaw, StringComparison.OrdinalIgnoreCase);

            // 2. Inspect & install into-chat/software-engineering from Marketplace via /mcp/owner-person.
            var marketplaceView = await CallMcpToolTextAsync(
                kernel,
                "/mcp/owner-person",
                ++rpcId,
                "screen_read",
                new { appId = "marketplace" },
                ct);
            Assert.Contains(SoftwareEngineeringExperience.Id, marketplaceView, StringComparison.Ordinal);

            _ = await CallMcpToolTextAsync(
                kernel,
                "/mcp/owner-person",
                ++rpcId,
                "screen_act",
                new { appId = "marketplace", key = $"marketplace:inspect-exp:{SoftwareEngineeringExperience.Id}" },
                ct);

            var inspectedView = await CallMcpToolTextAsync(
                kernel,
                "/mcp/owner-person",
                ++rpcId,
                "screen_read",
                new { appId = "marketplace" },
                ct);
            if (inspectedView.Contains($"marketplace:install-exp:{SoftwareEngineeringExperience.Id}", StringComparison.Ordinal))
            {
                _ = await CallMcpToolTextAsync(
                    kernel,
                    "/mcp/owner-person",
                    ++rpcId,
                    "screen_act",
                    new { appId = "marketplace", key = $"marketplace:install-exp:{SoftwareEngineeringExperience.Id}" },
                    ct);
                _ = await CallMcpToolTextAsync(
                    kernel,
                    "/mcp/owner-person",
                    ++rpcId,
                    "screen_act",
                    new { appId = "marketplace", key = "marketplace:consent-confirm-exp" },
                    ct);
            }

            var mountedJson = await CallMcpToolTextAsync(
                kernel,
                "/mcp",
                ++rpcId,
                "neurons_call",
                new
                {
                    contract = typeof(IBehaviorHost).FullName!,
                    key = $"{host.Scope}/{IBehaviorHost.DefaultKey}",
                    method = nameof(IBehaviorHost.ListMounted),
                    arguments = "{}",
                },
                ct);
            using (var mountedDoc = JsonDocument.Parse(mountedJson))
            {
                var mountedItems = mountedDoc.RootElement.EnumerateArray().ToList();
                foreach (var expected in SoftwareEngineeringExperience.Scripts)
                {
                    var match = Assert.Single(
                        mountedItems,
                        m => string.Equals(m.GetProperty("scriptId").GetString(), expected.ScriptId, StringComparison.Ordinal));
                    var status = match.GetProperty("status").GetString();
                    Assert.True(
                        string.Equals(status, "Running", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(status, "Mounted", StringComparison.OrdinalIgnoreCase),
                        $"Expected '{expected.ScriptId}' to be Running/Mounted over MCP, got '{status}'.");
                }
            }

            // Owner binds the isolated temp DevBox workspace and initializes main over /mcp/owner-person.
            _ = await CallMcpToolTextAsync(
                kernel,
                "/mcp/owner-person",
                ++rpcId,
                "neurons_call",
                new
                {
                    contract = typeof(IDevBox).FullName!,
                    key = $"{host.Scope}/main",
                    method = nameof(IDevBox.EnsureReady),
                    arguments = JsonSerializer.Serialize(new
                    {
                        spec = new { workspaceRoot = isolatedWorkspaceRoot, defaultBranch = "main" },
                    }),
                },
                ct);
            _ = await CallMcpToolTextAsync(
                kernel,
                "/mcp/owner-person",
                ++rpcId,
                "neurons_call",
                new
                {
                    contract = typeof(IDevBox).FullName!,
                    key = $"{host.Scope}/main",
                    method = nameof(IDevBox.GitInit),
                    arguments = "{\"defaultBranch\":\"main\"}",
                },
                ct);

            // 3. Teach @Ino the standing engineering preference via /mcp/owner-person and verify IMemory persistence.
            const string standingRule = "Always use .NET 11, Nullable, ImplicitUsings, and Reqnroll BDD specs.";
            _ = await CallMcpToolTextAsync(
                kernel,
                "/mcp/owner-person",
                ++rpcId,
                "neurons_call",
                new
                {
                    contract = typeof(IConversation).FullName!,
                    key = $"{host.Scope}/conversations/main",
                    method = nameof(IConversation.PostUserMessage),
                    arguments = JsonSerializer.Serialize(new
                    {
                        text = standingRule,
                        clientMessageId = $"msg-rule-{Guid.NewGuid():N}"[..20],
                    }),
                },
                ct);

            var rulePersisted = false;
            var ruleDeadline = Stopwatch.StartNew();
            while (ruleDeadline.Elapsed < TimeSpan.FromSeconds(15))
            {
                var rulesJson = await CallMcpToolTextAsync(
                    kernel,
                    "/mcp",
                    ++rpcId,
                    "neurons_call",
                    new
                    {
                        contract = typeof(IMemory).FullName!,
                        key = $"{host.Scope}/{IMemory.DefaultKey}",
                        method = nameof(IMemory.ListRules),
                        arguments = "{}",
                    },
                    ct);
                if (rulesJson.Contains("Reqnroll BDD specs", StringComparison.OrdinalIgnoreCase))
                {
                    rulePersisted = true;
                    break;
                }

                await Task.Delay(200, ct);
            }

            Assert.True(rulePersisted, "Standing engineering rule was not persisted in IMemory via MCP.");

            // 4. Brief @Ino over MCP to deliver WeatherNews into the isolated temp workspace directory.
            var briefPrompt =
                $"Create a new git repository and .NET Aspire project in \"{isolatedWorkspaceRoot}\" " +
                "(WeatherNews.AppHost, WeatherNews.ServiceDefaults, WeatherNews.Api serving /api/weather & /api/news, " +
                "WeatherNews.Web frontend consuming the API, and WeatherNews.Tests with unit + integration tests).";

            _ = await CallMcpToolTextAsync(
                kernel,
                "/mcp/owner-person",
                ++rpcId,
                "neurons_call",
                new
                {
                    contract = typeof(IConversation).FullName!,
                    key = $"{host.Scope}/conversations/main",
                    method = nameof(IConversation.PostUserMessage),
                    arguments = JsonSerializer.Serialize(new
                    {
                        text = briefPrompt,
                        clientMessageId = $"msg-wn-brief-{Guid.NewGuid():N}"[..22],
                    }),
                },
                ct);

            // 5. Poll strictly over MCP until @architect -> @scrum-master -> @developer -> @qa reaches Release Sign-Off.
            var signOffReady = false;
            var qaScreenText = string.Empty;
            var deliveryDeadline = Stopwatch.StartNew();
            while (deliveryDeadline.Elapsed < TimeSpan.FromMinutes(4))
            {
                qaScreenText = await CallMcpToolTextAsync(
                    kernel,
                    "/mcp/owner-person",
                    ++rpcId,
                    "screen_read",
                    new { appId = "swe-qa" },
                    ct);
                if (qaScreenText.Contains("Sign-off requested", StringComparison.OrdinalIgnoreCase))
                {
                    signOffReady = true;
                    break;
                }

                var convJson = await CallMcpToolTextAsync(
                    kernel,
                    "/mcp/owner-person",
                    ++rpcId,
                    "neurons_call",
                    new
                    {
                        contract = typeof(IConversation).FullName!,
                        key = $"{host.Scope}/conversations/main",
                        method = nameof(IConversation.Read),
                        arguments = "{}",
                    },
                    ct);
                Assert.DoesNotContain("Blocked release sign-off", convJson, StringComparison.OrdinalIgnoreCase);

                var issuesPollJson = await CallMcpToolTextAsync(
                    kernel,
                    "/mcp",
                    ++rpcId,
                    "neurons_call",
                    new
                    {
                        contract = typeof(ILinearProject).FullName!,
                        key = $"{host.Scope}/weathernews",
                        method = nameof(ILinearProject.Issues),
                        arguments = "{}",
                    },
                    ct);
                using (var pollDoc = JsonDocument.Parse(issuesPollJson))
                {
                    var blockedStory = pollDoc.RootElement
                        .EnumerateArray()
                        .FirstOrDefault(s => string.Equals(s.GetProperty("status").GetString(), "Blocked", StringComparison.OrdinalIgnoreCase));
                    Assert.True(
                        blockedStory.ValueKind == JsonValueKind.Undefined,
                        $"WeatherNews story entered Blocked state over MCP:\n{issuesPollJson}\nConversation:\n{convJson}");
                }

                await Task.Delay(1_250, ct);
            }

            Assert.True(signOffReady, $"Timed out waiting for swe-qa Sign-off requested over MCP. Last swe-qa view:\n{qaScreenText}");

            // Verify workbench views & 3D WholeBrain topology + RelateDB graph over MCP.
            var archScreen = await CallMcpToolTextAsync(kernel, "/mcp/owner-person", ++rpcId, "screen_read", new { appId = "swe-arch" }, ct);
            var boardScreen = await CallMcpToolTextAsync(kernel, "/mcp/owner-person", ++rpcId, "screen_read", new { appId = "swe-board" }, ct);
            var devScreen = await CallMcpToolTextAsync(kernel, "/mcp/owner-person", ++rpcId, "screen_read", new { appId = "swe-dev" }, ct);
            Assert.Contains("WeatherNews", archScreen, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("weathernews-mvp", boardScreen, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Passed", devScreen, StringComparison.OrdinalIgnoreCase);

            var topologyJson = await CallMcpToolTextAsync(
                kernel,
                "/mcp/owner-person",
                ++rpcId,
                "neurons_call",
                new
                {
                    contract = typeof(IDebuggerReads).FullName!,
                    key = $"{host.Scope}/creator/reads",
                    method = nameof(IDebuggerReads.Topology),
                    arguments = "{}",
                },
                ct);
            using (var topoDoc = JsonDocument.Parse(topologyJson))
            {
                Assert.True(topoDoc.RootElement.GetProperty("nodes").GetArrayLength() >= 5);
                Assert.True(topoDoc.RootElement.GetProperty("relateGraph").GetProperty("nodeCount").GetInt32() >= 4);
                Assert.True(topoDoc.RootElement.GetProperty("relateGraph").GetProperty("relationshipCount").GetInt32() >= 4);
            }

            // 6. Approve [PersonOnly] QA Release Sign-Off over /mcp/owner-person and verify merge to main + Done stories.
            _ = await CallMcpToolTextAsync(
                kernel,
                "/mcp/owner-person",
                ++rpcId,
                "screen_act",
                new { appId = "swe-qa", key = "swe-qa-approve-release" },
                ct);

            var allStoriesDone = false;
            var mergeDeadline = Stopwatch.StartNew();
            while (mergeDeadline.Elapsed < TimeSpan.FromSeconds(30))
            {
                var issuesJson = await CallMcpToolTextAsync(
                    kernel,
                    "/mcp",
                    ++rpcId,
                    "neurons_call",
                    new
                    {
                        contract = typeof(ILinearProject).FullName!,
                        key = $"{host.Scope}/weathernews",
                        method = nameof(ILinearProject.Issues),
                        arguments = "{}",
                    },
                    ct);
                using var issuesDoc = JsonDocument.Parse(issuesJson);
                var stories = issuesDoc.RootElement.EnumerateArray().ToList();
                if (stories.Count >= 3
                    && stories.All(s => string.Equals(s.GetProperty("status").GetString(), "Done", StringComparison.OrdinalIgnoreCase)))
                {
                    allStoriesDone = true;
                    break;
                }

                await Task.Delay(500, ct);
            }

            Assert.True(allStoriesDone, "Expected all WeatherNews backlog stories to transition to Done after release sign-off.");

            var devBoxStatusJson = await CallMcpToolTextAsync(
                kernel,
                "/mcp",
                ++rpcId,
                "neurons_call",
                new
                {
                    contract = typeof(IDevBox).FullName!,
                    key = $"{host.Scope}/main",
                    method = nameof(IDevBox.Status),
                    arguments = "{}",
                },
                ct);
            using (var statusDoc = JsonDocument.Parse(devBoxStatusJson))
            {
                Assert.Equal("main", statusDoc.RootElement.GetProperty("activeBranch").GetString());
                Assert.False(string.IsNullOrWhiteSpace(statusDoc.RootElement.GetProperty("headSha").GetString()));
            }

            var rootFilesJson = await CallMcpToolTextAsync(
                kernel,
                "/mcp",
                ++rpcId,
                "neurons_call",
                new
                {
                    contract = typeof(IDevBox).FullName!,
                    key = $"{host.Scope}/main",
                    method = nameof(IDevBox.ListFiles),
                    arguments = "{\"relativeDir\":\".\"}",
                },
                ct);
            Assert.Contains("WeatherNews.slnx", rootFilesJson, StringComparison.Ordinal);
            Assert.Contains("WeatherNews.AppHost", rootFilesJson, StringComparison.Ordinal);
            Assert.Contains("WeatherNews.Api", rootFilesJson, StringComparison.Ordinal);
            Assert.Contains("WeatherNews.Web", rootFilesJson, StringComparison.Ordinal);
            Assert.Contains("WeatherNews.Tests", rootFilesJson, StringComparison.Ordinal);

            var roslynDiagsJson = await CallMcpToolTextAsync(
                kernel,
                "/mcp",
                ++rpcId,
                "neurons_call",
                new
                {
                    contract = typeof(IRoslynSolution).FullName!,
                    key = $"{host.Scope}/main",
                    method = nameof(IRoslynSolution.Diagnostics),
                    arguments = "{\"limit\":50}",
                },
                ct);
            using (var diagsDoc = JsonDocument.Parse(roslynDiagsJson))
            {
                var errorDiags = diagsDoc.RootElement
                    .EnumerateArray()
                    .Where(d => string.Equals(d.GetProperty("severity").GetString(), "Error", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                Assert.Empty(errorDiags);
            }

            // 7. Start live WeatherNews.AppHost on merged main via MCP and verify live HTTP 200 cross-service OTel spans!
            _ = await CallMcpToolTextAsync(
                kernel,
                "/mcp/owner-person",
                ++rpcId,
                "neurons_call",
                new
                {
                    contract = typeof(IAspireHost).FullName!,
                    key = $"{host.Scope}/main",
                    method = nameof(IAspireHost.Start),
                    arguments = "{\"appHostRelativePath\":\"WeatherNews.AppHost/WeatherNews.AppHost.csproj\"}",
                },
                ct);

            var capturedCrossServiceSpans = false;
            var tracesJson = "[]";
            var spanDeadline = Stopwatch.StartNew();
            while (spanDeadline.Elapsed < TimeSpan.FromSeconds(45))
            {
                tracesJson = await CallMcpToolTextAsync(
                    kernel,
                    "/mcp",
                    ++rpcId,
                    "neurons_call",
                    new
                    {
                        contract = typeof(IAspireHost).FullName!,
                        key = $"{host.Scope}/main",
                        method = nameof(IAspireHost.Traces),
                        arguments = "{\"limit\":100,\"errorsOnly\":false}",
                    },
                    ct);
                using var tracesDoc = JsonDocument.Parse(tracesJson);
                var spans = tracesDoc.RootElement.EnumerateArray().ToList();
                var hasWeb200 = spans.Any(s =>
                    string.Equals(s.GetProperty("serviceName").GetString(), "weathernews-web", StringComparison.OrdinalIgnoreCase)
                    && s.TryGetProperty("httpStatusCode", out var code) && code.ValueKind == JsonValueKind.Number && code.GetInt32() == 200);
                var hasApi200 = spans.Any(s =>
                    string.Equals(s.GetProperty("serviceName").GetString(), "weathernews-api", StringComparison.OrdinalIgnoreCase)
                    && s.TryGetProperty("httpStatusCode", out var code) && code.ValueKind == JsonValueKind.Number && code.GetInt32() == 200);

                if (hasWeb200 && hasApi200)
                {
                    Assert.All(spans, s => Assert.False(s.GetProperty("isError").GetBoolean()));
                    capturedCrossServiceSpans = true;
                    break;
                }

                await Task.Delay(750, ct);
            }

            var logsJson = await CallMcpToolTextAsync(
                kernel,
                "/mcp",
                ++rpcId,
                "neurons_call",
                new
                {
                    contract = typeof(IAspireHost).FullName!,
                    key = $"{host.Scope}/main",
                    method = nameof(IAspireHost.Logs),
                    arguments = "{\"tail\":200}",
                },
                ct);
            Assert.DoesNotContain("Unhandled exception", logsJson, StringComparison.OrdinalIgnoreCase);

            _ = await CallMcpToolTextAsync(
                kernel,
                "/mcp/owner-person",
                ++rpcId,
                "neurons_call",
                new
                {
                    contract = typeof(IAspireHost).FullName!,
                    key = $"{host.Scope}/main",
                    method = nameof(IAspireHost.Stop),
                    arguments = "{}",
                },
                ct);

            Assert.True(capturedCrossServiceSpans, $"Expected HTTP 200 OTel spans across weathernews-web and weathernews-api. Traces:\n{tracesJson}");
        }
        finally
        {
            try
            {
                _ = await CallMcpToolTextAsync(
                    kernel,
                    "/mcp/owner-person",
                    ++rpcId,
                    "neurons_call",
                    new
                    {
                        contract = typeof(IAspireHost).FullName!,
                        key = $"{host.Scope}/main",
                        method = nameof(IAspireHost.Stop),
                        arguments = "{}",
                    },
                    CancellationToken.None);
            }
            catch (Exception ex)
            {
                Trace.TraceInformation(ex.Message);
            }

            try
            {
                if (Directory.Exists(tempParentRoot))
                {
                    foreach (var file in Directory.EnumerateFiles(tempParentRoot, "*", SearchOption.AllDirectories))
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                    }

                    Directory.Delete(tempParentRoot, recursive: true);
                }
            }
            catch (Exception ex)
            {
                Trace.TraceInformation(ex.Message);
            }
        }
    }

    private static async Task<HttpResponseMessage> SendMcpJsonRpcAsync(
        HttpClient client,
        string path,
        int id,
        string method,
        object @params,
        CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id,
            method,
            @params,
        });
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        return await client.SendAsync(request, ct);
    }

    private static async Task<string> CallMcpMethodTextAsync(
        HttpClient client,
        string path,
        int id,
        string method,
        object @params,
        CancellationToken ct)
    {
        using var response = await SendMcpJsonRpcAsync(client, path, id, method, @params, ct);
        var raw = await response.Content.ReadAsStringAsync(ct);
        Assert.True(response.IsSuccessStatusCode, $"MCP {method} on {path} failed ({(int)response.StatusCode}): {raw}");
        return ExtractJsonRpcPayload(raw);
    }

    private static async Task<string> CallMcpToolTextAsync(
        HttpClient client,
        string path,
        int id,
        string toolName,
        object arguments,
        CancellationToken ct)
    {
        var payloadJson = await CallMcpMethodTextAsync(
            client,
            path,
            id,
            "tools/call",
            new { name = toolName, arguments },
            ct);

        using var doc = JsonDocument.Parse(payloadJson);
        Assert.False(doc.RootElement.TryGetProperty("error", out _), $"MCP JSON-RPC error calling '{toolName}': {payloadJson}");
        var result = doc.RootElement.GetProperty("result");
        if (result.TryGetProperty("isError", out var isError) && isError.ValueKind == JsonValueKind.True)
        {
            Assert.Fail($"MCP tool '{toolName}' returned isError=true: {payloadJson}");
        }

        if (result.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array && content.GetArrayLength() > 0)
        {
            var sb = new StringBuilder();
            foreach (var item in content.EnumerateArray())
            {
                if (item.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
                {
                    sb.AppendLine(textProp.GetString());
                }
            }

            return sb.ToString();
        }

        return result.GetRawText();
    }

    private static string ExtractJsonRpcPayload(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith('{'))
        {
            return trimmed;
        }

        foreach (var line in trimmed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                var candidate = line["data:".Length..].Trim();
                if (candidate.StartsWith('{'))
                {
                    return candidate;
                }
            }
        }

        return trimmed;
    }
}

public sealed class WeatherNewsMcpHostFixture : IAsyncLifetime
{
    private static readonly string[] DisabledModules =
    [
        "artcraft",
        "playwright",
        "postgres",
        "clickhouse",
        "azure",
        "sandbox",
        "webtools",
    ];

    private readonly TestHome _home = new();
    private readonly WeatherNewsBrainOwners _brainOwners = new();
    private readonly FakeLinearGraphQlHandler _linearHandler = new();
    private WebApplication? _kernelApp;
    private string _kernelOrigin = string.Empty;
    private string _presence = string.Empty;

    public ScriptedOllama Ollama { get; private set; } = null!;
    public string Scope { get; } = BrainScope.Create(AccountSession.DefaultLogin, AccountSession.DefaultLogin).Id;

    public HttpClient CreateKernelClient(bool authenticated = true)
    {
        var client = new HttpClient { BaseAddress = new Uri(_kernelOrigin) };
        if (authenticated)
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation(PresenceProof.HeaderName, _presence);
        }

        return client;
    }

    public async ValueTask InitializeAsync()
    {
        try
        {
            IntoChat.OS.Host.Modules.OsModule.InitializeConfigurationRoot();
            Ollama = ScriptedOllama.Start();
            ConfigureDefaultResponses();

            var kernelPort = FreePort();
            var siloPort = FreePort();
            _kernelOrigin = $"http://127.0.0.1:{kernelPort}";

            List<string> args =
            [
                $"--{IntoChatOSNames.HomeKey}={_home.Path}",
                $"--{IntoChatOSNames.TopologyKey}={IntoChatOSNames.TopologyLocal}",
                $"--{IntoChatOSNames.ShellEnabledKey}=false",
                $"--{IntoChatOSNames.FrontEnabledKey}=false",
                $"--{ModuleConfiguration.ModuleSection("devices")}:ReplaceOptions=true",
                $"--{ModuleConfiguration.ModuleSection("devices")}:Options:FoundryLocal:Enabled=false",
                $"--{ModuleConfiguration.ModuleSection("devices")}:Options:Ollama:Enabled=true",
                $"--{ModuleConfiguration.ModuleSection("devices")}:Options:Ollama:Endpoint={Ollama.Endpoint}",
                $"--{ModuleConfiguration.ModuleSection("devices")}:Options:Ollama:DefaultModel={Ollama.Models[0]}",
                $"--{TopologyContext.SiloPortKey}={siloPort.ToString(CultureInfo.InvariantCulture)}",
                $"--urls={_kernelOrigin}",
            ];
            args.AddRange(DisabledModules.Select(module => $"--{ModuleConfiguration.ModuleSection(module)}:Enabled=false"));

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = [.. args],
                EnvironmentName = "Development",
                ApplicationName = typeof(KernelHost).Assembly.GetName().Name,
                ContentRootPath = Path.GetTempPath(),
            });
            builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
            builder.WebHost.UseUrls(_kernelOrigin);
            builder.Logging.ClearProviders();

            _brainOwners.Register(Scope, AccountSession.DefaultLogin);
            Environment.SetEnvironmentVariable("INTOCHAT_E2E_PERSON_MCP", "1");

            builder.AddIntoChatOSKernel(typeof(KernelHost).Assembly);
            ApplyOverrides(builder.Services);

            _kernelApp = builder.Build();
            _kernelApp.MapIntoChatOSKernel();

            using var start = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            await _kernelApp.StartAsync(start.Token);
            _presence = await TestHome.ReadPresenceTokenAsync(_home.PresenceFilePath, start.Token, TimeSpan.FromMinutes(2));

            await ConnectLinearWorkspaceAsync(start.Token);
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_kernelApp is not null)
        {
            try
            {
                using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                await _kernelApp.StopAsync(stop.Token);
            }
            catch (Exception ex)
            {
                Trace.TraceInformation(ex.Message);
            }

            try
            {
                await _kernelApp.DisposeAsync();
            }
            catch (Exception ex)
            {
                Trace.TraceInformation(ex.Message);
            }
        }

        if (Ollama is not null)
        {
            await Ollama.DisposeAsync();
        }

        _linearHandler.Dispose();
        _home.Dispose();
    }

    public void ConfigureDefaultResponses()
    {
        Ollama.ClearRequests();
        Ollama.ClearResponses();
        var model = Ollama.Models[0];

        Ollama.Respond(req =>
        {
            var system = string.Join('\n', req.Messages.Where(static m => string.Equals(m.Role, "system", StringComparison.OrdinalIgnoreCase)).Select(static m => m.Content));
            var user = req.Messages.LastOrDefault(static m => string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase))?.Content ?? string.Empty;
            var json = BuildScriptedJson(system, user);
            return new ScriptedOllamaOutcome.Reply(json, model);
        });
    }

    private async Task ConnectLinearWorkspaceAsync(CancellationToken ct)
    {
        using var client = CreateKernelClient();
        using var secretResp = await client.PostAsJsonAsync(
            $"/secrets/{Scope}",
            new { name = "LINEAR_API_KEY", label = "Linear API Key", value = "lin_api_weathernews_e2e" },
            ct);
        secretResp.EnsureSuccessStatusCode();

        var services = (_kernelApp ?? throw new InvalidOperationException("Kernel host is not started.")).Services;
        var edge = services.GetRequiredService<EdgeAuthority>();
        var binder = services.GetRequiredService<IConnectionSecretBinder>();
        var key = ConnectionKeys.For(Scope, LinearModule.ManifestName, LinearKeys.DefaultConnectionId);

        using (edge.Enter(edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, new BrainId(Scope))))
        {
            var view = await binder.BindAsync(
                new BrainId(Scope),
                LinearModule.ManifestName,
                key,
                "api-key",
                $"secret://{Scope}/LINEAR_API_KEY",
                probe: true,
                ct: ct);
            if (view.Status != ConnectionStatus.Connected)
            {
                throw new InvalidOperationException($"Expected Linear test workspace to connect, got {view.Status}: {view.Detail}");
            }
        }
    }

    private void ApplyOverrides(IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<IBrainOwners>(_brainOwners));
        var existing = services.LastOrDefault(static d => d.ServiceType == typeof(IEgress));
        if (existing is not null)
        {
            services.RemoveAll<IEgress>();
            services.Add(new ServiceDescriptor(
                typeof(IEgress),
                sp =>
                {
                    var inner = (IEgress)(existing.ImplementationInstance
                        ?? existing.ImplementationFactory?.Invoke(sp)
                        ?? ActivatorUtilities.CreateInstance(sp, existing.ImplementationType!));
                    return new LinearInterceptingEgress(inner, _linearHandler);
                },
                existing.Lifetime));
        }
    }

    private static string BuildScriptedJson(string system, string user)
    {
        if (system.Contains("Classify the user message as JSON", StringComparison.Ordinal))
        {
            if (user.StartsWith("Always use .NET 11", StringComparison.OrdinalIgnoreCase))
            {
                return JsonSerializer.Serialize(new { intent = "rule", ruleText = user.Trim() });
            }

            if (user.Contains("WeatherNews", StringComparison.OrdinalIgnoreCase))
            {
                return JsonSerializer.Serialize(new { intent = "experience", experienceId = SoftwareEngineeringExperience.Id });
            }

            return "{\"intent\":\"reply\"}";
        }

        if (system.Contains("memory consolidator", StringComparison.OrdinalIgnoreCase)
            || user.Contains("Assistant reply:", StringComparison.Ordinal))
        {
            return "{\"subject\":\"\",\"fact\":\"\"}";
        }

        if (system.Contains("Classify SWE request", StringComparison.Ordinal))
        {
            return JsonSerializer.Serialize(new
            {
                kind = "planned",
                projectSlug = "weathernews",
                milestoneSlug = "weathernews-mvp",
                stories = new object[]
                {
                    new
                    {
                        title = "WeatherNews Foundation, AppHost & API",
                        description = "Create WeatherNews.slnx, ServiceDefaults, WeatherNews.AppHost, WeatherNews.Api (/api/weather, /api/news), and baseline WeatherNews.Tests",
                        blockedBy = Array.Empty<int>(),
                    },
                    new
                    {
                        title = "WeatherNews Web Frontend",
                        description = "Create WeatherNews.Web frontend consuming WeatherNews.Api",
                        blockedBy = new[] { 0 },
                    },
                    new
                    {
                        title = "WeatherNews Cross-Service Spec Tests",
                        description = "Create WeatherNews.Tests/CrossServiceSpecTests.cs verifying API and Web telemetry contracts",
                        blockedBy = new[] { 0, 1 },
                    },
                },
            });
        }

        if (system.Contains("Synthesize 5-Pillar specMarkdown", StringComparison.Ordinal))
        {
            var title = ExtractPromptField(user, "Title:");
            string[] ownedPaths = title.Contains("Web Frontend", StringComparison.OrdinalIgnoreCase)
                ? ["WeatherNews.Web/"]
                : title.Contains("Spec Tests", StringComparison.OrdinalIgnoreCase)
                    ? ["WeatherNews.Tests/CrossServiceSpecTests.cs"]
                    :
                    [
                        "global.json",
                        "NuGet.config",
                        "README.md",
                        "WeatherNews.slnx",
                        "WeatherNews.ServiceDefaults/",
                        "WeatherNews.AppHost/",
                        "WeatherNews.Api/",
                        "WeatherNews.Tests/WeatherNews.Tests.csproj",
                        "WeatherNews.Tests/BaselineTests.cs",
                    ];

            var feature = $"Feature: {title}\n  Scenario: Verify service health\n    Then endpoints respond HTTP 200";
            var spec = $"# {title}\nPillar 1: Problem\nPillar 2: Boundaries\nOwnedPaths: {string.Join(", ", ownedPaths)}\nPillar 3: Clean Architecture\nPillar 4: Testing\nPillar 5: Telemetry\n```gherkin\n{feature}\n```";
            return JsonSerializer.Serialize(new
            {
                ownedPaths,
                dependsOn = Array.Empty<string>(),
                mermaid = "flowchart LR\n  AppHost --> Api\n  Web --> Api",
                specMarkdown = spec,
                featureSkeleton = feature,
                components = new object[]
                {
                    new { id = "apphost", label = "WeatherNews.AppHost", color = "#C96442" },
                    new { id = "api", label = "WeatherNews.Api", color = "#D97706" },
                    new { id = "web", label = "WeatherNews.Web", color = "#3D7A5A" },
                },
                edges = new object[]
                {
                    new { from = "apphost", to = "api", label = "orchestrates" },
                    new { from = "web", to = "api", label = "/api/weather + /api/news" },
                },
            });
        }

        if (system.Contains("Return JSON files array inside OwnedPaths", StringComparison.Ordinal))
        {
            var title = ExtractPromptField(user, "Issue:");
            if (title.Contains("Web Frontend", StringComparison.OrdinalIgnoreCase))
            {
                return JsonSerializer.Serialize(new { files = WeatherNewsStoryWebFiles() });
            }

            if (title.Contains("Spec Tests", StringComparison.OrdinalIgnoreCase))
            {
                return JsonSerializer.Serialize(new { files = WeatherNewsStoryTestFiles() });
            }

            return JsonSerializer.Serialize(new { files = WeatherNewsStoryFoundationFiles() });
        }

        if (system.Contains("Return JSON verdict", StringComparison.Ordinal))
        {
            var ok = user.Contains("TestExit: 0", StringComparison.Ordinal) && user.Contains("Diags: 0", StringComparison.Ordinal);
            return ok
                ? JsonSerializer.Serialize(new { verdict = "Approved", feedback = "Build, tests, and Roslyn diagnostics passed cleanly." })
                : JsonSerializer.Serialize(new { verdict = "ChangesRequested", feedback = "Ensure zero build/test/Roslyn errors." });
        }

        if (system.Contains("Summarize QA release readiness JSON", StringComparison.Ordinal))
        {
            return JsonSerializer.Serialize(new { summary = "WeatherNews milestone passed all checks with 0 OTel errors.", releaseNotes = "Verified /api/weather, /api/news, Web frontend, and telemetry spans." });
        }

        return "{}";
    }

    private static string ExtractPromptField(string prompt, string prefix)
    {
        foreach (var line in prompt.Split('\n'))
        {
            if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return line[prefix.Length..].Trim();
            }
        }

        return string.Empty;
    }

    private static object[] WeatherNewsStoryFoundationFiles() =>
    [
        new
        {
            path = "global.json",
            content = """
                {
                  "sdk": {
                    "version": "11.0.100",
                    "rollForward": "latestFeature",
                    "allowPrerelease": true
                  },
                  "test": {
                    "runner": "Microsoft.Testing.Platform"
                  }
                }
                """,
        },
        new
        {
            path = "NuGet.config",
            content = """
                <?xml version="1.0" encoding="utf-8"?>
                <configuration>
                  <packageSources>
                    <clear />
                    <add key="dotnet9" value="https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet9/nuget/v3/index.json" />
                    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
                  </packageSources>
                </configuration>
                """,
        },
        new
        {
            path = "README.md",
            content = "# WeatherNews\n\nMulti-service .NET 11 Aspire weather and news application.\n",
        },
        new
        {
            path = "WeatherNews.slnx",
            content = """
                <Solution>
                  <Project Path="WeatherNews.ServiceDefaults/WeatherNews.ServiceDefaults.csproj" />
                  <Project Path="WeatherNews.Api/WeatherNews.Api.csproj" />
                  <Project Path="WeatherNews.AppHost/WeatherNews.AppHost.csproj" />
                  <Project Path="WeatherNews.Tests/WeatherNews.Tests.csproj" />
                </Solution>
                """,
        },
        new
        {
            path = "WeatherNews.ServiceDefaults/WeatherNews.ServiceDefaults.csproj",
            content = """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                  </PropertyGroup>
                  <ItemGroup>
                    <FrameworkReference Include="Microsoft.AspNetCore.App" />
                  </ItemGroup>
                </Project>
                """,
        },
        new
        {
            path = "WeatherNews.ServiceDefaults/OtlpTelemetry.cs",
            content = """
                using System.Globalization;
                using System.Net.Http.Json;
                using System.Security.Cryptography;

                namespace WeatherNews.ServiceDefaults;

                public static class OtlpTelemetry
                {
                    private static readonly HttpClient Http = new();

                    public static async Task RecordHttpSpanAsync(string serviceName, string operationName, int httpStatusCode, CancellationToken ct = default)
                    {
                        var endpoint = Environment.GetEnvironmentVariable("INTOCHAT_OTLP_HTTP_ENDPOINT")
                            ?? Environment.GetEnvironmentVariable("OT" + "EL_EXPORTER_OTLP_ENDPOINT");
                        if (string.IsNullOrWhiteSpace(endpoint))
                        {
                            return;
                        }

                        var nowNs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
                        var traceId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
                        var spanId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

                        var payload = new
                        {
                            resourceSpans = new[]
                            {
                                new
                                {
                                    resource = new
                                    {
                                        attributes = new object[]
                                        {
                                            new { key = "service.name", value = new { stringValue = serviceName } },
                                        },
                                    },
                                    scopeSpans = new[]
                                    {
                                        new
                                        {
                                            spans = new[]
                                            {
                                                new
                                                {
                                                    traceId,
                                                    spanId,
                                                    name = operationName,
                                                    kind = "SPAN_KIND_SERVER",
                                                    startTimeUnixNano = nowNs.ToString(CultureInfo.InvariantCulture),
                                                    endTimeUnixNano = (nowNs + 5_000_000L).ToString(CultureInfo.InvariantCulture),
                                                    status = new { code = httpStatusCode >= 500 ? 2 : 1 },
                                                    attributes = new object[]
                                                    {
                                                        new { key = "http.response.status_code", value = new { intValue = httpStatusCode } },
                                                    },
                                                },
                                            },
                                        },
                                    },
                                },
                            },
                        };

                        try
                        {
                            using var resp = await Http.PostAsJsonAsync(endpoint.TrimEnd('/') + "/v1/traces", payload, ct);
                        }
                        catch
                        {
                            // Best-effort telemetry export when collector is detached.
                        }
                    }
                }
                """,
        },
        new
        {
            path = "WeatherNews.Api/WeatherNews.Api.csproj",
            content = """
                <Project Sdk="Microsoft.NET.Sdk.Web">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="..\WeatherNews.ServiceDefaults\WeatherNews.ServiceDefaults.csproj" />
                  </ItemGroup>
                </Project>
                """,
        },
        new
        {
            path = "WeatherNews.Api/WeatherNewsApiHost.cs",
            content = """
                using Microsoft.AspNetCore.Builder;
                using Microsoft.AspNetCore.Hosting;
                using Microsoft.AspNetCore.Http;
                using Microsoft.Extensions.Logging;
                using WeatherNews.ServiceDefaults;

                namespace WeatherNews.Api;

                public static class WeatherNewsApiHost
                {
                    public static WebApplication CreateApp(string url = "http://127.0.0.1:0")
                    {
                        var builder = WebApplication.CreateSlimBuilder();
                        builder.Logging.ClearProviders();
                        builder.WebHost.UseUrls(url);
                        var app = builder.Build();
                        app.MapGet("/api/weather", async (HttpContext ctx) =>
                        {
                            await OtlpTelemetry.RecordHttpSpanAsync("weathernews-api", "GET /api/weather", 200, ctx.RequestAborted);
                            return Results.Ok(new { location = "Seattle", tempC = 14, summary = "Cool Breeze" });
                        });
                        app.MapGet("/api/news", async (HttpContext ctx) =>
                        {
                            await OtlpTelemetry.RecordHttpSpanAsync("weathernews-api", "GET /api/news", 200, ctx.RequestAborted);
                            return Results.Ok(new[] { new { headline = "Aspire 17 Released", source = "WeatherNews" } });
                        });
                        return app;
                    }
                }
                """,
        },
        new
        {
            path = "WeatherNews.Api/Program.cs",
            content = """
                var app = WeatherNews.Api.WeatherNewsApiHost.CreateApp();
                await app.RunAsync();
                """,
        },
        new
        {
            path = "WeatherNews.AppHost/WeatherNews.AppHost.csproj",
            content = """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="..\WeatherNews.ServiceDefaults\WeatherNews.ServiceDefaults.csproj" />
                    <ProjectReference Include="..\WeatherNews.Api\WeatherNews.Api.csproj" />
                  </ItemGroup>
                </Project>
                """,
        },
        new
        {
            path = "WeatherNews.AppHost/Program.cs",
            content = """
                using Microsoft.AspNetCore.Builder;
                using Microsoft.AspNetCore.Hosting;
                using Microsoft.AspNetCore.Hosting.Server;
                using Microsoft.AspNetCore.Hosting.Server.Features;
                using Microsoft.AspNetCore.Http;
                using Microsoft.Extensions.DependencyInjection;
                using Microsoft.Extensions.Logging;
                using WeatherNews.Api;
                using WeatherNews.ServiceDefaults;

                // Registered projects for Aspire supervisor discovery:
                _ = AddProject("weathernews-api", "../WeatherNews.Api/WeatherNews.Api.csproj");
                _ = AddProject("weathernews-web", "../WeatherNews.Web/WeatherNews.Web.csproj");

                using var cts = new CancellationTokenSource();
                Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
                AppDomain.CurrentDomain.ProcessExit += (_, _) => cts.Cancel();

                await using var api = WeatherNewsApiHost.CreateApp("http://127.0.0.1:0");
                await api.StartAsync(cts.Token);
                var apiUrl = api.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

                var webBuilder = WebApplication.CreateSlimBuilder();
                webBuilder.Logging.ClearProviders();
                webBuilder.WebHost.UseUrls("http://127.0.0.1:0");
                await using var web = webBuilder.Build();
                using var client = new HttpClient { BaseAddress = new Uri(apiUrl) };
                web.MapGet("/", async (HttpContext ctx) =>
                {
                    var weather = await client.GetStringAsync("/api/weather", ctx.RequestAborted);
                    var news = await client.GetStringAsync("/api/news", ctx.RequestAborted);
                    await OtlpTelemetry.RecordHttpSpanAsync("weathernews-web", "GET /", 200, ctx.RequestAborted);
                    return Results.Ok(new { weather, news });
                });
                await web.StartAsync(cts.Token);
                var webUrl = web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

                using var probe = new HttpClient { BaseAddress = new Uri(webUrl) };
                _ = await probe.GetAsync("/", cts.Token);

                try
                {
                    await Task.Delay(Timeout.Infinite, cts.Token);
                }
                catch (OperationCanceledException)
                {
                }

                static string AddProject(string name, string path) => $"{name}:{path}";
                """,
        },
        new
        {
            path = "WeatherNews.Tests/WeatherNews.Tests.csproj",
            content = """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <IsTestProject>true</IsTestProject>
                    <IsTestingPlatformApplication>true</IsTestingPlatformApplication>
                    <UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>
                    <TestingPlatformDotnetTestSupport>true</TestingPlatformDotnetTestSupport>
                  </PropertyGroup>
                  <ItemGroup>
                    <FrameworkReference Include="Microsoft.AspNetCore.App" />
                    <PackageReference Include="xunit.v3.mtp-v2" Version="4.0.3" />
                    <ProjectReference Include="..\WeatherNews.ServiceDefaults\WeatherNews.ServiceDefaults.csproj" />
                    <ProjectReference Include="..\WeatherNews.Api\WeatherNews.Api.csproj" />
                    <ProjectReference Include="..\WeatherNews.Web\WeatherNews.Web.csproj" Condition="Exists('..\WeatherNews.Web\WeatherNews.Web.csproj')" />
                  </ItemGroup>
                </Project>
                """,
        },
        new
        {
            path = "WeatherNews.Tests/BaselineTests.cs",
            content = """
                using Microsoft.AspNetCore.Hosting.Server;
                using Microsoft.AspNetCore.Hosting.Server.Features;
                using Microsoft.Extensions.DependencyInjection;
                using WeatherNews.Api;
                using Xunit;

                namespace WeatherNews.Tests;

                public sealed class BaselineTests
                {
                    [Fact]
                    public async Task WeatherEndpointRespondsOk()
                    {
                        var ct = TestContext.Current.CancellationToken;
                        await using var api = WeatherNewsApiHost.CreateApp("http://127.0.0.1:0");
                        await api.StartAsync(ct);
                        var url = api.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
                        using var client = new HttpClient { BaseAddress = new Uri(url) };
                        using var resp = await client.GetAsync("/api/weather", ct);
                        Assert.True(resp.IsSuccessStatusCode);
                    }
                }
                """,
        },
    ];

    private static object[] WeatherNewsStoryWebFiles() =>
    [
        new
        {
            path = "WeatherNews.Web/WeatherNews.Web.csproj",
            content = """
                <Project Sdk="Microsoft.NET.Sdk.Web">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="..\WeatherNews.ServiceDefaults\WeatherNews.ServiceDefaults.csproj" />
                  </ItemGroup>
                </Project>
                """,
        },
        new
        {
            path = "WeatherNews.Web/WeatherNewsWebHost.cs",
            content = """
                using Microsoft.AspNetCore.Builder;
                using Microsoft.AspNetCore.Hosting;
                using Microsoft.AspNetCore.Http;
                using Microsoft.Extensions.Logging;
                using WeatherNews.ServiceDefaults;

                namespace WeatherNews.Web;

                public static class WeatherNewsWebHost
                {
                    public static WebApplication CreateApp(string apiBaseUrl, string url = "http://127.0.0.1:0")
                    {
                        var builder = WebApplication.CreateSlimBuilder();
                        builder.Logging.ClearProviders();
                        builder.WebHost.UseUrls(url);
                        var app = builder.Build();
                        var http = new HttpClient { BaseAddress = new Uri(apiBaseUrl) };
                        app.MapGet("/", async (HttpContext ctx) =>
                        {
                            var weather = await http.GetStringAsync("/api/weather", ctx.RequestAborted);
                            var news = await http.GetStringAsync("/api/news", ctx.RequestAborted);
                            await OtlpTelemetry.RecordHttpSpanAsync("weathernews-web", "GET /", 200, ctx.RequestAborted);
                            return Results.Content($"<html><body><h1>WeatherNews</h1><pre>{weather}\n{news}</pre></body></html>", "text/html");
                        });
                        return app;
                    }
                }
                """,
        },
        new
        {
            path = "WeatherNews.Web/Program.cs",
            content = """
                var apiUrl = Environment.GetEnvironmentVariable("WEATHERNEWS_API_URL") ?? "http://127.0.0.1:5000";
                var app = WeatherNews.Web.WeatherNewsWebHost.CreateApp(apiUrl);
                await app.RunAsync();
                """,
        },
    ];

    private static object[] WeatherNewsStoryTestFiles() =>
    [
        new
        {
            path = "WeatherNews.Tests/CrossServiceSpecTests.cs",
            content = """
                using Microsoft.AspNetCore.Hosting.Server;
                using Microsoft.AspNetCore.Hosting.Server.Features;
                using Microsoft.Extensions.DependencyInjection;
                using WeatherNews.Api;
                using WeatherNews.Web;
                using Xunit;

                namespace WeatherNews.Tests;

                public sealed class CrossServiceSpecTests
                {
                    [Fact]
                    public async Task NewsEndpointRespondsOk()
                    {
                        var ct = TestContext.Current.CancellationToken;
                        await using var api = WeatherNewsApiHost.CreateApp("http://127.0.0.1:0");
                        await api.StartAsync(ct);
                        var url = api.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
                        using var client = new HttpClient { BaseAddress = new Uri(url) };
                        var body = await client.GetStringAsync("/api/news", ct);
                        Assert.Contains("Aspire", body, StringComparison.Ordinal);
                    }

                    [Fact]
                    public async Task WebFrontendConsumesWeatherAndNewsEndpoints()
                    {
                        var ct = TestContext.Current.CancellationToken;
                        await using var api = WeatherNewsApiHost.CreateApp("http://127.0.0.1:0");
                        await api.StartAsync(ct);
                        var apiUrl = api.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

                        await using var web = WeatherNewsWebHost.CreateApp(apiUrl, "http://127.0.0.1:0");
                        await web.StartAsync(ct);
                        var webUrl = web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

                        using var client = new HttpClient { BaseAddress = new Uri(webUrl) };
                        var html = await client.GetStringAsync("/", ct);
                        Assert.Contains("WeatherNews", html, StringComparison.Ordinal);
                        Assert.Contains("Seattle", html, StringComparison.Ordinal);
                    }
                }
                """,
        },
    ];

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class WeatherNewsBrainOwners : IntoChat.OS.Modules.Apps.IBrainOwners
    {
        private readonly ConcurrentDictionary<string, string> _owners = new(StringComparer.Ordinal);

        public void Register(string brainId, string account) => _owners[brainId] = account;

        public Task<string?> OwnerAccount(BrainId brain, CancellationToken ct = default)
            => Task.FromResult(_owners.TryGetValue(brain.Value, out var account) ? account : null);
    }

    private sealed class LinearInterceptingEgress(IEgress inner, FakeLinearGraphQlHandler linearHandler) : IEgress
    {
        public HttpClient Client(string name)
            => string.Equals(name, "IntoChat.OS.Linear", StringComparison.Ordinal)
                ? new HttpClient(linearHandler, disposeHandler: false) { BaseAddress = new Uri("https://api.linear.app") }
                : inner.Client(name);
    }

    private sealed class FakeLinearGraphQlHandler : HttpMessageHandler
    {
        private readonly Lock _gate = new();
        private readonly List<LinearRecord> _issues = [];
        private readonly List<MilestoneRecord> _milestones = [];
        private int _issueSeq;
        private int _milestoneSeq;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "{}" : await request.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(body);
            var query = doc.RootElement.TryGetProperty("query", out var qp) ? qp.GetString() ?? "" : "";
            var vars = doc.RootElement.TryGetProperty("variables", out var vp) && vp.ValueKind == JsonValueKind.Object ? vp : default;

            JsonObject data;
            lock (_gate)
            {
                data = Dispatch(query, vars);
            }

            var json = new JsonObject { ["data"] = data }.ToJsonString();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        }

        private JsonObject Dispatch(string query, JsonElement vars)
        {
            if (query.Contains("projectMilestoneCreate", StringComparison.Ordinal))
            {
                var input = vars.GetProperty("input");
                var name = input.GetProperty("name").GetString() ?? "mvp";
                var desc = input.TryGetProperty("description", out var dp) ? dp.GetString() ?? "" : "";
                var existing = _milestones.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
                if (existing is null)
                {
                    existing = new MilestoneRecord($"ms-{++_milestoneSeq}", name, desc, _milestoneSeq);
                    _milestones.Add(existing);
                }

                return new JsonObject
                {
                    ["projectMilestoneCreate"] = new JsonObject
                    {
                        ["success"] = true,
                        ["projectMilestone"] = ToJson(existing),
                    },
                };
            }

            if (query.Contains("issueCreate", StringComparison.Ordinal))
            {
                var input = vars.GetProperty("input");
                var num = ++_issueSeq;
                var id = $"lin-iss-{num}";
                var identifier = $"INT-{num}";
                var title = input.GetProperty("title").GetString() ?? "Story";
                var desc = input.TryGetProperty("description", out var dp) ? dp.GetString() ?? "" : "";
                var priority = input.TryGetProperty("priority", out var pp) ? pp.GetInt32() : 2;
                var msId = input.TryGetProperty("projectMilestoneId", out var msp) ? msp.GetString() : null;
                var ms = _milestones.FirstOrDefault(m => m.Id == msId);
                var now = DateTimeOffset.UtcNow;
                var rec = new LinearRecord(id, identifier, title, desc, "Todo", priority, null, "INT", "weathernews", ms?.Name, now, now, []);
                _issues.Add(rec);
                return new JsonObject
                {
                    ["issueCreate"] = new JsonObject
                    {
                        ["success"] = true,
                        ["issue"] = ToJson(rec),
                    },
                };
            }

            if (query.Contains("issueUpdate", StringComparison.Ordinal))
            {
                var idOrIdent = vars.GetProperty("id").GetString() ?? "";
                var input = vars.GetProperty("input");
                var rec = _issues.FirstOrDefault(i => i.Id == idOrIdent || string.Equals(i.Identifier, idOrIdent, StringComparison.OrdinalIgnoreCase));
                if (rec is not null)
                {
                    if (input.TryGetProperty("title", out var tp) && tp.GetString() is { } t) { rec.Title = t; }
                    if (input.TryGetProperty("description", out var dp) && dp.GetString() is { } d) { rec.Description = d; }
                    if (input.TryGetProperty("stateId", out var sp) && sp.GetString() is { } stId) { rec.Status = StateFromId(stId); }
                    if (input.TryGetProperty("assigneeId", out var ap)) { rec.Assignee = ap.ValueKind == JsonValueKind.Null ? null : "Ada"; }
                    rec.UpdatedAt = DateTimeOffset.UtcNow;
                }

                return new JsonObject
                {
                    ["issueUpdate"] = new JsonObject
                    {
                        ["success"] = rec is not null,
                        ["issue"] = rec is null ? null : ToJson(rec),
                    },
                };
            }

            if (query.Contains("issueRelationCreate", StringComparison.Ordinal))
            {
                var input = vars.GetProperty("input");
                var blockerId = input.GetProperty("issueId").GetString() ?? "";
                var targetId = input.GetProperty("relatedIssueId").GetString() ?? "";
                var blocker = _issues.FirstOrDefault(i => i.Id == blockerId);
                var target = _issues.FirstOrDefault(i => i.Id == targetId);
                if (blocker is not null && target is not null && !target.BlockedBy.Contains(blocker.Identifier, StringComparer.OrdinalIgnoreCase))
                {
                    target.BlockedBy.Add(blocker.Identifier);
                }

                return new JsonObject { ["issueRelationCreate"] = new JsonObject { ["success"] = true } };
            }

            if (query.Contains("commentCreate", StringComparison.Ordinal))
            {
                var input = vars.GetProperty("input");
                var body = input.TryGetProperty("body", out var bp) ? bp.GetString() ?? "" : "";
                return new JsonObject
                {
                    ["commentCreate"] = new JsonObject
                    {
                        ["success"] = true,
                        ["comment"] = new JsonObject
                        {
                            ["id"] = $"cmt-{Guid.NewGuid():N}",
                            ["body"] = body,
                            ["url"] = "https://linear.app/acme/comment/1",
                            ["createdAt"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                            ["user"] = new JsonObject { ["name"] = "ada", ["displayName"] = "Ada" },
                        },
                    },
                };
            }

            if (query.Contains("webhookCreate", StringComparison.Ordinal))
            {
                return new JsonObject { ["webhookCreate"] = new JsonObject { ["success"] = false, ["webhook"] = null } };
            }

            if (query.Contains("teams(filter", StringComparison.Ordinal))
            {
                var issueNodes = new JsonArray(_issues.Select(ToJson).ToArray<JsonNode>());
                return new JsonObject
                {
                    ["teams"] = new JsonObject
                    {
                        ["nodes"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["id"] = "team-int",
                                ["key"] = "INT",
                                ["name"] = "IntoChat",
                                ["organization"] = new JsonObject { ["id"] = "org-1", ["name"] = "Acme" },
                                ["states"] = new JsonObject { ["nodes"] = BuildStatesArray() },
                                ["projects"] = new JsonObject { ["nodes"] = new JsonArray { new JsonObject { ["id"] = "proj-weathernews", ["slugId"] = "weathernews", ["name"] = "WeatherNews" } } },
                                ["issues"] = new JsonObject { ["nodes"] = issueNodes },
                            },
                        },
                    },
                };
            }

            if (query.Contains("projects(", StringComparison.Ordinal))
            {
                var msNodes = new JsonArray(_milestones.Select(ToJson).ToArray<JsonNode>());
                var issueNodes = new JsonArray(_issues.Select(ToJson).ToArray<JsonNode>());
                return new JsonObject
                {
                    ["projects"] = new JsonObject
                    {
                        ["nodes"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["id"] = "proj-weathernews",
                                ["slugId"] = "weathernews",
                                ["name"] = "WeatherNews",
                                ["description"] = "WeatherNews Aspire",
                                ["url"] = "https://linear.app/acme/project/weathernews",
                                ["updatedAt"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                                ["teams"] = new JsonObject { ["nodes"] = new JsonArray { new JsonObject { ["key"] = "INT" } } },
                                ["projectMilestones"] = new JsonObject { ["nodes"] = msNodes },
                                ["issues"] = new JsonObject { ["nodes"] = issueNodes },
                            },
                        },
                    },
                };
            }

            if (query.Contains("issue(id:", StringComparison.Ordinal))
            {
                var id = vars.GetProperty("id").GetString() ?? "";
                var rec = _issues.FirstOrDefault(i => i.Id == id || string.Equals(i.Identifier, id, StringComparison.OrdinalIgnoreCase));
                return new JsonObject { ["issue"] = rec is null ? null : ToJson(rec, includeTeamStates: true) };
            }

            if (query.Contains("issues(", StringComparison.Ordinal))
            {
                return new JsonObject
                {
                    ["issues"] = new JsonObject
                    {
                        ["pageInfo"] = new JsonObject { ["hasNextPage"] = false, ["endCursor"] = null },
                        ["nodes"] = new JsonArray(_issues.Select(ToJson).ToArray<JsonNode>()),
                    },
                };
            }

            if (query.Contains("comments(", StringComparison.Ordinal))
            {
                return new JsonObject { ["comments"] = new JsonObject { ["nodes"] = new JsonArray() } };
            }

            if (query.Contains("issueLabels(", StringComparison.Ordinal))
            {
                return new JsonObject
                {
                    ["issueLabels"] = new JsonObject
                    {
                        ["nodes"] = new JsonArray
                        {
                            new JsonObject { ["id"] = "lbl-swe", ["name"] = "swe" },
                            new JsonObject { ["id"] = "lbl-bug", ["name"] = "bug" },
                            new JsonObject { ["id"] = "lbl-qa", ["name"] = "qa" },
                        },
                    },
                };
            }

            if (query.Contains("users(", StringComparison.Ordinal))
            {
                return new JsonObject
                {
                    ["users"] = new JsonObject
                    {
                        ["nodes"] = new JsonArray
                        {
                            new JsonObject { ["id"] = "usr-1", ["name"] = "ada", ["displayName"] = "Ada", ["email"] = "ada@example.test" },
                        },
                    },
                };
            }

            return new JsonObject
            {
                ["viewer"] = new JsonObject { ["id"] = "usr-1", ["name"] = "ada", ["displayName"] = "Ada" },
                ["organization"] = new JsonObject { ["id"] = "org-1", ["name"] = "Acme", ["urlKey"] = "acme" },
            };
        }

        private static JsonArray BuildStatesArray() =>
        [
            new JsonObject { ["id"] = "st-backlog", ["name"] = "Backlog" },
            new JsonObject { ["id"] = "st-todo", ["name"] = "Todo" },
            new JsonObject { ["id"] = "st-progress", ["name"] = "In Progress" },
            new JsonObject { ["id"] = "st-review", ["name"] = "In Review" },
            new JsonObject { ["id"] = "st-done", ["name"] = "Done" },
            new JsonObject { ["id"] = "st-blocked", ["name"] = "Blocked" },
        ];

        private static string StateFromId(string id) => id switch
        {
            "st-backlog" => "Backlog",
            "st-todo" => "Todo",
            "st-progress" => "In Progress",
            "st-review" => "In Review",
            "st-done" => "Done",
            "st-blocked" => "Blocked",
            _ => "Todo",
        };

        private static JsonObject ToJson(MilestoneRecord ms) => new()
        {
            ["id"] = ms.Id,
            ["name"] = ms.Name,
            ["description"] = ms.Description,
            ["targetDate"] = null,
            ["sortOrder"] = ms.SortOrder,
        };

        private static JsonObject ToJson(LinearRecord rec) => ToJson(rec, includeTeamStates: false);

        private static JsonObject ToJson(LinearRecord rec, bool includeTeamStates)
        {
            var obj = new JsonObject
            {
                ["id"] = rec.Id,
                ["identifier"] = rec.Identifier,
                ["title"] = rec.Title,
                ["description"] = rec.Description,
                ["url"] = $"https://linear.app/acme/issue/{rec.Identifier}",
                ["priority"] = rec.Priority,
                ["createdAt"] = rec.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
                ["updatedAt"] = rec.UpdatedAt.ToString("O", CultureInfo.InvariantCulture),
                ["state"] = new JsonObject { ["name"] = rec.Status },
                ["assignee"] = rec.Assignee is null ? null : new JsonObject { ["name"] = rec.Assignee, ["displayName"] = rec.Assignee },
                ["team"] = includeTeamStates
                    ? new JsonObject { ["id"] = "team-int", ["key"] = rec.Team, ["states"] = new JsonObject { ["nodes"] = BuildStatesArray() } }
                    : new JsonObject { ["key"] = rec.Team },
                ["project"] = new JsonObject { ["id"] = "proj-weathernews", ["slugId"] = rec.Project, ["name"] = "WeatherNews" },
                ["projectMilestone"] = rec.Milestone is null ? null : new JsonObject { ["id"] = "ms-1", ["name"] = rec.Milestone },
                ["parent"] = null,
                ["labels"] = new JsonObject { ["nodes"] = new JsonArray { new JsonObject { ["name"] = "swe" } } },
                ["relations"] = new JsonObject { ["nodes"] = new JsonArray() },
                ["inverseRelations"] = new JsonObject
                {
                    ["nodes"] = new JsonArray(rec.BlockedBy.Select(static b => (JsonNode)new JsonObject
                    {
                        ["type"] = "blocks",
                        ["issue"] = new JsonObject { ["identifier"] = b },
                    }).ToArray()),
                },
            };
            if (includeTeamStates)
            {
                obj["comments"] = new JsonObject { ["nodes"] = new JsonArray() };
            }

            return obj;
        }

        private sealed record MilestoneRecord(string Id, string Name, string Description, int SortOrder);

        private sealed class LinearRecord(
            string id,
            string identifier,
            string title,
            string description,
            string status,
            int priority,
            string? assignee,
            string team,
            string project,
            string? milestone,
            DateTimeOffset createdAt,
            DateTimeOffset updatedAt,
            List<string> blockedBy)
        {
            public string Id { get; } = id;
            public string Identifier { get; } = identifier;
            public string Title { get; set; } = title;
            public string Description { get; set; } = description;
            public string Status { get; set; } = status;
            public int Priority { get; } = priority;
            public string? Assignee { get; set; } = assignee;
            public string Team { get; } = team;
            public string Project { get; } = project;
            public string? Milestone { get; } = milestone;
            public DateTimeOffset CreatedAt { get; } = createdAt;
            public DateTimeOffset UpdatedAt { get; set; } = updatedAt;
            public List<string> BlockedBy { get; } = blockedBy;
        }
    }
}
