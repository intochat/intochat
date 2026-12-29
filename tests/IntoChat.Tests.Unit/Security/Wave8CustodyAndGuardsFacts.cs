using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using IntoChat.Provisioning.Execution.Processes;
using IntoChat.Provisioning.Http;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Tools.Agents;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Software;
using IntoChat.Tools;
using Xunit;

namespace IntoChat.Tests.Unit.Security;

public sealed class Wave8CustodyAndGuardsFacts
{
    [Fact]
    public void SlotProxyAuthBridge_RejectsEmptyAllowlist()
    {
        Assert.Throws<ArgumentException>(() => new SlotProxyAuthBridge((_, _) => ValueTask.FromResult<string?>("tok"), []));
    }

    [Fact]
    public async Task SlotProxyAuthBridge_FailsClosedOnPlaintextHttpAndDisallowedHost()
    {
        var bridge = new SlotProxyAuthBridge(
            (key, _) => ValueTask.FromResult<string?>($"resolved:{key}"),
            ["api.example.com"]);

        var ct = TestContext.Current.CancellationToken;
        using var httpReq = new HttpRequestMessage(HttpMethod.Get, "http://api.example.com/v1/items");
        await Assert.ThrowsAsync<InvalidOperationException>(() => bridge.ApplyAsync(httpReq, ct).AsTask());

        using var disallowedReq = new HttpRequestMessage(HttpMethod.Get, "https://evil.example.net/v1/items");
        await Assert.ThrowsAsync<InvalidOperationException>(() => bridge.ApplyAsync(disallowedReq, ct).AsTask());
    }

    [Fact]
    public async Task SlotProxyAuthBridge_StripsSlotHeaderAndResolvesSecretReferencesAtTlsEdge()
    {
        var bridge = new SlotProxyAuthBridge(
            (key, _) => ValueTask.FromResult<string?>(key switch
            {
                "openai-key" => "sk-live-123",
                "extra-token" => "tok-456",
                "vault-token" => "vlt-789",
                _ => null,
            }),
            ["*.example.com"]);

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.example.com/v1/chat");
        request.Headers.Add(SlotProxyAuthBridge.SecretSlotHeader, "secret://openai-key");
        request.Headers.Add("X-Custom-Secret", "secret://extra-token");
        request.Headers.Add("X-Vault-Secret", "Bearer vault:vault-token");

        await bridge.ApplyAsync(request, TestContext.Current.CancellationToken);

        Assert.False(request.Headers.Contains(SlotProxyAuthBridge.SecretSlotHeader));
        Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
        Assert.Equal("sk-live-123", request.Headers.Authorization?.Parameter);
        Assert.Equal("tok-456", Assert.Single(request.Headers.GetValues("X-Custom-Secret")));
        Assert.Equal("Bearer vlt-789", Assert.Single(request.Headers.GetValues("X-Vault-Secret")));
    }

    [Fact]
    public async Task SlotProxyDelegatingHandler_AppliesBridgeBeforeForwarding()
    {
        var bridge = new SlotProxyAuthBridge(
            (key, _) => ValueTask.FromResult<string?>($"secret-{key}"),
            ["api.example.com"]);
        var inner = new CaptureHandler();
        using var handler = new SlotProxyDelegatingHandler(bridge, inner);
        using var client = new HttpClient(handler);

        using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/ping");
        req.Headers.Add(SlotProxyAuthBridge.SecretSlotHeader, "api-slot");

        using var response = await client.SendAsync(req, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(inner.CapturedRequest);
        Assert.False(inner.CapturedRequest!.Headers.Contains(SlotProxyAuthBridge.SecretSlotHeader));
        Assert.Equal("secret-api-slot", inner.CapturedRequest.Headers.Authorization?.Parameter);
    }

    [Fact]
    public void OsNativeSandboxPolicy_CoversAllIsolationTiersAndEnforcesWriteRules()
    {
        var root = Path.Combine(Path.GetTempPath(), "intochat-wave8-sandbox");

        var scriptPlan = OsNativeSandboxPolicy.BuildPlan(SoftwareIsolation.SandboxScript, root);
        Assert.Equal(SandboxBackendKind.SandboxScript, scriptPlan.Backend);
        Assert.False(scriptPlan.AllowWorkspaceWrite);

        var winPlan = OsNativeSandboxPolicy.BuildPlan(SoftwareIsolation.OsNativeSandbox, root, OSPlatform.Windows);
        Assert.Equal(SandboxBackendKind.WindowsJobObject, winPlan.Backend);
        Assert.True(winPlan.AllowWorkspaceWrite);
        Assert.False(winPlan.AllowNetworkEgress);

        var macPlan = OsNativeSandboxPolicy.BuildPlan(SoftwareIsolation.OsNativeSandbox, root, OSPlatform.OSX);
        Assert.Equal(SandboxBackendKind.MacOsSeatbelt, macPlan.Backend);
        Assert.Contains("sandbox-exec", macPlan.WrapperArguments);

        var linuxPlan = OsNativeSandboxPolicy.BuildPlan(SoftwareIsolation.OsNativeSandbox, root, OSPlatform.Linux);
        Assert.Equal(SandboxBackendKind.LinuxLandlockBubblewrap, linuxPlan.Backend);
        Assert.Contains("bwrap", linuxPlan.WrapperArguments);

        var devContainerPlan = OsNativeSandboxPolicy.BuildPlan(SoftwareIsolation.DevContainer, root);
        Assert.Equal(SandboxBackendKind.DevContainer, devContainerPlan.Backend);
        Assert.True(devContainerPlan.AllowWorkspaceWrite);

        var readOnlyPlan = OsNativeSandboxPolicy.BuildPlan(SoftwareIsolation.HostReadOnly, root);
        Assert.Equal(SandboxBackendKind.HostReadOnly, readOnlyPlan.Backend);
        Assert.False(readOnlyPlan.AllowWorkspaceWrite);
        Assert.Throws<UnauthorizedAccessException>(() => readOnlyPlan.EnsureWriteAllowed(Path.Combine(root, "file.txt")));

        var trustedPlan = OsNativeSandboxPolicy.BuildPlan(SoftwareIsolation.HostTrusted, root);
        Assert.Equal(SandboxBackendKind.None, trustedPlan.Backend);
        Assert.True(trustedPlan.AllowWorkspaceWrite);

        winPlan.EnsureWriteAllowed(Path.Combine(root, "allowed.txt"));
        Assert.Throws<UnauthorizedAccessException>(() => winPlan.EnsureWriteAllowed(Path.Combine(Path.GetTempPath(), "outside.txt")));
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public HttpRequestMessage? CapturedRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CapturedRequest = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
