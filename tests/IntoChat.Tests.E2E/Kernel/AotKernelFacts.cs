using System.Net;
using System.Text;
using System.Text.Json;
using IntoChat.Client;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Tests.Support;

namespace IntoChat.Tests.E2E.Kernel;

/// <summary>
/// Starts the published Native AOT kernel. A JIT build cannot show a closed generic that has no native code.
/// Publish it first and name the binary in <c>INTOCHATOS__AOT_KERNEL_BINARY</c>.
/// </summary>
public sealed class AotKernelFacts
{
    private const string BinaryVariable = "INTOCHATOS__AOT_KERNEL_BINARY";

    [Fact]
    public async Task ThePublishedKernelStartsServesAScreenAndKeepsAWrite()
    {
        var binary = Environment.GetEnvironmentVariable(BinaryVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(binary), $"{BinaryVariable} does not name a published Native AOT kernel.");
        Assert.True(File.Exists(binary), $"{BinaryVariable} names '{binary}', which does not exist.");
        Assert.False(File.Exists(Path.ChangeExtension(binary, ".dll")) || File.Exists(binary + ".dll"), $"'{binary}' is a JIT build.");

        var ct = TestContext.Current.CancellationToken;
        await using var kernel = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                ExecutablePathOverride = binary,
                ExtraConfiguration = new Dictionary<string, string?> { ["IntoChatOS:Storage:UseInMemory"] = "true" },
            },
            ct);
        using var health = await kernel.Client.GetAsync("/health", ct);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        using var edge = new NeuronsEdge(kernel.BaseAddress, kernel.Scope, new CliProof(CliProofKind.Presence, kernel.PresenceToken), app: null);
        Assert.DoesNotContain("Written by the AOT check", await ReadNotesAsync(edge, kernel.Scope, ct), StringComparison.Ordinal);

        var rename = JsonSerializer.SerializeToUtf8Bytes(new
        {
            command = new { target = ".", signal = "notes.ui.rename-notebook", args = new { value = "Written by the AOT check" } },
        });
        _ = await edge.Call(typeof(IScreen).FullName!, NotesKey(kernel.Scope), nameof(IScreen.Dispatch), rename, ct);

        Assert.Contains("Written by the AOT check", await ReadNotesAsync(edge, kernel.Scope, ct), StringComparison.Ordinal);
        Assert.False(kernel.HasExited, kernel.ReadDiagnostics());
        Assert.DoesNotContain("missing native code", kernel.ReadDiagnostics(), StringComparison.Ordinal);
        kernel.AssertZeroConsoleErrors();
    }

    private static string NotesKey(string scope) => $"{scope}/app.notes/default";

    private static async Task<string> ReadNotesAsync(NeuronsEdge edge, string scope, CancellationToken ct)
    {
        var view = Encoding.UTF8.GetString(await edge.Call(typeof(IScreen).FullName!, NotesKey(scope), nameof(IScreen.Read), "{}"u8.ToArray(), ct));
        Assert.Contains("\"kind\"", view, StringComparison.Ordinal);
        return view;
    }
}
