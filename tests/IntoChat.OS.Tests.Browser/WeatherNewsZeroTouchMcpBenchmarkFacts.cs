using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Debugger;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear;
using IntoChat.SoftwareEngineering;

namespace IntoChat.OS.Tests.Browser;

/// <summary>
/// End-to-end Zero-Touch MCP-only Software Engineering benchmark verifying that a greenfield multi-service
/// .NET Aspire application (<c>WeatherNews</c>) is planned, implemented across isolated git worktrees,
/// verified with Roslyn + Reqnroll BDD + live W3C OpenTelemetry cross-service spans, and merged to <c>main</c>
/// strictly over <c>/mcp</c> and <c>/mcp/owner-person</c> HTTP JSON-RPC.
/// </summary>
[Collection(nameof(Item350WebShellCollection))]
public sealed class WeatherNewsZeroTouchMcpBenchmarkFacts(Item350WebShellFixture host)
{
    [Fact]
    public async Task ZeroTouchMcpOnly_WeatherNewsAspireDelivery_ReachesMainWithZeroErrorsAndLiveOtelSpans()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempParentRoot = Path.Combine(Path.GetTempPath(), $"wn-mcp-{Guid.NewGuid():N}"[..18]);
        var isolatedWorkspaceRoot = Path.Combine(tempParentRoot, "WeatherNews");
        var rpcId = 0;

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
                "WeatherNews.Web frontend consuming the API, and WeatherNews.Tests with unit + Reqnroll BDD features).";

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
