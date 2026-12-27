using System.Text.Json;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class V16Slice08McpTelemetryDurabilityFacts
{
    private const string ScreenshotDir =
        @"C:\Users\vhorb\.gemini\antigravity\brain\47686ee7-f595-4d0d-9a21-217dcbbc6a57\scratch\.agents\v16-delivery\screenshots\slice_08";

    [Fact]
    public async Task ProductivitySuiteFiveAppsPersistAcrossRestartWithZeroErrorsAndWin32Screenshots()
    {
        var ct = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(ScreenshotDir);

        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
        using var durableHome = new TestHome();
        var extraConfig = new Dictionary<string, string?>
        {
            ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
            ["IntoChatOS:Storage:Provider"] = "sqlite",
            ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
        };
        var dbPath = Path.Combine(durableHome.Path, "state", "orleans.db");

        await using (var kernel1 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = durableHome,
                KeepHomeOnDispose = true,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct))
        {
            await using var mcp1 = await CreateMcpClientAsync(kernel1, ct);

            using var listDoc = await CallToolJsonAsync(mcp1, "screen_list", new Dictionary<string, object?>(), ct);
            var appIds = listDoc.RootElement.EnumerateArray()
                .Select(static e => e.GetProperty("appId").GetString() ?? "")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var expected in new[] { "notes", "tasks", "spaces", "markdraw", "calculator" })
            {
                Assert.Contains(expected, appIds);
            }

            // 1. Notes: rename tab "Architecture" -> "OS Architecture", open "/" slash menu
            using (var notesRead = await CallToolJsonAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "notes" }, ct))
            {
                Assert.DoesNotContain("\"kind\":\"emptyState\"", notesRead.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var notesRename = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "notes",
                ["key"] = "inline:rename-notebook",
                ["value"] = "OS Architecture",
            }, ct))
            {
                Assert.Contains("OS Architecture", notesRename.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var slashOpen = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "notes",
                ["key"] = "btn:toggle-slash-menu",
            }, ct))
            {
                Assert.Contains("Ask Assistant to Draft", slashOpen.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            // 2. Tasks: add task "Verify UI v5", switch to Kanban, open drawer, delegate to Assistant
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "tasks",
                ["key"] = "textbox:add-task",
                ["value"] = "Verify UI v5",
            }, ct)) { }
            using (var addedTask = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "tasks",
                ["key"] = "btn:add-task",
            }, ct))
            {
                var raw = addedTask.RootElement.GetRawText();
                Assert.Contains("Verify UI v5", raw, StringComparison.Ordinal);
                Assert.Contains("drawer:task-detail", raw, StringComparison.Ordinal);
            }
            using (var kanban = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "tasks",
                ["key"] = "tabs:tasks-view",
                ["value"] = "kanban",
            }, ct))
            {
                Assert.Contains("Kanban Board", kanban.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var delegated = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "tasks",
                ["key"] = "btn:delegate-assistant",
            }, ct))
            {
                Assert.Contains("Delegated", delegated.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            // 3. Spaces: send message in #design-v5, open Invite People modal
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "spaces",
                ["key"] = "textbox:space-message",
                ["value"] = "Slice 08 Spaces E2EE check @Ino",
            }, ct)) { }
            using (var sentMsg = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "spaces",
                ["key"] = "btn:send-space-message",
            }, ct))
            {
                var raw = sentMsg.RootElement.GetRawText();
                Assert.Contains("Slice 08 Spaces E2EE check", raw, StringComparison.Ordinal);
                Assert.Contains("SharedRoomOnly", raw, StringComparison.Ordinal);
            }
            using (var inviteModal = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "spaces",
                ["key"] = "btn:invite-people",
            }, ct))
            {
                var raw = inviteModal.RootElement.GetRawText();
                Assert.Contains("modal:invite-people", raw, StringComparison.Ordinal);
                Assert.Contains("intochat://space/join?space=", raw, StringComparison.Ordinal);
            }

            // 4. Markdraw: add node and verify monotonic Revision #2 + SVG
            using (var markdrawAdded = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "markdraw",
                ["key"] = "btn:markdraw-add-node",
            }, ct))
            {
                var raw = markdrawAdded.RootElement.GetRawText().Replace("\\u003C", "<", StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Revision #2", raw, StringComparison.Ordinal);
                Assert.Contains("<svg", raw, StringComparison.Ordinal);
            }

            // 5. Calculator: evaluate "(128 * 4) + 32" -> "544"
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "calculator",
                ["key"] = "textbox:calc-expression",
                ["value"] = "(128 * 4) + 32",
            }, ct)) { }
            using (var calcEval = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "calculator",
                ["key"] = "btn:calc-eval",
            }, ct))
            {
                Assert.Contains("544", calcEval.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            Assert.True(File.Exists(dbPath), $"Expected SQLite WAL database at {dbPath}");
            await kernel1.KillAsync(ct);
        }

        // Restart Kernel over the same SQLite WAL store and prove 100% state persistence
        await using (var kernel2 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = durableHome,
                KeepHomeOnDispose = false,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct))
        {
            await using var mcp2 = await CreateMcpClientAsync(kernel2, ct);

            using (var notesAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "notes" }, ct))
            {
                Assert.Contains("OS Architecture", notesAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var tasksAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "tasks" }, ct))
            {
                Assert.Contains("Verify UI v5", tasksAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var spacesAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "spaces" }, ct))
            {
                Assert.Contains("Slice 08 Spaces E2EE check", spacesAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var markdrawAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "markdraw" }, ct))
            {
                Assert.Contains("Revision #2", markdrawAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var calcAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "calculator" }, ct))
            {
                Assert.Contains("544", calcAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            if (OperatingSystem.IsWindows())
            {
                var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
                await using var desktop = new WindowsDesktopShellHarness();

                var captures = new (string App, string Title, string File)[]
                {
                    ("notes", "Notes — v1.6 Slice 08", "win32_notes.png"),
                    ("tasks", "Tasks — v1.6 Slice 08", "win32_tasks_kanban_drawer.png"),
                    ("spaces", "Spaces — v1.6 Slice 08", "win32_spaces_server.png"),
                    ("markdraw", "Markdraw — v1.6 Slice 08", "win32_markdraw_canvas.png"),
                    ("calculator", "Calculator — v1.6 Slice 08", "win32_calculator.png"),
                };

                foreach (var (app, title, file) in captures)
                {
                    var proc = desktop.StartWindow(exePath, kernel2, windowApp: app, windowTitle: title);
                    await Task.Delay(TimeSpan.FromMilliseconds(2200), ct);
                    var shot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                        proc,
                        Path.Combine(ScreenshotDir, file),
                        TimeSpan.FromSeconds(30),
                        ct);
                    Assert.True(shot.Width >= 400 && shot.Height >= 300 && shot.DistinctColors > 8, $"Screenshot {file} failed sanity check.");
                }
            }

            kernel2.AssertZeroConsoleErrors();
        }

        otlp.AssertZeroErrors(includeClientSpans: false);
    }

    private static Task<McpClient> CreateMcpClientAsync(KernelProcessHarness kernel, CancellationToken ct)
        => McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(kernel.BaseAddress, $"/brains/{kernel.Scope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, kernel.Client, ownsHttpClient: false),
            cancellationToken: ct);

    private static async Task<JsonDocument> CallToolJsonAsync(McpClient client, string name, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
    {
        var result = await client.CallToolAsync(name, arguments, cancellationToken: ct);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{name}' returned error: {text}");
        Assert.False(string.IsNullOrWhiteSpace(text), $"MCP tool '{name}' returned empty content.");
        return JsonDocument.Parse(text);
    }
}
