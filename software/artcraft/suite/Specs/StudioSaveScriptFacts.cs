using System.Diagnostics;
using ArtCraft.Software.Suite.Internal;
using Xunit;

namespace ArtCraft.Software.Suite.Specs;

// Runs the real host.html script under Node with a fake studio, to check what a kernel "save" request writes and where.
public sealed class StudioSaveScriptFacts
{
    [Theory]
    [InlineData("copy.figcraft", 0, "PUT copy.figcraft BYTES ok=true")]
    [InlineData("copy.figcraft", 1, "PUT copy.figcraft BYTES ok=true")]
    [InlineData("copy.figcraft", 2, "PUT copy.figcraft BYTES ok=true")]
    [InlineData("", 1, "PUT original.figcraft BYTES ok=true")]
    [InlineData("", 2, "ok=false Several files are open in figcraft. Say which path to save the current one to.")]
    public async Task SaveRequest_WritesTheStudiosBytes_AndNeverGuessesBetweenOpenFiles(string path, int openFiles, string expected)
    {
        Assert.SkipUnless(NodeIsInstalled(), "Node is not installed.");
        var html = ArtCraftWebEndpoints.BuildHostWrapperHtml("figcraft", "FigCraft", hasWasmBundle: true);
        var start = html.LastIndexOf("<script>", StringComparison.Ordinal) + "<script>".Length;
        var page = html[start..html.LastIndexOf("</script>", StringComparison.Ordinal)];
        var script = $$"""
            const wrote = [];
            const studio = {
              commands: async () => {
                const list = [{ id: "file.saveAs", params: "{path | data: true (no path: returns the file as base64)}" }, { id: "doc.list" }];
                return {{openFiles}} === 0 ? { commands: list } : list;
              },
              execute: async (command, params) => {
                if (command === "doc.list") return Array.from({ length: {{openFiles}} }, (_, index) => ({ index }));
                if (command === "file.saveAs" && params.data === true) return { bytes: 5, data: "QllURVM=", name: "x" };
                throw new Error("the file has no path yet: pass `path`");
              },
            };
            const listeners = [];
            const frame = { contentWindow: { figcraft: studio, postMessage() {} }, getAttribute: () => null };
            globalThis.window = globalThis;
            globalThis.parent = globalThis;
            globalThis.location = { search: "?doc=original.figcraft", protocol: "http:", host: "localhost", origin: "http://localhost" };
            globalThis.addEventListener = (_, listener) => listeners.push(listener);
            globalThis.document = { getElementById: () => frame };
            globalThis.localStorage = { setItem() {} };
            globalThis.fetch = async (url, init) => {
              if (init?.method !== "PUT") return { ok: false, json: async () => null };
              wrote.push(`PUT ${new URL(url, "http://localhost").searchParams.get("path")} ${Buffer.from(init.body)}`);
              return { ok: true, json: async () => ({ filePath: "saved" }) };
            };
            let socket;
            globalThis.WebSocket = class { static OPEN = 1; readyState = 1; constructor() { socket = this; }
              send(raw) { const m = JSON.parse(raw); console.log([...wrote, `ok=${m.ok}`, m.error].filter(Boolean).join(" ")); process.exit(0); } };
            {{page}}
            await listeners[0]({ source: frame.contentWindow, data: { type: "figcraft:ready" } });
            await socket.onmessage({ data: JSON.stringify({ rpcId: "1", action: "save", saveAsPath: "{{path}}" }) });
            """;

        var launch = new ProcessStartInfo("node", ["--input-type=module", "-"]) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var node = Process.Start(launch)!;
        await node.StandardInput.WriteAsync(script);
        node.StandardInput.Close();
        var error = node.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        var output = await node.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);

        Assert.True(output.Trim() == expected, $"{output}{await error}");
    }

    private static bool NodeIsInstalled()
        => (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator)
            .Any(static folder => File.Exists(Path.Combine(folder, OperatingSystem.IsWindows() ? "node.exe" : "node")));
}
