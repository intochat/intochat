using System.Net.Http.Json;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Sandbox.Wire;

namespace IntoChat.Modules.Apps;

/// <summary>
/// Out-of-process <see cref="IBehaviorScriptCompiler"/> that compiles C# behavior scripts
/// via <c>POST /compiler/compile</c> on <c>os/IntoChat.Sandbox</c> (<c>IntoChat.OS.Sandbox</c>).
/// </summary>
internal sealed class SandboxBridgeBehaviorScriptCompiler : IBehaviorScriptCompiler
{
    private readonly HttpClient _http;
    private readonly string _sandboxBaseUrl;
    private readonly string? _enrollKey;

    public SandboxBridgeBehaviorScriptCompiler(IConfiguration? configuration = null, HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient();
        _sandboxBaseUrl = (configuration?["Sandbox:Url"]
            ?? configuration?["INTOCHAT_SANDBOX_URL"]
            ?? "http://localhost:8081").TrimEnd('/');
        _enrollKey = configuration?["Sandbox:EnrollKey"]
            ?? configuration?["INTOCHAT_SANDBOX_ENROLL_KEY"];
    }

    public async Task<BehaviorScriptCompilation> CompileBehaviorScriptAsync(string scriptId, string csharpSource, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        ct.ThrowIfCancellationRequested();

        var source = csharpSource ?? string.Empty;
        var sha = BehaviorScriptCompilation.ComputeSha256(source);
        if (string.IsNullOrWhiteSpace(source))
        {
            string[] emptyErr = ["Behavior script source cannot be empty."];
            return new BehaviorScriptCompilation(
                false, [], [], new BehaviorCapabilities(scriptId, sha, [], [], [], false, emptyErr), emptyErr);
        }

        var request = new CompileScriptWireRequest(
            ScriptId: scriptId,
            Files: [new SourceFileEntry($"{scriptId}.cs", source)],
            IsPackage: false);

        using var message = new HttpRequestMessage(HttpMethod.Post, $"{_sandboxBaseUrl}/compiler/compile")
        {
            Content = JsonContent.Create(request, SandboxWireJsonContext.Default.CompileScriptWireRequest),
        };
        if (!string.IsNullOrEmpty(_enrollKey))
        {
            message.Headers.TryAddWithoutValidation("X-Sandbox-Enroll-Key", _enrollKey);
        }

        try
        {
            using var response = await _http.SendAsync(message, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                string[] httpErr = [$"Sandbox compiler returned HTTP {(int)response.StatusCode}."];
                return new BehaviorScriptCompilation(
                    false, [], [], new BehaviorCapabilities(scriptId, sha, [], [], [], false, httpErr), httpErr);
            }

            var wire = await response.Content.ReadFromJsonAsync(
                SandboxWireJsonContext.Default.CompileScriptWireResponse, ct).ConfigureAwait(false);
            if (wire is null)
            {
                string[] nullErr = ["Sandbox compiler returned an empty response."];
                return new BehaviorScriptCompilation(
                    false, [], [], new BehaviorCapabilities(scriptId, sha, [], [], [], false, nullErr), nullErr);
            }

            var peBytes = string.IsNullOrEmpty(wire.AssemblyBase64)
                ? []
                : Convert.FromBase64String(wire.AssemblyBase64);
            var effectiveSha = string.IsNullOrEmpty(wire.Sha256) ? sha : wire.Sha256;
            var caps = new BehaviorCapabilities(
                scriptId,
                effectiveSha,
                wire.ScopedContracts,
                wire.SubscribedSignals,
                wire.PersonOnlyCalls,
                wire.Succeeded,
                wire.Errors);

            return new BehaviorScriptCompilation(
                wire.Succeeded,
                peBytes,
                [],
                caps,
                wire.Errors);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            string[] netErr = [$"Sandbox compiler request failed: {ex.Message}"];
            return new BehaviorScriptCompilation(
                false, [], [], new BehaviorCapabilities(scriptId, sha, [], [], [], false, netErr), netErr);
        }
    }
}
