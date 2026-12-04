using System.Net.Http.Json;
using Grpc.Core;

namespace IntoChat.OS.Cli;

public static class CliCommands
{
    public const string Usage = "usage: IntoChat.OS.Cli approve <plan> | deny <plan> | link <server> <code> | link status | unlink | import-exports --calendar <path> --plaud <path> [--brain id]  [--base url] [--brain id]";

    // handler replaces the HTTP stack (a test's in-process server); null uses the machine's.
    public static async Task<int> Run(string[] args, TextWriter output, TextWriter error, Func<string, string?> environment, HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (args.Length > 0 && string.Equals(args[0], "import-exports", StringComparison.OrdinalIgnoreCase))
        {
            return await ImportExportsAsync(args[1..], output, error, environment);
        }
        CliOptions options;
        try { options = CliOptions.Parse(args, environment); }
        catch (ArgumentException invalid)
        {
            await error.WriteLineAsync(invalid.Message);
            return 2;
        }
        try
        {
            return options.Verb switch
            {
                "approve" or "deny" => await Answer(options, options.Verb == "approve", output, error, handler),
                "link" => await LinkAsync(options, output, error, handler),
                "unlink" => await UnlinkAsync(options, output, error, handler),
                _ => await Fail(error, Usage, 2),
            };
        }
        catch (RpcException refused)
        {
            await error.WriteLineAsync($"{options.Verb}: the kernel answered {refused.StatusCode}: {refused.Status.Detail}{Hint(refused.StatusCode, options)}");
            return 1;
        }
        catch (HttpRequestException unreachable)
        {
            await error.WriteLineAsync($"{options.Verb}: cannot reach the kernel at {options.Base}: {unreachable.Message}");
            return 1;
        }
    }

    private static string Hint(StatusCode code, CliOptions options) => code == StatusCode.Unauthenticated && options.Proof is null
        ? $" (set {CliProof.PresenceVariable} on this machine, or {CliProof.BasicVariable} / {CliProof.SessionVariable} for a remote install)"
        : "";

    // A confirmation is answered by the person, not the app: plain HTTP to the edge with the proof alone.
    private static async Task<int> Answer(CliOptions options, bool approve, TextWriter output, TextWriter error, HttpMessageHandler? handler)
    {
        if (options.Arguments is not [var plan, ..]) { return await Fail(error, $"{options.Verb}: which plan id?", 2); }
        using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.BaseAddress = options.Base;
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/brains/{Uri.EscapeDataString(options.Brain)}/confirmations/{string.Join('/', plan.Split('/').Select(Uri.EscapeDataString))}")
        {
            Content = JsonContent.Create(new ApproveConfirmationArgs(approve), CliRequestJsonContext.Default.ApproveConfirmationArgs),
        };
        foreach (var (name, value) in options.Proof?.Headers() ?? []) { request.Headers.TryAddWithoutValidation(name, value); }
        request.Headers.Add("Origin", options.Base.GetLeftPart(UriPartial.Authority));
        using var response = await http.SendAsync(request);
        await output.WriteLineAsync($"{(int)response.StatusCode} {(approve ? "approved" : "denied")} {plan}");
        return response.IsSuccessStatusCode ? 0 : 1;
    }

    private static async Task<int> LinkAsync(CliOptions options, TextWriter output, TextWriter error, HttpMessageHandler? handler)
    {
        using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.BaseAddress = options.Base;

        if (options.Arguments is ["status"])
        {
            using var statusReq = CreateEdgeRequest(HttpMethod.Get, $"/brains/{Uri.EscapeDataString(options.Brain)}/devices/link/status", options);
            using var statusResp = await http.SendAsync(statusReq);
            var statusBody = await statusResp.Content.ReadAsStringAsync();
            if (!statusResp.IsSuccessStatusCode)
            {
                await error.WriteLineAsync($"link status: {(int)statusResp.StatusCode} {statusBody}".Trim());
                return 1;
            }

            await output.WriteLineAsync(statusBody);
            return 0;
        }

        HttpContent payload;
        if (options.Arguments is [var singleUri] && singleUri.StartsWith("intochat://", StringComparison.OrdinalIgnoreCase))
        {
            payload = JsonContent.Create(new LinkUriArgs(singleUri), CliRequestJsonContext.Default.LinkUriArgs);
        }
        else if (options.Arguments is [var server, var code])
        {
            payload = JsonContent.Create(new LinkServerCodeArgs(server, code), CliRequestJsonContext.Default.LinkServerCodeArgs);
        }
        else
        {
            return await Fail(error, "usage: link <server> <code> | link <intochat://enroll?...> | link status", 2);
        }

        using var req = CreateEdgeRequest(HttpMethod.Post, $"/brains/{Uri.EscapeDataString(options.Brain)}/devices/link/enroll", options);
        req.Content = payload;
        using var response = await http.SendAsync(req);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            await error.WriteLineAsync($"link: {(int)response.StatusCode} {body}".Trim());
            return 1;
        }

        await output.WriteLineAsync(body);
        return 0;
    }

    private static async Task<int> UnlinkAsync(CliOptions options, TextWriter output, TextWriter error, HttpMessageHandler? handler)
    {
        using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.BaseAddress = options.Base;
        using var req = CreateEdgeRequest(HttpMethod.Post, $"/brains/{Uri.EscapeDataString(options.Brain)}/devices/link/leave", options);
        using var response = await http.SendAsync(req);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            await error.WriteLineAsync($"unlink: {(int)response.StatusCode} {body}".Trim());
            return 1;
        }

        await output.WriteLineAsync("Unlinked this device from IntoChat Cloud.");
        return 0;
    }

    private static HttpRequestMessage CreateEdgeRequest(HttpMethod method, string relativePath, CliOptions options)
    {
        var request = new HttpRequestMessage(method, relativePath);
        foreach (var (name, value) in options.Proof?.Headers() ?? [])
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        request.Headers.Add("Origin", options.Base.GetLeftPart(UriPartial.Authority));
        return request;
    }

    private static async Task<int> ImportExportsAsync(string[] args, TextWriter output, TextWriter error, Func<string, string?> environment)
    {
        string? calendarPath = null;
        string? plaudPath = null;
        string? explicitBrainId = null;
        string? baseUrl = environment("INTOCHAT_BASE");
        var offline = false;

        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--calendar", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                calendarPath = args[++i];
            }
            else if (string.Equals(args[i], "--plaud", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                plaudPath = args[++i];
            }
            else if (string.Equals(args[i], "--brain", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                explicitBrainId = args[++i];
            }
            else if (string.Equals(args[i], "--base", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                baseUrl = args[++i];
            }
            else if (string.Equals(args[i], "--offline", StringComparison.OrdinalIgnoreCase))
            {
                offline = true;
            }
        }

        if (string.IsNullOrWhiteSpace(calendarPath) && string.IsNullOrWhiteSpace(plaudPath))
        {
            return await Fail(error, "import-exports: provide --calendar <path> and/or --plaud <path>", 2);
        }

        var homeDir = environment("INTOCHAT_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
        var brainId = ResolveActiveBrainId(explicitBrainId, environment, homeDir);

        if (!offline && !string.IsNullOrWhiteSpace(baseUrl) && Uri.TryCreate(baseUrl, UriKind.Absolute, out var kernelUri))
        {
            try
            {
                using var http = new HttpClient { BaseAddress = kernelUri, Timeout = TimeSpan.FromMinutes(5) };
                var payload = System.Text.Json.JsonSerializer.Serialize(new
                {
                    brainId,
                    calendarPath,
                    plaudPath
                });
                using var content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");
                using var response = await http.PostAsync("/api/memory/import-exports", content);
                if (response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync();
                    await output.WriteLineAsync(body);
                    return 0;
                }
            }
            catch (HttpRequestException)
            {
                // Kernel not reachable at --base; fall back to offline import under the resolved real brainId.
            }
        }

        var index = new IntoChat.OS.Modules.AI.Memory.LocalHybridVectorMemoryIndex(Path.Combine(homeDir, "vectors"));
        var importer = new IntoChat.OS.Modules.AI.Memory.PersonalExportsImporter(index);
        var report = await importer.ImportSqliteAsync(brainId, calendarPath, plaudPath);
        await output.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(report));
        return 0;
    }

    internal static string ResolveActiveBrainId(string? explicitBrainId, Func<string, string?> environment, string homeDir)
    {
        if (!string.IsNullOrWhiteSpace(explicitBrainId))
        {
            return explicitBrainId.Trim();
        }

        var fromEnv = environment("INTOCHAT_BRAIN");
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return fromEnv.Trim();
        }

        foreach (var sub in new[] { "brains", "vectors" })
        {
            var dir = Path.Combine(homeDir, sub);
            if (!Directory.Exists(dir)) { continue; }
            var candidate = Directory.GetDirectories(dir)
                .Select(Path.GetFileName)
                .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name) && !string.Equals(name, "owner", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate;
            }
        }

        return "owner";
    }

    private static async Task<int> Fail(TextWriter error, string message, int code)
    {
        await error.WriteLineAsync(message);
        return code;
    }
}
