using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Core.Contexts.AI.Skills;

public sealed record CapabilityResult(bool Ok, string Output, string? Error = null);

public interface ISkillCapabilityRegistry
{
    bool HasOp(string op);

    Task<CapabilityResult> InvokeAsync(string op, string argsJson, CancellationToken ct);
}

public sealed class ArtCraftSkillCapabilityRegistry(IArtCraftStudio studio) : ISkillCapabilityRegistry
{
    private readonly IArtCraftStudio _studio = studio ?? throw new ArgumentNullException(nameof(studio));

    public bool HasOp(string op) => op is
        "effectcraft.open" or
        "effectcraft.new_comp" or
        "effectcraft.batch" or
        "effectcraft.export_lottie" or
        "effectcraft.render_frame" or
        "vectorcraft.open" or
        "vectorcraft.batch" or
        "vectorcraft.render_preview";

    public async Task<CapabilityResult> InvokeAsync(string op, string argsJson, CancellationToken ct)
    {
        var normalized = NormalizeJson(argsJson);
        return op switch
        {
            "effectcraft.open" => ToSessionResult(await _studio.Open("effectcraft", ct).ConfigureAwait(false)),
            "effectcraft.new_comp" => ToToolResult(await _studio.RunTool("effectcraft", "command_run", BuildCommandRunArgs("comp.new", normalized), ct).ConfigureAwait(false)),
            "effectcraft.batch" => ToToolResult(await _studio.RunTool("effectcraft", "batch", normalized, ct).ConfigureAwait(false)),
            "effectcraft.export_lottie" => ToToolResult(await _studio.RunTool("effectcraft", "command_run", BuildCommandRunArgs("file.exportLottie", normalized), ct).ConfigureAwait(false)),
            "effectcraft.render_frame" => ToToolResult(await _studio.RunTool("effectcraft", "render_frame", normalized, ct).ConfigureAwait(false)),
            "vectorcraft.open" => ToSessionResult(await _studio.Open("vectorcraft", ct).ConfigureAwait(false)),
            "vectorcraft.batch" => ToToolResult(await _studio.RunTool("vectorcraft", "command_batch", normalized, ct).ConfigureAwait(false)),
            "vectorcraft.render_preview" => ToToolResult(await _studio.RunTool("vectorcraft", "render_preview", normalized, ct).ConfigureAwait(false)),
            _ => new CapabilityResult(false, "", $"Unknown capability op '{op}'."),
        };
    }

    private static CapabilityResult ToSessionResult(ArtCraftSession session) =>
        new(true, session.WebUrl ?? session.Title);

    private static CapabilityResult ToToolResult(ToolResult result) =>
        result.IsError
            ? new CapabilityResult(false, "", result.Text)
            : new CapabilityResult(true, result.Text);

    private static string NormalizeJson(string argsJson) =>
        string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson.Trim();

    private static string BuildCommandRunArgs(string commandId, string normalizedParamsJson) =>
        $$"""{"commandId":"{{commandId}}","params":{{normalizedParamsJson}}}""";
}
