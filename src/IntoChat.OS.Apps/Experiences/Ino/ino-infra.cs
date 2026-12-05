using DigitalBrain;
using IntoChat.OS.Contracts.Infra;
using IntoChat.OS.Modules.Flutter.Conversations;

await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    if (!string.Equals(ev.Signal.ExperienceId, "infra", StringComparison.OrdinalIgnoreCase)) { continue; }

    var conversation = Brain.Get<IConversation>(IConversation.KeyOf(ev.Signal.Id));
    var body = ev.Signal.Text.Trim();
    if (string.IsNullOrWhiteSpace(body))
    {
        await conversation.PostReply("ino", "Specify an infrastructure action, e.g. `create postgres database invoices`.", ct: ct);
        continue;
    }

    var tokens = body.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var engine = tokens.Any(t => t.Equals("postgres", StringComparison.OrdinalIgnoreCase) || t.Equals("postgresql", StringComparison.OrdinalIgnoreCase))
        ? DatabaseEngine.Postgres
        : tokens.Any(t => t.Equals("sqlite", StringComparison.OrdinalIgnoreCase))
            ? DatabaseEngine.Sqlite
            : DatabaseEngine.Auto;

    var dbName = tokens.LastOrDefault();
    if (string.IsNullOrWhiteSpace(dbName))
    {
        await conversation.PostReply("ino", "Specify a database name, e.g. `create database invoices`.", ct: ct);
        continue;
    }

    var result = await Brain.Get<IInfra>().CreateDatabase(dbName, engine, ct);
    await conversation.PostReply(
        "ino",
        result.Succeeded
            ? $"Created {result.Engine} database `{dbName}`."
            : result.Error ?? $"Failed to create {engine} database `{dbName}`.",
        ct: ct);
}
