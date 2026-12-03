using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Kernel.Tests.E2E.Aspire;

[Trait("tier", "nightly")]
[Collection(OsAppHostCollection.Name)]
public sealed class SandboxContainerE2EFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task HardenedSandboxContainerExecutesTopLevelBehaviorScriptAndPersistsMemory()
    {
        await using var host = new OsAppHostFixture(
            [$"--{ModuleConfiguration.ModuleSection(SandboxModuleHosting.ModuleName)}:Enabled=true"],
            TimeSpan.FromSeconds(300));
        await host.InitializeAsync();
        await host.App.ResourceNotifications.WaitForResourceHealthyAsync(SandboxModuleHosting.ResourceName, Ct);

        var containerId = await FindRunningSandboxContainerIdAsync(Ct);
        Assert.False(string.IsNullOrWhiteSpace(containerId), "Expected running sandbox container in Docker.");

        var inspectJson = await RunDockerAsync(["inspect", containerId!], Ct);
        using var inspectDoc = JsonDocument.Parse(inspectJson);
        var container = inspectDoc.RootElement.EnumerateArray().First();
        Assert.True(container.GetProperty("State").GetProperty("Running").GetBoolean(), "Sandbox container must be running.");
        Assert.True(container.GetProperty("HostConfig").GetProperty("ReadonlyRootfs").GetBoolean(), "Sandbox container must run with --read-only rootfs.");

        var mounts = container.GetProperty("Mounts").EnumerateArray().ToArray();
        Assert.DoesNotContain(
            mounts,
            mount => string.Equals(mount.GetProperty("Type").GetString(), "bind", StringComparison.OrdinalIgnoreCase));

        const string scriptSource = """
            using IntoChat.OS.Modules.AI.Memory;

            var memory = Brain.Get<IMemory>();
            await memory.CaptureEpisode("container-sandbox-probe", $"pid={Environment.ProcessId}", importance: 7);
            """;
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(scriptSource)));

        var mountJson = await CallMcpToolTextAsync(
            host.Os,
            "/mcp/owner-person",
            id: 1,
            "neurons_call",
            new
            {
                contract = typeof(IBehaviorHost).FullName!,
                key = $"{host.Scope}/{IBehaviorHost.DefaultKey}",
                method = nameof(IBehaviorHost.Mount),
                arguments = JsonSerializer.Serialize(new
                {
                    scriptId = "container-probe",
                    csharpSource = scriptSource,
                    approvedSha256 = sha256,
                }),
            },
            Ct);
        using (var mountDoc = JsonDocument.Parse(mountJson))
        {
            Assert.True(mountDoc.RootElement.GetProperty("succeeded").GetBoolean(), mountJson);
        }

        MemorySnapshot? snapshot = null;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(20);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var readJson = await CallMcpToolTextAsync(
                host.Os,
                "/mcp/owner-person",
                id: 2,
                "neurons_call",
                new
                {
                    contract = typeof(IMemory).FullName!,
                    key = $"{host.Scope}/{IMemory.DefaultKey}",
                    method = nameof(IMemory.Read),
                    arguments = "{}",
                },
                Ct);
            snapshot = JsonSerializer.Deserialize<MemorySnapshot>(readJson, JsonSerializerOptions.Web);
            if (snapshot?.Episodes.Any(e => e.Agent == "container-sandbox-probe") == true)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), Ct);
        }

        Assert.NotNull(snapshot);
        var episode = Assert.Single(snapshot!.Episodes, e => e.Agent == "container-sandbox-probe");
        Assert.DoesNotContain($"pid={Environment.ProcessId}", episode.Summary, StringComparison.Ordinal);
    }

    private static async Task<string> CallMcpToolTextAsync(
        HttpClient client,
        string path,
        int id,
        string toolName,
        object arguments,
        CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync(
            path,
            new
            {
                jsonrpc = "2.0",
                id,
                method = "tools/call",
                @params = new { name = toolName, arguments },
            },
            ct);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.TryGetProperty("error", out var err))
        {
            throw new InvalidOperationException($"MCP error on '{toolName}': {err.GetRawText()}");
        }

        var content = doc.RootElement.GetProperty("result").GetProperty("content");
        return content[0].GetProperty("text").GetString() ?? string.Empty;
    }

    private static async Task<string?> FindRunningSandboxContainerIdAsync(CancellationToken ct)
    {
        var output = await RunDockerAsync(
            ["ps", "--filter", "status=running", "--filter", $"name={SandboxModuleHosting.ResourceName}", "--format", "{{.ID}}"],
            ct);
        return output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
    }

    private static async Task<string> RunDockerAsync(string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("docker")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start docker CLI.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"docker {string.Join(' ', args)} failed ({process.ExitCode}): {stderr}");
        }

        return stdout;
    }
}
