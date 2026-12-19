using IntoChat.OS.Modules.AI.Agents.Context;

namespace IntoChat.OS.Modules.Apps.Routing;

internal sealed record MenuOperation(string App, string Name, string? Description);

internal static class CapabilitiesContextWriter
{
    private static readonly string[] AppContract = [typeof(IApp).FullName!];

    public static ContextEntry[] Entries(IReadOnlyList<(string App, MenuOperation[] Operations)> apps)
        => [.. apps.Where(app => app.Operations.Length > 0).Select(app => Entry(app.App, app.Operations))];

    public static async Task Replace(IAgentContext context, IReadOnlyList<(string App, MenuOperation[] Operations)> apps)
    {
        var entries = Entries(apps);
        var names = entries.Select(entry => entry.Name).ToHashSet(StringComparer.Ordinal);
        var held = (await context.Read()).Entries;
        var interrupts = held.Where(IsInterrupt).Select(entry => entry.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var stale in held.Where(entry => !names.Contains(entry.Name) && !interrupts.Contains(entry.Name))) { await context.Withdraw(stale.Name); }
        foreach (var entry in entries.Where(entry => !interrupts.Contains(entry.Name))) { await context.Upsert(entry); }
    }

    public static async Task Upsert(IAgentContext context, string app, MenuOperation[] operations)
        => _ = await (operations.Length == 0 ? context.Withdraw(app) : context.Upsert(Entry(app, operations)));

    private static bool IsInterrupt(ContextEntry entry)
        => entry.EffectiveTags.Contains(ContextTags.Interrupt) && entry.Provenance?.Trust is ContextTrust.User or ContextTrust.Platform;

    private static ContextEntry Entry(string app, MenuOperation[] operations)
        => new(app, string.Join('\n', operations.Select(operation =>
            string.IsNullOrWhiteSpace(operation.Description) ? $"{app}.{operation.Name}" : $"{app}.{operation.Name}: {operation.Description}")), [.. AppContract]);
}
