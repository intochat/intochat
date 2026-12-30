using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using IntoChat.Kernel.Sandbox;
using IntoChat.Sandbox;
using IntoChat.Sdk.Sandbox.Wire;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.Tests.Unit.Sandbox;

public sealed class SandboxEnrollKeyAndPeVerificationFacts
{
    [Theory]
    [InlineData("Sandbox:EnrollKey", "canonical-secret-1")]
    [InlineData("IntoChatOS:Sandbox:EnrollKey", "kernel-secret-2")]
    [InlineData("INTOCHAT_SANDBOX_ENROLL_KEY", "env-secret-3")]
    public void KernelUrlPolicyReadsAllSupportedEnrollKeyConfigNames(string configKey, string secret)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [configKey] = secret })
            .Build();
        var policy = new KernelUrlPolicy(config);

        Assert.True(policy.HasEnrollKey);
        Assert.True(policy.ValidateEnrollKey(CreateContextWithHeader(secret)));
        Assert.False(policy.ValidateEnrollKey(CreateContextWithHeader("wrong-secret")));
        Assert.False(policy.ValidateEnrollKey(CreateContextWithHeader(string.Empty)));
        Assert.False(policy.ValidateEnrollKey(new DefaultHttpContext()));
    }

    [Fact]
    public void KernelUrlPolicyFallsThroughEmptyConfigKeyToNextConfiguredKey()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Sandbox:EnrollKey"] = "   ",
                ["IntoChatOS:Sandbox:EnrollKey"] = "fallback-secret",
            })
            .Build();
        var policy = new KernelUrlPolicy(config);

        Assert.True(policy.HasEnrollKey);
        Assert.True(policy.ValidateEnrollKey(CreateContextWithHeader("fallback-secret")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void KernelUrlPolicyFailsClosedWhenEnrollKeyIsMissingOrWhitespace(string? configuredKey)
    {
        var values = configuredKey is null
            ? new Dictionary<string, string?>()
            : new Dictionary<string, string?> { ["Sandbox:EnrollKey"] = configuredKey };
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        var policy = new KernelUrlPolicy(config);

        Assert.False(policy.HasEnrollKey);
        Assert.False(policy.ValidateEnrollKey(new DefaultHttpContext()));
        Assert.False(policy.ValidateEnrollKey(CreateContextWithHeader("any-key")));
    }

    [Fact]
    public async Task SandboxAppHostDeployAsyncRejectsAssembliesFailingPeAssemblyVerifier()
    {
        var ct = TestContext.Current.CancellationToken;
        using var httpClient = new HttpClient();
        var host = new SandboxAppHost(new SingleClientFactory(httpClient));

        // 1. Empty payload is rejected by PeAssemblyVerifier.
        var emptyEx = await Assert.ThrowsAsync<InvalidOperationException>(() => host.DeployAsync(
            new DeployAppRequest("brain-1", "bad-empty", "1.0.0", "d1", Convert.ToBase64String([])),
            ct));
        Assert.Contains("Assembly verification failed", emptyEx.Message, StringComparison.Ordinal);

        // 2. Non-PE garbage bytes are rejected by PeAssemblyVerifier before loading.
        var garbageEx = await Assert.ThrowsAsync<InvalidOperationException>(() => host.DeployAsync(
            new DeployAppRequest("brain-1", "bad-garbage", "1.0.0", "d2", Convert.ToBase64String(Encoding.UTF8.GetBytes("not-a-pe"))),
            ct));
        Assert.Contains("Assembly verification failed", garbageEx.Message, StringComparison.Ordinal);

        // 3. A real managed assembly referencing forbidden APIs / unadmitted assemblies is rejected.
        var forbiddenAssemblyBytes = await File.ReadAllBytesAsync(typeof(SandboxEnrollKeyAndPeVerificationFacts).Assembly.Location, ct);
        var forbiddenEx = await Assert.ThrowsAsync<InvalidOperationException>(() => host.DeployAsync(
            new DeployAppRequest("brain-1", "bad-assembly", "1.0.0", "d3", Convert.ToBase64String(forbiddenAssemblyBytes)),
            ct));
        Assert.Contains("Assembly verification failed", forbiddenEx.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SandboxAppHostDeployAsyncAcceptsValidCompiledAssemblyAndPreservesItWhenInvalidRedeployFails()
    {
        var ct = TestContext.Current.CancellationToken;
        var compiler = new SandboxScriptCompiler();
        var compile = compiler.Compile(new CompileScriptWireRequest(
            ScriptId: "valid-app",
            Files:
            [
                new SourceFileEntry(
                    "valid-app.cs",
                    """
                    public sealed class ValidAppBehavior
                    {
                        public string Ping() => "pong";
                    }
                    """),
            ],
            IsPackage: false));

        Assert.True(compile.Succeeded, string.Join("; ", compile.Errors));
        Assert.False(string.IsNullOrEmpty(compile.AssemblyBase64));

        using var httpClient = new HttpClient();
        var host = new SandboxAppHost(new SingleClientFactory(httpClient));

        var deployed = await host.DeployAsync(
            new DeployAppRequest("brain-1", "valid-app", "1.0.0", compile.Sha256, compile.AssemblyBase64!),
            ct);
        Assert.Equal("valid-app", deployed.AppKey);

        // Attempting to redeploy an invalid assembly must fail without unloading the existing valid app.
        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => host.DeployAsync(
            new DeployAppRequest("brain-1", "valid-app", "1.0.1", "bad", Convert.ToBase64String(Encoding.UTF8.GetBytes("bad-pe"))),
            ct));

        var dispatch = await host.DispatchAsync(
            new DispatchAppRequest("brain-1", "valid-app", "command", "Ping"),
            ct);
        Assert.True(dispatch.Handled, dispatch.Error);

        var unloaded = await host.UnloadAsync(new UnloadAppRequest("brain-1", "valid-app"));
        Assert.True(unloaded.Unloaded);
    }

    [Fact]
    public async Task LocalSandboxProcessHostSpawnsWorkerEnforcingEnrollKeyAuthentication()
    {
        var ct = TestContext.Current.CancellationToken;
        using var httpClient = new HttpClient();
        var factory = new SingleClientFactory(httpClient);
        await using var processHost = new LocalSandboxProcessHost(
            Options.Create(new SandboxOptions()),
            factory,
            NullLogger<LocalSandboxProcessHost>.Instance);

        var (workerUrl, enrollKey) = await processHost.EnsureWorkerAsync(ct);
        Assert.False(string.IsNullOrWhiteSpace(enrollKey));

        var evalRequest = new EvaluateRuleWireRequest(
            RuleId: "rule-auth-check",
            CSharpExpressionSource: "1 + 1",
            Seed: 42,
            ContextBindings: new Dictionary<string, string>(StringComparer.Ordinal));

        // Unauthenticated request without X-Sandbox-Enroll-Key must return 401 Unauthorized.
        using (var unauthResp = await httpClient.PostAsJsonAsync(
            $"{workerUrl}/rules/evaluate",
            evalRequest,
            SandboxWireJsonContext.Default.EvaluateRuleWireRequest,
            ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);
        }

        // Request with wrong X-Sandbox-Enroll-Key must return 401 Unauthorized.
        using (var wrongKeyReq = new HttpRequestMessage(HttpMethod.Post, $"{workerUrl}/rules/evaluate")
        {
            Content = JsonContent.Create(evalRequest, SandboxWireJsonContext.Default.EvaluateRuleWireRequest),
        })
        {
            wrongKeyReq.Headers.Add("X-Sandbox-Enroll-Key", "wrong-key");
            using var wrongKeyResp = await httpClient.SendAsync(wrongKeyReq, ct);
            Assert.Equal(HttpStatusCode.Unauthorized, wrongKeyResp.StatusCode);
        }

        // Request with matching X-Sandbox-Enroll-Key must succeed with 200 OK.
        using (var validKeyReq = new HttpRequestMessage(HttpMethod.Post, $"{workerUrl}/rules/evaluate")
        {
            Content = JsonContent.Create(evalRequest, SandboxWireJsonContext.Default.EvaluateRuleWireRequest),
        })
        {
            validKeyReq.Headers.Add("X-Sandbox-Enroll-Key", enrollKey);
            using var validKeyResp = await httpClient.SendAsync(validKeyReq, ct);
            Assert.Equal(HttpStatusCode.OK, validKeyResp.StatusCode);
        }

        // Authenticated /apps/deploy with a non-PE payload must return 400 BadRequest (not 500 or 200).
        using var badDeployReq = new HttpRequestMessage(HttpMethod.Post, $"{workerUrl}/apps/deploy")
        {
            Content = JsonContent.Create(
                new DeployAppRequest("brain-1", "bad-app", "1.0.0", "d1", Convert.ToBase64String(Encoding.UTF8.GetBytes("not-a-pe"))),
                SandboxWireJsonContext.Default.DeployAppRequest),
        };
        badDeployReq.Headers.Add("X-Sandbox-Enroll-Key", enrollKey);
        using var badDeployResp = await httpClient.SendAsync(badDeployReq, ct);
        Assert.Equal(HttpStatusCode.BadRequest, badDeployResp.StatusCode);
    }

    [Fact]
    public async Task SandboxWorkerWithTestOptInAndNoEnrollKeyStillFailsClosedWith401()
    {
        var ct = TestContext.Current.CancellationToken;
        var sandboxDll = Path.Combine(AppContext.BaseDirectory, "IntoChat.OS.Sandbox.dll");
        Assert.True(File.Exists(sandboxDll), $"Expected IntoChat.OS.Sandbox.dll at '{sandboxDll}'.");

        var port = AllocateFreePort();
        var workerUrl = $"http://127.0.0.1:{port}";
        var psi = new ProcessStartInfo("dotnet", $"\"{sandboxDll}\"")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.Environment["ASPNETCORE_URLS"] = workerUrl;
        psi.Environment.Remove("Sandbox__EnrollKey");
        psi.Environment.Remove("IntoChatOS__Sandbox__EnrollKey");
        psi.Environment.Remove("INTOCHAT_SANDBOX_ENROLL_KEY");
        psi.Environment["Sandbox__AllowMissingEnrollKeyForTests"] = "true";

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start IntoChat.OS.Sandbox.");
        try
        {
            using var httpClient = new HttpClient();
            var deadline = Stopwatch.StartNew();
            var ready = false;
            while (deadline.Elapsed < TimeSpan.FromSeconds(15))
            {
                if (proc.HasExited)
                {
                    Assert.Fail($"Worker exited unexpectedly with code {proc.ExitCode}.");
                }

                try
                {
                    using var health = await httpClient.GetAsync($"{workerUrl}/healthz", ct);
                    if (health.IsSuccessStatusCode)
                    {
                        ready = true;
                        break;
                    }
                }
                catch (HttpRequestException)
                {
                }

                await Task.Delay(100, ct);
            }

            Assert.True(ready, "Sandbox worker did not become ready with test opt-in enabled.");

            var evalRequest = new EvaluateRuleWireRequest(
                RuleId: "rule-fail-closed-check",
                CSharpExpressionSource: "1 + 1",
                Seed: 42,
                ContextBindings: new Dictionary<string, string>(StringComparer.Ordinal));

            using var resp = await httpClient.PostAsJsonAsync(
                $"{workerUrl}/rules/evaluate",
                evalRequest,
                SandboxWireJsonContext.Default.EvaluateRuleWireRequest,
                ct);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }
        finally
        {
            if (!proc.HasExited)
            {
                try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { /* already exited */ }
            }
        }
    }

    [Fact]
    public async Task SandboxWorkerFailsFastOnStartupWhenNoEnrollKeyIsConfigured()
    {
        var ct = TestContext.Current.CancellationToken;
        var sandboxDll = Path.Combine(AppContext.BaseDirectory, "IntoChat.OS.Sandbox.dll");
        Assert.True(File.Exists(sandboxDll), $"Expected IntoChat.OS.Sandbox.dll at '{sandboxDll}'.");

        var port = AllocateFreePort();
        var psi = new ProcessStartInfo("dotnet", $"\"{sandboxDll}\"")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{port}";
        psi.Environment.Remove("Sandbox__EnrollKey");
        psi.Environment.Remove("IntoChatOS__Sandbox__EnrollKey");
        psi.Environment.Remove("INTOCHAT_SANDBOX_ENROLL_KEY");
        psi.Environment.Remove("Sandbox__AllowMissingEnrollKeyForTests");

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start IntoChat.OS.Sandbox.");
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        var stderr = await stderrTask;
        _ = await stdoutTask;

        Assert.NotEqual(0, proc.ExitCode);
        Assert.Contains("enrollment key", stderr, StringComparison.OrdinalIgnoreCase);
    }

    private static DefaultHttpContext CreateContextWithHeader(string headerValue)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Sandbox-Enroll-Key"] = headerValue;
        return context;
    }

    private static int AllocateFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class SingleClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
}
